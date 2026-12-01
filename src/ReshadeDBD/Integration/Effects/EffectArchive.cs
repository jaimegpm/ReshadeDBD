using System.IO.Compression;

namespace ReshadeDBD.Integration.Effects;

internal static class EffectArchive
{
    private static readonly HashSet<string> Headers = new(StringComparer.OrdinalIgnoreCase) { ".fxh", ".h", ".hlsl", ".hlsli", ".inc", ".inl" };
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".dds", ".bmp", ".tga", ".hdr", ".psd" };

    internal static string[] SafeParts(string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("An effect package contains an invalid path.");
        var parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        foreach (var part in parts)
            if (part == ".." || part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("An effect package contains an invalid path.");
        return parts;
    }

    internal static void Stage(string zip, EffectPackage package, HashSet<string> wanted, string stage, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(zip);
        var entries = archive.Entries.Where(e => e.Name.Length > 0).ToArray();
        var shaderRoot = SourceRoot(entries, "Shaders", e => IsShader(e.Name) || Headers.Contains(Path.GetExtension(e.Name)));
        var textureRoot = SourceRoot(entries, "Textures", e => Images.Contains(Path.GetExtension(e.Name)));
        static bool Under(ZipArchiveEntry e, string? root) => root != null && e.FullName.Replace('\\', '/').StartsWith(root, StringComparison.OrdinalIgnoreCase);
        if (!package.Required && !entries.Any(e => Under(e, shaderRoot) && wanted.Contains(e.Name))) return;

        long extracted = 0;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(entry.Name);
            string relative;
            string destination;
            if (Under(entry, shaderRoot) && (Headers.Contains(extension) || IsShader(entry.Name)))
            {
                if (package.Denied.Contains(entry.Name)) continue;
                // The official setup keeps shared sources that are not individually selectable in the catalog.
                if (IsShader(entry.Name) && !wanted.Contains(entry.Name) && (package.Files.Contains(entry.Name) || wanted.Count == 0)) continue;
                relative = entry.FullName[shaderRoot!.Length..];
                destination = package.Shaders;
            }
            else if (Under(entry, textureRoot) && Images.Contains(extension))
            {
                relative = entry.FullName[textureRoot!.Length..];
                destination = package.Textures;
            }
            else continue;

            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The effect package contains an unsupported file link.");
            var file = Path.Combine(stage, destination, Path.Combine(SafeParts(relative)));
            extracted = checked(extracted + entry.Length);
            if (extracted > 2L * 1024 * 1024 * 1024) throw new InvalidDataException("The effect package is too large to unpack.");
            if (File.Exists(file)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            entry.ExtractToFile(file);
        }
    }

    internal static bool IsShader(string name) => Path.GetExtension(name).Equals(".fx", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(name).Equals(".addonfx", StringComparison.OrdinalIgnoreCase);

    private static string? SourceRoot(ZipArchiveEntry[] entries, string folder, Func<ZipArchiveEntry, bool> relevant)
    {
        var paths = entries.Where(relevant).Select(e => e.FullName.Replace('\\', '/')).ToArray();
        if (paths.Length == 0) return null;
        var marker = "/" + folder + "/";
        var named = paths.Select(path => "/" + path).Select(path =>
        {
            var index = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            return index < 0 ? null : path[1..(index + marker.Length)];
        }).Where(path => path != null).OrderBy(path => path!.Length).FirstOrDefault();
        if (named != null) return named;
        var prefix = paths[0][..(paths[0].LastIndexOf('/') + 1)];
        foreach (var path in paths)
            while (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                prefix = prefix[..(prefix.TrimEnd('/').LastIndexOf('/') + 1)];
        return prefix;
    }
}
