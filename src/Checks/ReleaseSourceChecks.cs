using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using ReshadeDBD.Installer;
using ReshadeDBD.Windows;
using Velopack;
using Velopack.Logging;
using Velopack.NuGet;
using Velopack.Sources;

internal static class ReleaseSourceChecks
{
    private const string Repository = "https://github.com/example/presets";
    private const string Setup = "ReshadeDBD.Desktop-win-Setup.exe";

    internal static async Task Run(string root, Action<bool, string> check)
    {
        var requests = new Requests();
        var source = new StableReleaseSource(Repository, requests);
        var logger = new NullVelopackLogger();
        await source.GetReleaseFeed(logger, "ReshadeDBD.Desktop", "win");
        check(requests.Urls.Count == 1 && new Uri(requests.Urls[0]).AbsolutePath.EndsWith("/releases/latest/download/releases.win.json"), "a scheduled check requests only the stable manifest");
        var asset = new VelopackAsset { FileName = "ReshadeDBD.Desktop-1.3.0-full.nupkg", Version = SemanticVersion.Parse("1.3.0") };
        await source.DownloadReleaseEntry(logger, asset, root, _ => { }, CancellationToken.None);
        check(requests.Urls[1] == Repository + "/releases/download/v1.3.0/" + asset.FileName, "a download stays pinned to its offered tag when latest changes");

        byte[] bytes = [11, 24, 78, 212];
        var hash = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var location = Repository + "/releases/download/v1.3.0/" + Setup;
        var target = Path.Combine(root, "Setup.exe");
        var handler = new GitHubRelease(bytes);
        using var client = new HttpClient(handler);
        async Task Fetch(string url, string digest, int size)
        {
            handler.Json = JsonSerializer.Serialize(new { tag_name = "v1.3.0", assets = new[] { new { name = Setup, browser_download_url = url, size, digest } } });
            await ReleaseDownload.FetchAsync(client, Repository, target);
        }
        foreach (var invalid in new[] { (location, "sha256:" + new string('0', 64), bytes.Length), (location, hash, 15), ("https://example.com/payload.exe", hash, bytes.Length) })
        {
            try { await Fetch(invalid.Item1, invalid.Item2, invalid.Item3); throw new Exception("Invalid download accepted."); }
            catch (InvalidDataException) { }
        }
        check(!File.Exists(target) && !File.Exists(target + ".partial") && handler.PayloadRequests == 2, "foreign installer URLs, corrupted bytes and incomplete downloads cannot produce an executable");
        await Fetch(location, hash, bytes.Length);
        check(File.ReadAllBytes(target).SequenceEqual(bytes) && !File.Exists(target + ".partial"), "the wizard publishes a complete verified payload after a retry");
    }

    private sealed class GitHubRelease(byte[] payload) : HttpMessageHandler
    {
        internal string Json { get; set; } = "";
        internal int PayloadRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            HttpContent body;
            if (request.RequestUri!.Host == "api.github.com") body = new StringContent(Json);
            else { PayloadRequests++; body = new ByteArrayContent(payload); }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
        }
    }

    private sealed class Requests : IFileDownloader
    {
        internal List<string> Urls { get; } = [];

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30)
        {
            Urls.Add(url);
            return Task.FromResult("""{"Assets":[]}""");
        }

        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers = null, double timeout = 30, CancellationToken cancelToken = default)
        {
            Urls.Add(url);
            return Task.CompletedTask;
        }

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30) => throw new NotSupportedException();
    }
}
