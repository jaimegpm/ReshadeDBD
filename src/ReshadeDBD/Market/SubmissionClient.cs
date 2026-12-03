using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market;

internal sealed class SubmissionClient(HttpClient http, SubmissionStore store)
{
    private DateTimeOffset retryAfter;
    public async Task<SubmissionReceipt> SendAsync(SubmissionReceipt receipt, string? origin, IProgress<string> progress, CancellationToken token)
    {
        if (receipt.Draft == null) throw new InvalidDataException("This PC does not have the original files. Resume the draft on the PC that prepared it.");
        receipt = receipt with { Origin = receipt.Origin ?? origin };
        var address = Address(receipt);
        receipt = receipt with { Contacted = true };
        store.Write(receipt);
        progress.Report("Preparing submission...");
        var status = await Request(receipt, HttpMethod.Put, address, JsonContent.Create(receipt.Draft, options: MarketJson.Options), token);
        if (status.State == "draft")
        {
            var received = (status.ReceivedOrdinals ?? []).ToHashSet();
            foreach (var file in receipt.Draft.Files)
            {
                if (received.Contains(file.Ordinal)) continue;
                progress.Report($"Sending preset {file.Ordinal + 1} of {receipt.Draft.Files.Length}");
                var bytes = await File.ReadAllBytesAsync(store.FilePath(receipt.Id, file.Ordinal), token);
                if (MarketFeed.Digest(bytes) != file.Sha256) throw new InvalidDataException("The saved draft has changed. Choose the folder again.");
                var body = new ByteArrayContent(bytes);
                body.Headers.ContentType = new("application/octet-stream");
                await Request(receipt, HttpMethod.Put, new Uri(address.AbsoluteUri + "/files/" + file.Ordinal), body, token);
            }
            progress.Report("Submitting for review...");
        }
        if (status.State is "draft" or "finalizing") status = await Request(receipt, HttpMethod.Post, new Uri(address.AbsoluteUri + "/submit"), null, token);
        return Save(receipt, status);
    }

    public async Task<SubmissionReceipt> RefreshAsync(SubmissionReceipt receipt, CancellationToken token)
    {
        var status = await Request(receipt, HttpMethod.Get, Address(receipt), null, token);
        return Save(receipt, status);
    }

    public async Task WithdrawAsync(SubmissionReceipt receipt, CancellationToken token)
    {
        if (!receipt.Contacted) { store.Remove(receipt.Id); return; }
        Save(receipt, await Request(receipt, HttpMethod.Delete, Address(receipt), null, token));
    }

    public async Task<SubmissionReceipt> TrackAsync(string code, string? origin, CancellationToken token)
    {
        var (id, secret) = SubmissionStore.Parse(code);
        var existing = store.List().FirstOrDefault(r => r.Id == id && r.Secret == secret);
        if (existing != null) return await RefreshAsync(existing, token);
        var receipt = new SubmissionReceipt(id, secret, "Tracked submission", origin, null, new(id, "draft", DateTimeOffset.UtcNow), null, true);
        return await RefreshAsync(receipt, token);
    }

    private SubmissionReceipt Save(SubmissionReceipt receipt, SubmissionStatus status)
    {
        var next = receipt with { Status = status, CheckedAt = DateTimeOffset.UtcNow };
        store.Write(next);
        return next;
    }

    private static Uri Address(SubmissionReceipt receipt)
    {
        if (!MarketTrust.IsOrigin(receipt.Origin))
            throw new InvalidDataException("The review service is currently unavailable. Try again later.");
        return new(new Uri(receipt.Origin!), "/v1/submissions/" + receipt.Id);
    }

    private async Task<SubmissionStatus> Request(SubmissionReceipt receipt, HttpMethod method, Uri address, HttpContent? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, address) { Content = body };
        if (DateTimeOffset.UtcNow < retryAfter) throw new InvalidDataException("The service is busy. Try again after " + retryAfter.ToLocalTime().ToString("t") + ".");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", receipt.Secret);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            retryAfter = response.Headers.RetryAfter?.Date ?? DateTimeOffset.UtcNow.Add(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
        if (!response.IsSuccessStatusCode)
        {
            var message = response.StatusCode switch
            {
                HttpStatusCode.NotFound or HttpStatusCode.Gone => "This tracking code is unavailable or has expired.",
                HttpStatusCode.Conflict => "The submission changed. Refresh its status before trying again.",
                HttpStatusCode.RequestEntityTooLarge => "The pack is too large to submit.",
                HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest => "The service could not validate the pack. Check the files and creator details.",
                HttpStatusCode.TooManyRequests => "The submission limit was reached. Try again later.",
                _ => "The review service is unavailable. Try again later."
            };
            if (response.StatusCode is HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest)
            {
                var details = await MarketFeed.ReadBoundedAsync(response.Content, 8192, token);
                try
                {
                    using var json = JsonDocument.Parse(details);
                    if (json.RootElement.TryGetProperty("relativePath", out var path) && path.ValueKind == JsonValueKind.String)
                    {
                        var relative = path.GetString()!;
                        MarketPolicy.ValidatePath(relative);
                        message = relative + " could not be validated. Check that it is a supported ReShade preset.";
                    }
                }
                catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException) { }
            }
            throw new InvalidDataException(message);
        }
        var raw = await MarketFeed.ReadBoundedAsync(response.Content, 64 * 1024, token);
        var status = JsonSerializer.Deserialize<SubmissionStatus>(raw, MarketJson.Options);
        if (status == null || status.SubmissionId != receipt.Id || status.State is not ("draft" or "finalizing" or "pending" or "changesRequested" or "approved" or "published" or "rejected" or "withdrawn" or "expired"))
            throw new InvalidDataException("The review service returned an unexpected status.");
        return status;
    }
}
