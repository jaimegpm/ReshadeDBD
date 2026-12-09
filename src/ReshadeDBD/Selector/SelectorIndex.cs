using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Selector;

public sealed record SelectorResult(string Title, string Detail, Preset Preset, string? Photo, string[] SearchKeys, bool IsFallback = false, bool IsDefault = false)
{
    public string Initial => char.ToUpperInvariant(Title.FirstOrDefault(char.IsLetter, Title[0])).ToString();
    internal PresetSelection Selection(SearchMode mode) =>
        new(Preset, mode == SearchMode.Map && !IsDefault ? Title : null, IsFallback || IsDefault);
}

public sealed class SelectorIndex
{
    // Words that always find the pack default, so returning to it never depends on map names.
    private static readonly string[] DefaultWords = ["default", "normal", "base", "menu", "lobby"];
    private readonly SelectorResult[] maps;
    private readonly SelectorResult[] files;
    private readonly Dictionary<string, SelectorResult> assignments = new(StringComparer.OrdinalIgnoreCase);
    public SearchMap[] Maps { get; }
    // Every preset of the pack with the map and photo it is known by, in file order.
    public IReadOnlyList<SelectorResult> Presets => files;
    public Preset? Fallback { get; }

    public SelectorIndex(PresetLibrary library, Pack pack)
    {
        var presets = library.Presets(pack);
        var byPath = presets.ToDictionary(p => p.RelativePath, StringComparer.OrdinalIgnoreCase);
        var names = presets.Select(p => (Preset: p, Name: MapCatalog.Normalize(p.Name))).ToArray();
        Maps = MapDirectory.Open(library.Maps, pack.CustomMaps);
        Fallback = byPath.GetValueOrDefault(pack.DefaultPreset ?? "") ??
            names.FirstOrDefault(p => p.Name is "00normal" or "normal" or "default").Preset ?? presets.FirstOrDefault();
        foreach (var map in Maps.OrderBy(m => m.Parent != null))
        {
            if (Fallback == null) break;
            var fallback = false;
            Preset? chosen;
            // A saved choice for a preset that is no longer in the pack counts as no choice.
            if (pack.MapAssignments.TryGetValue(map.Name, out var saved) && (saved.Length == 0 || byPath.ContainsKey(saved)))
                chosen = byPath.GetValueOrDefault(saved);
            else
            {
                chosen = FindNamedPreset(map, names);
                if (chosen == null && map.Parent != null && assignments.TryGetValue(map.Parent, out var parent))
                {
                    chosen = parent.Preset;
                    fallback = parent.IsFallback;
                }
            }
            if (chosen == null) { chosen = Fallback; fallback = true; }
            var photo = library.MapPhoto(pack, map.Name) ?? map.Album?.Images.FirstOrDefault();
            assignments[map.Name] = new(map.Name, fallback ? "Pack default  ·  " + chosen.Name : chosen.Name, chosen, photo, map.Keys, fallback);
        }
        string[]? defaultKeys = Fallback == null ? null : [.. DefaultWords, MapCatalog.Normalize(Fallback.Name)];
        maps = Fallback == null ? assignments.Values.ToArray() :
            [.. assignments.Values, new SelectorResult("Default", Fallback.Name, Fallback, null, defaultKeys!, true, true)];
        var duplicateNames = presets.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        files = presets.Select(p =>
        {
            var assigned = Maps.FirstOrDefault(m => pack.MapAssignments.TryGetValue(m.Name, out var file) && file == p.RelativePath);
            var photo = assigned != null ? assignments[assigned.Name].Photo : p.Map?.Images.FirstOrDefault();
            if (p == Fallback) return new SelectorResult(p.Name, "Pack default", p, photo, defaultKeys!, true, true);
            var detail = duplicateNames.Contains(p.Name) ? p.RelativePath : assigned?.Name ?? p.Map?.Name ?? p.RelativePath;
            return new SelectorResult(p.Name, detail, p, photo, [MapCatalog.Normalize(p.Name)]);
        }).ToArray();
    }

    private static Preset? FindNamedPreset(SearchMap map, (Preset Preset, string Name)[] names)
    {
        Preset? best = null;
        var bestScore = 0;
        var shortest = int.MaxValue;
        foreach (var (preset, name) in names)
        {
            foreach (var key in map.Keys)
            {
                if (!name.Contains(key, StringComparison.Ordinal)) continue;
                var score = name == key ? int.MaxValue : key.Length;
                if (score < bestScore || score == bestScore && name.Length >= shortest) continue;
                best = preset;
                bestScore = score;
                shortest = name.Length;
            }
        }
        return best ?? (map.Parent == null && map.Album != null ? names.FirstOrDefault(p => p.Preset.Map == map.Album).Preset : null);
    }

    public SelectorResult? Assignment(string name) => assignments.GetValueOrDefault(name);

    public SelectorResult[] Search(SearchMode mode, string text)
    {
        var query = MapCatalog.Normalize(text.Trim());
        if (query.Length == 0) return [];
        return (mode == SearchMode.Map ? maps : files)
            .Select(r => (Result: r, Score: BestScore(r.SearchKeys, query)))
            .Where(r => r.Score > 0).OrderByDescending(r => r.Score)
            .ThenBy(r => r.Result.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Result.Preset.RelativePath, StringComparer.OrdinalIgnoreCase).Select(r => r.Result).ToArray();
    }

    private static int BestScore(string[] keys, string query)
    {
        var best = 0;
        for (var i = 0; i < keys.Length; i++)
        {
            var score = Score(keys[i], query);
            if (score > 0) best = Math.Max(best, score * 2 + (i == 0 ? 1 : 0));
        }
        return best;
    }

    private static int Score(string name, string query)
    {
        if (name == query) return 3000;
        var index = name.IndexOf(query, StringComparison.Ordinal);
        if (index >= 0) return (index == 0 ? 2000 : 1200 - Math.Min(index, 300)) - Math.Min(name.Length - query.Length, 300);
        if (query.Length < 4) return 0;
        for (var length = Math.Max(1, query.Length - 1); length <= Math.Min(name.Length, query.Length + 1); length++)
            if (OneEditAway(query, name.AsSpan(0, length))) return 400 - Math.Min(300, Math.Abs(name.Length - query.Length));
        return 0;
    }

    private static bool OneEditAway(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        var i = 0;
        while (i < Math.Min(left.Length, right.Length) && left[i] == right[i]) i++;
        if (left.Length != right.Length)
            return left.Length > right.Length ? left[(i + 1)..].SequenceEqual(right[i..]) : left[i..].SequenceEqual(right[(i + 1)..]);
        if (i == left.Length || left[(i + 1)..].SequenceEqual(right[(i + 1)..])) return true;
        return i + 1 < left.Length && left[i] == right[i + 1] && left[i + 1] == right[i] && left[(i + 2)..].SequenceEqual(right[(i + 2)..]);
    }
}
