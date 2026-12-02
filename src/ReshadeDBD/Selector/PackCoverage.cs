using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Selector;

// What a pack covers: the maps left on its default and the presets that no map uses.
public sealed class PackCoverage
{
    private const int ShortestGuess = 4;
    private readonly ILookup<Preset, SearchMap> users;
    public SelectorIndex Index { get; }
    // Realms and custom maps, because the locations inside a realm follow its preset.
    public SearchMap[] Maps { get; }
    // Maps on the pack default that the user has not accepted yet.
    public SearchMap[] Uncovered { get; }
    // Presets that no map uses and whose name matches no map.
    public Preset[] Unlinked { get; }
    public int Own { get; }
    public int Attention => Uncovered.Length + Unlinked.Length;
    public string Summary => string.Join("  ·  ", new[]
    {
        Uncovered.Length == 0 ? null : Uncovered.Length == 1 ? "1 map without a preset" : $"{Uncovered.Length} maps without a preset",
        Unlinked.Length == 0 ? null : Unlinked.Length == 1 ? "1 preset without a map" : $"{Unlinked.Length} presets without a map"
    }.Where(part => part != null));

    public PackCoverage(PresetLibrary library, Pack pack) : this(new SelectorIndex(library, pack), pack) { }

    public PackCoverage(SelectorIndex index, Pack pack)
    {
        Index = index;
        Maps = index.Maps.Where(m => m.Parent == null).ToArray();
        Own = Maps.Count(m => index.Assignment(m.Name) is { IsFallback: false });
        Uncovered = Maps.Where(m => index.Assignment(m.Name) is { IsFallback: true } &&
            !(pack.MapAssignments.TryGetValue(m.Name, out var saved) && saved.Length == 0)).ToArray();
        users = index.Maps.Select(m => (Map: m, Use: index.Assignment(m.Name))).Where(use => use.Use is { IsFallback: false }).ToLookup(use => use.Use!.Preset, use => use.Map);
        var standalone = pack.StandalonePresets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keys = index.Maps.SelectMany(m => m.Keys).Distinct().ToArray();
        Unlinked = index.Presets.Select(r => r.Preset).Where(p => p != index.Fallback && !users.Contains(p) && !standalone.Contains(p.RelativePath) &&
            !Names(p, keys)).ToArray();
    }

    // Every map and location that uses a preset as its own.
    public IEnumerable<SearchMap> MapsUsing(Preset preset) => users[preset];

    // The same as a person would name them: a location is left out when its realm uses the preset too.
    public SearchMap[] Places(Preset preset) => users[preset].Where(m => m.Parent == null || users[preset].All(realm => realm.Name != m.Parent)).ToArray();

    private static bool Names(Preset preset, string[] keys)
    {
        var name = MapCatalog.Normalize(preset.Name);
        return keys.Any(key => name.Contains(key, StringComparison.Ordinal));
    }

    // The map a preset name most likely means, when a word in it is a near miss or the start of a map name.
    public SearchMap? Suggest(Preset preset)
    {
        var words = preset.Name.Split(' ', '_', '-', '.').Append(preset.Name).Select(MapCatalog.Normalize).Where(w => w.Length >= ShortestGuess).Distinct().ToArray();
        SearchMap? best = null;
        var bestCost = int.MaxValue;
        foreach (var map in Index.Maps)
        {
            foreach (var key in map.Keys.Where(k => k.Length >= ShortestGuess))
            {
                foreach (var word in words)
                {
                    // Longer names tolerate one more wrong letter, and a realm wins a tie with one of its locations.
                    var cost = key.StartsWith(word, StringComparison.Ordinal) ? 0 : Distance(word, key);
                    var better = cost < bestCost || cost == bestCost && map.Parent == null && best?.Parent != null;
                    if (cost > key.Length / (2 * ShortestGuess) + 1 || !better) continue;
                    best = map;
                    bestCost = cost;
                }
            }
        }
        return best;
    }

    // Edit distance between two short names.
    private static int Distance(string left, string right)
    {
        var row = Enumerable.Range(0, right.Length + 1).ToArray();
        for (var i = 1; i <= left.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= right.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, diagonal + (left[i - 1] == right[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[right.Length];
    }
}
