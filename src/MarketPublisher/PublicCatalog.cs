using System.Security.Cryptography;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market.Publisher;

internal static class PublicCatalog
{
    private const string Remote = "https://github.com/jaimegpm/ReshadeDBD-Market.git";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };

    public static async Task<MarketCatalog> Online() => MarketTrust.Verify(await Download(MarketTrust.CatalogOrigin+"catalog.json", MarketTrust.MaxEnvelope));

    private static async Task<byte[]> Download(string uri, int maximum)
    {
        using var response = await Http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maximum) throw new InvalidDataException("A served file exceeds its limit.");
        using var stream = await response.Content.ReadAsStreamAsync();
        using var result = new MemoryStream();
        byte[] buffer = new byte[16384];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        int count;
        while ((count = await stream.ReadAsync(buffer, deadline.Token)) != 0)
        {
            if (result.Length+count > maximum) throw new InvalidDataException("A served file exceeds its limit.");
            await result.WriteAsync(buffer.AsMemory(0,count),deadline.Token);
        }
        return result.ToArray();
    }

    public static async Task Configure(string origin)
    {
        if (!MarketTrust.IsOrigin(origin)) throw new InvalidDataException("Enter an HTTPS origin without a path.");
        var health = JsonSerializer.Deserialize<JsonElement>(await Download(origin+"/v1/health",4096));
        if (health.GetProperty("service").GetString() != "ReshadeDBD Market" || health.GetProperty("schemaVersion").GetInt32() != 1 || !health.GetProperty("ready").GetBoolean())
            throw new InvalidDataException("Intake has not confirmed its private review integration.");
        await Write(c => c.IntakeOrigin == origin ? null : c with { IntakeOrigin = origin }, null, "Configure submission service", () => Task.CompletedTask);
        await WaitFor(c => c.IntakeOrigin == origin);
    }

    public static async Task Publish(Review review, CatalogPack pack, string objectFolder)
    {
        Task Check() => CheckApproval(review);
        await Write(c =>
        {
            var old = c.Packs.SingleOrDefault(p => p.Id == pack.Id);
            if (old?.ReviewDigest == pack.ReviewDigest) return null;
            if (old != null && !string.Equals(old.CreatorName,pack.CreatorName,StringComparison.Ordinal))
                throw new InvalidDataException("The existing listing belongs to a different creator.");
            var packs = c.Packs.Where(p => p.Id != pack.Id).Append(pack).OrderBy(p => p.Title,StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id).ToArray();
            return c with { Packs = packs };
        },objectFolder,"Publish reviewed preset pack",Check);
        var catalog = await WaitFor(c => c.Packs.Any(p => p.Id == pack.Id && p.ReviewDigest == review.Digest));
        await ConfirmServed(review,catalog.Packs.Single(p => p.Id == pack.Id));
    }

    public static async Task ConfirmServed(Review review, CatalogPack pack)
    {
        IEnumerable<(string path, long size, string hash)> Objects()
        {
            foreach (var f in pack.Files) yield return (f.Sha256+".ini",f.ByteLength,f.Sha256);
            foreach (var pair in pack.Files.Select(f => f.Preview).Concat(pack.Assignments.Select(a => a.Preview)))
                foreach (var i in new[]{pair.Original,pair.Filtered,pair.Thumbnail}) yield return (i.Sha256+"."+i.Type,i.ByteLength,i.Sha256);
        }
        await Parallel.ForEachAsync(Objects().DistinctBy(o => o.path), new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (o,_) =>
        {
            var bytes = await Download(MarketTrust.CatalogOrigin+"objects/"+o.path,checked((int)o.size));
            if (bytes.LongLength != o.size || MarketPolicy.Digest(bytes) != o.hash) throw new InvalidDataException("A published object does not match the reviewed bytes.");
        });
        if (!(await Online()).Packs.Any(p => p.Id == pack.Id && p.RevisionId == pack.RevisionId && p.ReviewDigest == review.Digest))
            throw new InvalidOperationException("The listing changed before public delivery was confirmed.");
        await CheckApproval(review);
        await PrivateReview.MarkPublished(review,pack);
    }

    public static async Task Withdraw(string packId)
    {
        if (!MarketTrust.IsId(packId)) throw new InvalidDataException("Invalid pack ID.");
        await Write(c => c.Packs.Any(p => p.Id == packId) ? c with { Packs = c.Packs.Where(p => p.Id != packId).ToArray() } : null,
            null,"Withdraw preset pack",() => Task.CompletedTask);
        await WaitFor(c => c.Packs.All(p => p.Id != packId));
    }

    private static async Task CheckApproval(Review review)
    {
        if (!await PrivateReview.Approved(review)) throw new InvalidOperationException("The exact proposal no longer has owner approval.");
    }

    private static async Task Write(Func<MarketCatalog,MarketCatalog?> change, string? objects, string message, Func<Task> preflight)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            using var job = new Job();
            string directory = Path.Combine(job.Folder,"catalog");
            await Processes.Run("git",["clone","--quiet","--depth","1","--branch","main",Remote,directory],job.Folder);
            Task<string> Git(params string[] args) => Processes.Run("git",args,directory);
            string before = (await Git("rev-parse","HEAD")).Trim();
            var current = CatalogSigning.Read(directory);
            var next = change(current);
            if (next == null) return;
            if (objects != null)
            {
                string destination = Directory.CreateDirectory(Path.Combine(directory,"objects")).FullName;
                foreach (string source in Directory.EnumerateFiles(objects))
                {
                    string name = Path.GetFileName(source), hash = Path.GetFileNameWithoutExtension(name);
                    if (!MarketPolicy.IsDigest(hash) || Path.GetExtension(name) is not (".ini" or ".jpg" or ".png"))
                        throw new InvalidDataException("The staged catalog contains an unexpected object.");
                    string path = Path.Combine(destination,name);
                    if (File.Exists(path))
                    {
                        if (MarketPolicy.Digest(File.ReadAllBytes(path)) != hash) throw new InvalidDataException("A public object has been altered.");
                    }
                    else File.Copy(source,path);
                }
                await Git("add","--","objects");
            }
            CatalogSigning.Write(directory,next with { Sequence = checked(current.Sequence+1), PublishedAt = DateTimeOffset.UtcNow });
            await Git("add","--","catalog.json");
            await Git("-c","user.name=jaimegpm","-c","user.email=168587540+jaimegpm@users.noreply.github.com","commit","-qm",message);
            await preflight();
            try { await Git("push","origin","HEAD:main"); return; }
            catch (IOException) when (attempt < 2)
            {
                string remote = await Git("ls-remote","--heads","origin","main");
                if (remote.StartsWith(before,StringComparison.Ordinal)) throw;
            }
        }
        throw new IOException("The public catalog changed repeatedly. Retry against its latest revision.");
    }

    private static async Task<MarketCatalog> WaitFor(Func<MarketCatalog,bool> match)
    {
        var deadline = DateTime.UtcNow.AddMinutes(4);
        while (DateTime.UtcNow < deadline)
        {
            try { var c = await Online(); if (match(c)) return c; }
            catch (HttpRequestException) { }
            await Task.Delay(TimeSpan.FromSeconds(6));
        }
        throw new TimeoutException("The CDN has not confirmed the signed catalog yet. Repeat the command to reconcile.");
    }
}
