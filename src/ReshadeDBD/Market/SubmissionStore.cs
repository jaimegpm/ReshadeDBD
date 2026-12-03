using System.Security.Cryptography;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market;

internal sealed record SubmissionReceipt(string Id, string Secret, string Title, string? Origin, DraftDescriptor? Draft,
    SubmissionStatus Status, DateTimeOffset? CheckedAt, bool Contacted = false)
{
    public string Label => Status.State switch
    {
        "draft" => "Draft", "finalizing" => "Preparing review", "pending" => "Pending review", "changesRequested" => "Changes requested",
        "approved" => "Approved", "published" => "Published", "rejected" => "Rejected", "withdrawn" => "Withdrawn", "expired" => "Expired", _ => "Status unavailable"
    };
    public bool CanRefresh => Status.State is "draft" or "pending" or "finalizing" or "approved" or "changesRequested";
    public string Code => "rdbd1." + Id + "." + Secret;
}

internal sealed class SubmissionStore(string root)
{
    internal int Unreadable { get; private set; }
    private string ReceiptPath(string id) => Path.Combine(root, id, "receipt.dat");
    public string FilePath(string id, int ordinal) => Path.Combine(root, id, ordinal + ".ini");

    public SubmissionReceipt Create(DraftDescriptor descriptor, SubmissionFolder snapshot, string? origin)
    {
        MarketPolicy.ValidateDraft(descriptor);
        var id = Guid.NewGuid().ToString("D");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var receipt = new SubmissionReceipt(id, secret, descriptor.Title, origin, descriptor, new(id, "draft", DateTimeOffset.UtcNow), null);
        try
        {
            foreach (var file in snapshot.Files) AtomicFile.Write(FilePath(id, file.Descriptor.Ordinal), file.Bytes);
            Write(receipt);
        }
        catch { Remove(id); throw; }
        return receipt;
    }

    public void Write(SubmissionReceipt receipt)
    {
        var encrypted = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(receipt, MarketJson.Options), null, DataProtectionScope.CurrentUser);
        AtomicFile.Write(ReceiptPath(receipt.Id), encrypted);
        if (receipt.Status.State is not ("draft" or "finalizing")) ClearFiles(receipt.Id);
    }

    public SubmissionReceipt[] List()
    {
        Unreadable = 0;
        if (!Directory.Exists(root)) return [];
        var receipts = new List<SubmissionReceipt>();
        foreach (var path in Directory.EnumerateDirectories(root))
        {
            var id = Path.GetFileName(path);
            if (!Guid.TryParseExact(id, "D", out _) || !File.Exists(ReceiptPath(id))) continue;
            try
            {
                var file = ReceiptPath(id);
                if (new FileInfo(file).Length > 512 * 1024) throw new InvalidDataException();
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                var receipt = JsonSerializer.Deserialize<SubmissionReceipt>(bytes, MarketJson.Options);
                if (receipt?.Id != id || receipt.Status == null) throw new InvalidDataException();
                receipts.Add(receipt);
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                Unreadable++;
            }
        }
        return receipts.OrderByDescending(r => r.Status.UpdatedAt).ToArray();
    }

    public static (string Id, string Secret) Parse(string text)
    {
        var parts = text.Trim().Split('.');
        if (parts.Length != 3 || parts[0] != "rdbd1" || !Guid.TryParseExact(parts[1], "D", out _) || parts[2].Length != 43 ||
            !parts[2].All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'))
            throw new InvalidDataException("Enter the complete tracking code from My submissions.");
        return (parts[1], parts[2]);
    }

    public void Remove(string id)
    {
        if (!Guid.TryParseExact(id, "D", out _)) throw new InvalidDataException("Invalid tracking code.");
        var folder = Path.GetDirectoryName(ReceiptPath(id))!;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
    private void ClearFiles(string id)
    {
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(ReceiptPath(id))!, "*.ini")) File.Delete(file);
    }
}
