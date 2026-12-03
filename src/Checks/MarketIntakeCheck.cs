using ReshadeDBD.Market;
using ReshadeDBD.Market.Contracts;

internal static class MarketIntakeCheck
{
    internal static async Task Run(string value)
    {
        if (!int.TryParse(value, out var port) || port is < 1 or > 65535) throw new ArgumentException("Supply the local Worker port.");
        var temp = Directory.CreateTempSubdirectory("ReshadeDBD-intake-");
        try
        {
            var folder = temp.CreateSubdirectory("Pack");
            File.WriteAllText(Path.Combine(folder.FullName, "Autohaven.ini"), "Techniques=\n; integration check\n");
            var snapshot = SubmissionFolder.Read(folder.FullName, default);
            var descriptor = new DraftDescriptor(1, "Desktop test pack", "Test creator", "self", null, true,
                snapshot.Files.Select(f => f.Descriptor).ToArray(), [new("autohavenwreckers", 0)], 0);
            using var http = new HttpClient(new Loopback(port));
            var first = new SubmissionStore(Path.Combine(temp.FullName, "First profile"));
            const string origin = "https://review.example.org";
            var receipt = first.Create(descriptor, snapshot, origin);
            var pending = await new SubmissionClient(http, first).SendAsync(receipt, origin, new Progress<string>(), default);
            if (pending.Status.State != "pending") throw new InvalidDataException("The private review was not created.");
            var other = new SubmissionStore(Path.Combine(temp.FullName, "Second profile"));
            var lookup = new SubmissionClient(http, other);
            var tracked = await lookup.TrackAsync(receipt.Code, origin, default);
            if (tracked.Status.State != "pending" || other.List().Single().Id != pending.Id) throw new InvalidDataException("Tracking did not survive restoring the code.");
            var last = receipt.Secret[^1];
            string wrong = receipt.Code[..^1] + (last == 'A' ? 'B' : 'A');
            try { await lookup.TrackAsync(wrong, origin, default); throw new Exception("A wrong receipt was accepted."); }
            catch (InvalidDataException ex) when (ex.Message.Contains("tracking code", StringComparison.OrdinalIgnoreCase)) { }
            Console.WriteLine("PASS  desktop submit and receipt recovery through the local Worker, D1 and isolated GitHub review");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Loopback(int port) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false })
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            request.RequestUri = new Uri("http://127.0.0.1:" + port + request.RequestUri!.AbsolutePath);
            return base.SendAsync(request, token);
        }
    }
}
