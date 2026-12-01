namespace ReshadeDBD.Integration.Effects;

internal sealed record EffectPackage(string Name, Uri Download, string Shaders, string Textures, bool Required,
    HashSet<string> Files, HashSet<string> Denied);

internal sealed record EffectPlan(Dictionary<EffectPackage, HashSet<string>> Downloads, string[] Unlisted, string[] Ambiguous);

internal sealed class EffectCatalog
{
    internal static readonly Uri Address = new("https://raw.githubusercontent.com/crosire/reshade-shaders/list/EffectPackages.ini");
    internal IReadOnlyList<EffectPackage> Packages { get; }

    internal EffectCatalog(string content)
    {
        var packages = new List<EffectPackage>();
        foreach (var section in IniSettings.Entries(content.Split('\n')).GroupBy(e => e.Section))
        {
            var fields = section.ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase);
            if (!fields.TryGetValue("PackageName", out var name) || !fields.TryGetValue("InstallPath", out var shaders) ||
                !Uri.TryCreate(fields.GetValueOrDefault("DownloadUrl"), UriKind.Absolute, out var url) ||
                url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0) continue;

            var files = Names("EffectFiles");
            var denied = Names("DenyEffectFiles");
            files.ExceptWith(denied);
            packages.Add(new(name, url, Subfolder(shaders, "Shaders"), Subfolder(fields.GetValueOrDefault("TextureInstallPath", ""), "Textures"),
                fields.GetValueOrDefault("Required") == "1", files, denied));

            HashSet<string> Names(string key) => IniSettings.Values(fields.GetValueOrDefault(key, "")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        if (packages.Count == 0 || !packages.Any(p => p.Files.Count > 0))
            throw new InvalidDataException("ReShade's effect catalog could not be read. Try again later.");
        Packages = packages;
    }

    private static string Subfolder(string path, string kind)
    {
        var parts = EffectArchive.SafeParts(path);
        var index = Array.FindIndex(parts, p => p.Equals(kind, StringComparison.OrdinalIgnoreCase));
        return Path.Combine([kind, .. parts[(index + 1)..]]);
    }

    internal EffectPlan Resolve(IEnumerable<string> missing)
    {
        var downloads = new Dictionary<EffectPackage, HashSet<string>>();
        var unlisted = new List<string>();
        var ambiguous = new List<string>();
        foreach (var file in missing.Order(StringComparer.OrdinalIgnoreCase))
        {
            var providers = Packages.Where(p => p.Files.Contains(file)).ToArray();
            if (providers.Length == 0) { unlisted.Add(file); continue; }
            if (providers.Length > 1) { ambiguous.Add(file); continue; }
            if (!downloads.TryGetValue(providers[0], out var selected))
                downloads.Add(providers[0], selected = new(StringComparer.OrdinalIgnoreCase));
            selected.Add(file);
        }
        if (downloads.Count > 0)
            foreach (var required in Packages.Where(p => p.Required))
                downloads.TryAdd(required, new(StringComparer.OrdinalIgnoreCase));
        return new(downloads, unlisted.ToArray(), ambiguous.ToArray());
    }
}
