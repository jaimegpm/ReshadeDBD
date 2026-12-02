using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ReshadeDBD.Installer;

internal static class ReleaseDownload
{
    private const string SetupAsset = "ReshadeDBD.Desktop-win-Setup.exe";

    internal static async Task FetchAsync(HttpClient client, string repo, string destination)
    {
        var repository = new Uri(repo);
        var endpoint = "https://api.github.com/repos" + repository.AbsolutePath + "/releases/latest";
        using var metadata = await client.GetAsync(endpoint);
        VerifyResponse(metadata);
        using var json = await metadata.Content.ReadAsStreamAsync();
        var release = new DataContractJsonSerializer(typeof(Release)).ReadObject(json) as Release;
        var asset = release?.Assets?.SingleOrDefault(a => a.Name == SetupAsset);
        if (asset == null || string.IsNullOrEmpty(release?.Tag) ||
            asset.Url != repo + "/releases/download/" + Uri.EscapeDataString(release!.Tag!) + "/" + SetupAsset ||
            asset.Size <= 0 || asset.Digest == null || asset.Digest.Length != 71 || !asset.Digest.StartsWith("sha256:", StringComparison.Ordinal))
            throw new InvalidDataException("This release does not contain a verified Windows installer.");

        var partial = destination + ".partial";
        try
        {
            await SaveAsync(client, asset, partial);
            File.Move(partial, destination);
        }
        finally { File.Delete(partial); }
    }

    private static async Task SaveAsync(HttpClient client, Asset asset, string destination)
    {
        using var response = await client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead);
        VerifyResponse(response);
        using var input = await response.Content.ReadAsStreamAsync();
        using var hash = SHA256.Create();
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        using var timeout = new CancellationTokenSource();
        using var abort = timeout.Token.Register(input.Dispose);
        var buffer = new byte[81920];
        long received = 0;
        while (true)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token);
            if (count == 0) break;
            received += count;
            if (received > asset.Size) throw new InvalidDataException("The download exceeds its published size.");
            hash.TransformBlock(buffer, 0, count, buffer, 0);
            await output.WriteAsync(buffer, 0, count);
        }
        hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        var actual = BitConverter.ToString(hash.Hash!).Replace("-", "");
        if (received != asset.Size || !string.Equals(asset.Digest!.Substring(7), actual, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The download did not match the published release. Please try again.");
    }

    private static void VerifyResponse(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidDataException($"GitHub returned HTTP {(int)response.StatusCode}. Try again later.");
    }

    [DataContract]
    private sealed class Release
    {
        [DataMember(Name = "tag_name")] public string? Tag { get; set; }
        [DataMember(Name = "assets")] public Asset[]? Assets { get; set; }
    }

    [DataContract]
    private sealed class Asset
    {
        [DataMember(Name = "name")] public string? Name { get; set; }
        [DataMember(Name = "browser_download_url")] public string? Url { get; set; }
        [DataMember(Name = "size")] public long Size { get; set; }
        [DataMember(Name = "digest")] public string? Digest { get; set; }
    }
}
