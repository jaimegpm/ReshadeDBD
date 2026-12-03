using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market;

internal sealed record CatalogSnapshot(MarketCatalog Catalog, DateTimeOffset CheckedAt, string? Notice);

internal sealed class MarketFeed(string root, HttpClient http, Uri origin, Func<byte[], MarketCatalog> verify)
{
    internal static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    }) { Timeout = TimeSpan.FromSeconds(35) };

    private sealed record CachedIndex(byte[] Signed, string? Tag, DateTimeOffset CheckedAt);
    private readonly string index = Path.Combine(root, "index.json");
    private readonly string objects = Path.Combine(root, "Objects");

    public async Task<CatalogSnapshot> RefreshAsync(CancellationToken token)
    {
        CachedIndex? old = null;
        MarketCatalog? previous = null;
        try
        {
            if (File.Exists(index))
            {
                if (new FileInfo(index).Length > 20 * 1024 * 1024) throw new InvalidDataException();
                old = JsonSerializer.Deserialize<CachedIndex>(await File.ReadAllBytesAsync(index, token));
                if (old?.Signed is { Length: > 0 }) previous = verify(old.Signed);
                else old = null;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or CryptographicException or FormatException or InvalidDataException) { old = null; }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, "catalog.json"));
            if (EntityTagHeaderValue.TryParse(old?.Tag, out var etag)) request.Headers.IfNoneMatch.Add(etag);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var now = DateTimeOffset.UtcNow;
            if (response.StatusCode == HttpStatusCode.NotModified && old != null && previous != null)
            {
                AtomicFile.Write(index, JsonSerializer.SerializeToUtf8Bytes(old with { CheckedAt = now }));
                return new(previous, now, null);
            }
            response.EnsureSuccessStatusCode();
            var bytes = await ReadBoundedAsync(response.Content, MarketTrust.MaxEnvelope, token);
            var catalog = verify(bytes);
            if (previous != null && (catalog.Sequence < previous.Sequence ||
                catalog.Sequence == previous.Sequence && !SamePayload(bytes, old!.Signed)))
                throw new InvalidDataException("This catalog conflicts with the last verified edition.");
            AtomicFile.Write(index, JsonSerializer.SerializeToUtf8Bytes(new CachedIndex(bytes, response.Headers.ETag?.ToString(), now)));
            return new(catalog, now, null);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or IOException or TaskCanceledException or CryptographicException or InvalidDataException or FormatException or JsonException)
        {
            var notice = ex is HttpRequestException or TaskCanceledException ? "Market is offline." : "This catalog could not be verified.";
            if (previous == null || old == null) throw new InvalidDataException(notice + " Choose Refresh to try again.", ex);
            return new(previous, old.CheckedAt, notice + " Showing the last verified catalog.");
        }
    }

    private static bool SamePayload(byte[] first, byte[] second) =>
        JsonSerializer.Deserialize<CatalogEnvelope>(first, MarketJson.Options)?.Payload == JsonSerializer.Deserialize<CatalogEnvelope>(second, MarketJson.Options)?.Payload;

    public async Task<byte[]> PresetAsync(CatalogFile file, CancellationToken token)
    {
        var bytes = await ObjectAsync(file.Sha256, "ini", checked((int)file.ByteLength), 256 * 1024, token);
        MarketPolicy.ValidateFile(file.RelativePath, bytes);
        return bytes;
    }

    public async Task<BitmapSource> PhotoAsync(ImageObject photo, int width, CancellationToken token)
    {
        var bytes = await ObjectAsync(photo.Sha256, photo.Type, photo.ByteLength, 8 * 1024 * 1024, token);
        return await Task.Run(() =>
        {
            using var input = new MemoryStream(bytes, false);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth != photo.Width || frame.PixelHeight != photo.Height || photo.Width is <= 0 or > 4096 || photo.Height is <= 0 or > 4096)
                throw new InvalidDataException("This preview has unexpected dimensions.");
            input.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = Math.Min(width, photo.Width);
            bitmap.StreamSource = input;
            bitmap.EndInit();
            bitmap.Freeze();
            return (BitmapSource)bitmap;
        }, token);
    }

    private async Task<byte[]> ObjectAsync(string hash, string type, int length, int limit, CancellationToken token)
    {
        if (!MarketPolicy.IsDigest(hash) || type is not ("ini" or "jpg" or "png") || length <= 0 || length > limit)
            throw new InvalidDataException("This catalog item is invalid.");
        var name = hash + "." + type;
        var path = Path.Combine(objects, name);
        if (File.Exists(path) && new FileInfo(path).Length == length)
        {
            var cached = await File.ReadAllBytesAsync(path, token);
            if (Digest(cached) == hash) return cached;
        }
        using var response = await http.GetAsync(new Uri(origin, "objects/" + name), HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        var bytes = await ReadBoundedAsync(response.Content, length, token);
        if (bytes.Length != length || Digest(bytes) != hash) throw new InvalidDataException("The download did not match its catalog entry. Try again.");
        AtomicFile.Write(path, bytes);
        return bytes;
    }

    internal static async Task<byte[]> ReadBoundedAsync(HttpContent content, int maximum, CancellationToken token)
    {
        if (content.Headers.ContentLength > maximum) throw new InvalidDataException("The download exceeds its size limit.");
        using var input = await content.ReadAsStreamAsync(token);
        using var result = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        {
            if (result.Length + count > maximum) throw new InvalidDataException("The download exceeds its size limit.");
            result.Write(buffer, 0, count);
        }
        return result.ToArray();
    }

    internal static string Digest(byte[] bytes) => MarketPolicy.Digest(bytes);

    public void TrimCache()
    {
        if (!Directory.Exists(objects)) return;
        long used = 0;
        foreach (var file in new DirectoryInfo(objects).EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc))
        {
            used += file.Length;
            if (used > 96 * 1024 * 1024) file.Delete();
        }
    }
}

internal static class AtomicFile
{
    internal static void Write(string file, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temporary, file, true);
        }
        finally { File.Delete(temporary); }
    }
}
