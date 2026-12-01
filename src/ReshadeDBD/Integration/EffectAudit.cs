using ReshadeDBD.Library;

namespace ReshadeDBD.Integration;

public sealed record EffectRequirements(Dictionary<string, string> Files, string[] Unqualified)
{
    public static EffectRequirements Read(string path)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unnamed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var technique in IniSettings.Values(ReadEnabled(path) ?? ""))
        {
            if (technique.Length == 0) continue;
            var at = technique.IndexOf('@');
            if (at <= 0 || at == technique.Length - 1) unnamed.Add(technique);
            else files.TryAdd(technique[(at + 1)..].Trim(), technique);
        }
        return new(files, unnamed.Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public static bool IsPreset(string path) => ReadEnabled(path, identifyOnly: true) != null;

    private static string? ReadEnabled(string path, bool identifyOnly = false)
    {
        var root = true;
        var hasSorting = false;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.AsSpan().Trim();
            if (line.StartsWith("[")) { root = line.SequenceEqual("[]"); continue; }
            if (!root || !line.StartsWith("Technique", StringComparison.OrdinalIgnoreCase)) continue;
            var split = line.IndexOf('=');
            if (split < 0) continue;
            var key = line[..split].Trim();
            if (key.Equals("Techniques", StringComparison.OrdinalIgnoreCase)) return identifyOnly ? "" : line[(split + 1)..].ToString();
            if (!key.Equals("TechniqueSorting", StringComparison.OrdinalIgnoreCase)) continue;
            if (identifyOnly) return "";
            hasSorting = true;
        }
        return hasSorting ? "" : null;
    }

}

public sealed record EffectReport(bool Checked, string[] Required, string[] Missing, string[] SetupTechniques, string[] Unqualified, string[] Unreadable)
{
    public int Present => Required.Length - Missing.Length;
    public string Badge => Unreadable.Length > 0 ? "Check files" : !Checked ? "" :
        Missing.Length > 0 ? $"{Missing.Length} missing" : Unqualified.Length > 0 ? "Unverified" : "";
    public string Summary => !Checked ? "Set up ReShade to check these effect files." :
        Required.Length == 0 && Unqualified.Length == 0 && Unreadable.Length == 0 ? "No effects enabled." :
        $"{Present} of {Required.Length} named effect files found.";
    public static EffectReport Empty { get; } = new(false, [], [], [], [], []);
}

public sealed class EffectAudit
{
    private sealed record Cached(long Size, DateTime Write, EffectRequirements Requirements);
    private readonly Dictionary<string, Cached> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EffectReport> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EffectReport> packs = new(StringComparer.Ordinal);
    public int InstalledCount { get; private init; }
    public EffectReport For(Preset preset) => files.GetValueOrDefault(preset.FilePath, EffectReport.Empty);
    public EffectReport ForPack(string id) => packs.GetValueOrDefault(id, EffectReport.Empty);

    public static EffectAudit Scan(Dictionary<string, Preset[]> library, HashSet<string>? installed, EffectAudit previous, IReadOnlySet<string>? changed = null)
    {
        var next = new EffectAudit { InstalledCount = installed?.Count ?? 0 };
        foreach (var (id, presets) in library)
        {
            var reports = new List<EffectReport>();
            foreach (var preset in presets)
            {
                EffectReport report;
                try
                {
                    var file = new FileInfo(preset.FilePath);
                    if (!previous.cache.TryGetValue(file.FullName, out var saved) || changed?.Contains(file.FullName) == true || saved.Write != file.LastWriteTimeUtc || saved.Size != file.Length)
                        saved = new(file.Length, file.LastWriteTimeUtc, EffectRequirements.Read(file.FullName));
                    next.cache[file.FullName] = saved;
                    var required = saved.Requirements.Files;
                    var missing = installed == null ? [] : Sorted(required.Keys.Where(k => !installed.Contains(k)));
                    report = new(installed != null, Sorted(required.Keys), missing, missing.Select(k => required[k]).ToArray(), saved.Requirements.Unqualified, []);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    report = new(installed != null, [], [], [], [], [preset.RelativePath]);
                }
                next.files[preset.FilePath] = report;
                reports.Add(report);
            }
            next.packs[id] = new(installed != null, Sorted(reports.SelectMany(r => r.Required)), Sorted(reports.SelectMany(r => r.Missing)),
                Sorted(reports.SelectMany(r => r.SetupTechniques)), Sorted(reports.SelectMany(r => r.Unqualified)), Sorted(reports.SelectMany(r => r.Unreadable)));
        }
        return next;
    }

    private static string[] Sorted(IEnumerable<string> names) => names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public static void WriteSetupPreset(string destination, EffectReport report)
    {
        if (report.SetupTechniques.Length == 0) throw new InvalidOperationException("There are no identified missing effects to prepare.");
        var contents = "Techniques=" + string.Join(',', report.SetupTechniques.Select(t => t.Replace(",", ",,"))) + Environment.NewLine;
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, contents); File.Move(temp, destination, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
