using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market.Publisher;

internal sealed record RenderMap(string Id, string Scene, string Photo);
internal sealed record RenderEvidence(string Photo, string Preset, string Renderer, JsonElement Runtime);

internal sealed class ReferenceRender
{
    private readonly string executable, game, job, objects;
    private readonly Dictionary<string, PreviewPair> previews = [];
    public ReferenceRender(string app, string game, string workspace)
    {
        executable = Path.GetFullPath(app);
        this.game = Path.GetFullPath(game);
        if (!File.Exists(executable) || !Directory.Exists(this.game)) throw new IOException("Choose a built ReshadeDBD executable and a configured game folder.");
        job = workspace;
        objects = Directory.CreateDirectory(Path.Combine(job, "objects")).FullName;
    }

    public async Task<CatalogPack> Build(Review review)
    {
        string export = Path.Combine(job, "maps.json");
        await RunRenderer(["--market-maps", export],job);
        var maps = JsonSerializer.Deserialize<RenderMap[]>(File.ReadAllBytes(export),MarketJson.Options)?.ToDictionary(m => m.Id)
            ?? throw new InvalidDataException("The renderer did not export its reference maps.");
        if (maps.Count == 0 || !maps.Keys.All(MarketPolicy.IsMapId)) throw new InvalidDataException("The renderer has no valid official maps.");
        var descriptor = review.Data.Submission;
        var assignments = new List<CatalogAssignment>();
        var files = new List<CatalogFile>();
        var rendererHash = MarketPolicy.Digest(File.ReadAllBytes(executable));
        foreach (var f in descriptor.Files)
        {
            var bytes = review.Files[f.Ordinal];
            var effects = MarketPolicy.ValidateFile(f.RelativePath, bytes);
            Put("ini", bytes);
            string fileId = FileId(review.Data.PackId, f.RelativePath);
            PreviewPair? first = null;
            foreach (var a in descriptor.ProposedAssignments.Where(a => a.FileOrdinal == f.Ordinal))
            {
                if (!maps.TryGetValue(a.MapId,out var map)) throw new InvalidDataException("Unknown reviewed map: " + a.MapId);
                var pair = await Render(map,bytes,f.Sha256,rendererHash);
                assignments.Add(new(a.MapId,fileId,pair));
                first ??= pair;
            }
            first ??= await Render(maps.Values.OrderBy(m => m.Id,StringComparer.Ordinal).First(),bytes,f.Sha256,rendererHash);
            files.Add(new(fileId,f.RelativePath,f.ByteLength,f.Sha256,effects,first));
        }
        var revision = MarketPolicy.Digest(JsonSerializer.SerializeToUtf8Bytes(new { review.Digest, files, assignments },MarketJson.Options));
        string? defaultId = descriptor.DefaultFileOrdinal is int n ? files[n].Id : null;
        return new(review.Data.PackId,revision,descriptor.Title,descriptor.CreatorName,descriptor.SourceUrl,defaultId,[.. files],[.. assignments],review.Digest);
    }

    private async Task<PreviewPair> Render(RenderMap map, byte[] preset, string presetHash, string rendererHash)
    {
        string source = Path.GetFullPath(map.Photo);
        string root = Path.Combine(Path.GetDirectoryName(executable)!, "Assets", "Maps") + Path.DirectorySeparatorChar;
        if (!source.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !source.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A reference image is outside the built map library.");
        for (string? p = source; p != null && p.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase); p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("The map library contains a link.");
        var photo = File.ReadAllBytes(source);
        string photoHash = MarketPolicy.Digest(photo), key = photoHash+presetHash;
        if (previews.TryGetValue(key,out var existing)) return existing with { Scene = map.Scene };
        string work = Directory.CreateDirectory(Path.Combine(job, "render", key)).FullName;
        File.WriteAllBytes(Path.Combine(work,"source.jpg"),photo);
        File.WriteAllBytes(Path.Combine(work,"preset.ini"),preset);
        await RunRenderer(["--market-render",work,game],work);
        var original = Picture(work,"original.jpg");
        var filtered = Picture(work,"filtered.jpg");
        var thumbnail = Picture(work,"thumb.jpg");
        if (original.Width != filtered.Width || original.Height != filtered.Height || thumbnail.Width > 480 || thumbnail.Height > 270)
            throw new InvalidDataException("The renderer produced different reference dimensions.");
        string facts = Path.Combine(work,"render.json");
        var runtime = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(facts));
        if (!MarketPolicy.IsDigest(runtime.GetProperty("runtimeSha256").GetString()) || !MarketPolicy.IsDigest(runtime.GetProperty("effectsSha256").GetString()))
            throw new InvalidDataException("The renderer did not identify its runtime and compiled effects.");
        File.WriteAllBytes(Path.Combine(work, "evidence.json"), JsonSerializer.SerializeToUtf8Bytes(new RenderEvidence(photoHash,presetHash,rendererHash,runtime),MarketJson.Options));
        var pair = new PreviewPair(map.Scene,original,filtered,thumbnail);
        previews.Add(key,pair);
        return pair;
    }

    private Task<string> RunRenderer(string[] args, string directory)
    {
        var config = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.ChangeExtension(executable,".runtimeconfig.json"))).GetProperty("runtimeOptions");
        if (config.TryGetProperty("framework",out _) || config.TryGetProperty("frameworks",out _))
        {
            string dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","dotnet.exe");
            return Processes.Run(dotnet,[Path.ChangeExtension(executable,".dll"),.. args],directory,renderer:true,seconds:120);
        }
        return Processes.Run(executable,args,directory,renderer:true,seconds:120);
    }

    private ImageObject Picture(string folder, string name)
    {
        var file = new FileInfo(Path.Combine(folder,name));
        if (!file.Exists || file.Length is < 4 or > MarketTrust.MaxPayload) throw new InvalidDataException("The renderer produced an invalid image.");
        var bytes = File.ReadAllBytes(file.FullName);
        if (bytes[0] != 255 || bytes[1] != 216) throw new InvalidDataException("A rendered preview is not a JPEG.");
        using var stream = new MemoryStream(bytes, false);
        using var image = Image.FromStream(stream,true,true);
        if (image.Width is < 1 or > 1920 || image.Height is < 1 or > 1080) throw new InvalidDataException("The rendered preview exceeds its dimension limit.");
        return new("jpg",Put("jpg",bytes),bytes.Length,image.Width,image.Height);
    }

    private string Put(string extension, byte[] bytes)
    {
        string digest = MarketPolicy.Digest(bytes), path = Path.Combine(objects,digest+"."+extension);
        if (!File.Exists(path)) File.WriteAllBytes(path,bytes);
        return digest;
    }

    private static string FileId(string packId, string path)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(packId + "/" + path.Normalize().ToUpperInvariant()));
        digest[6] = (byte)((digest[6] & 15) | 128);
        digest[8] = (byte)((digest[8] & 63) | 128);
        return new Guid(digest.AsSpan(0,16),bigEndian:true).ToString("D");
    }
}
