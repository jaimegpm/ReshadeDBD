using ReshadeDBD.Library;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Market;

internal sealed record MarketResult(CatalogPack Pack, CatalogFile File, PreviewPair Preview, SearchMap? Map = null, string? Inherited = null)
{
    public bool PreviouslyDownloaded { get; init; }
    public string Title => Map == null ? Pack.Title : Path.GetFileNameWithoutExtension(File.RelativePath);
    public string Caption => Map == null ? Pack.CreatorName : Pack.CreatorName + "  /  " + Pack.Title;
    public string Detail => Map == null ? $"{Pack.Files.Length} presets" : Inherited == null ? Map.Name : $"{Map.Name} (from {Inherited})";
}

internal sealed class MarketSearch(SearchMap[] maps)
{
    public IReadOnlyDictionary<string, SearchMap> ById { get; } = maps.ToDictionary(m => MapCatalog.Normalize(m.Name));
    internal SearchMap[] Maps => maps;

    public MarketResult[] Packs(MarketCatalog catalog, string query)
    {
        var key = MapCatalog.Normalize(query);
        return catalog.Packs.Select(pack => (pack, score: Math.Max(Score(key, MapCatalog.Normalize(pack.Title)), Score(key, MapCatalog.Normalize(pack.CreatorName)))))
            .Where(item => item.score > 0).OrderByDescending(item => item.score).ThenBy(item => item.pack.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.pack.CreatorName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.pack.Id, StringComparer.Ordinal)
            .Select(item =>
            {
                var file = item.pack.Files.FirstOrDefault(f => f.Id == item.pack.DefaultFileId) ?? item.pack.Files[0];
                return new MarketResult(item.pack, file, file.Preview);
            }).ToArray();
    }

    public SearchMap[] FindMaps(string query)
    {
        var key = MapCatalog.Normalize(query);
        return maps.Select(map => (map, score: map.Keys.Max(name => Score(key, name))))
            .Where(item => item.score > 0).OrderByDescending(item => item.score).ThenBy(item => item.map.Parent != null)
            .ThenBy(item => item.map.Name, StringComparer.OrdinalIgnoreCase).Select(item => item.map).ToArray();
    }

    public MarketResult[] Matches(MarketCatalog catalog, SearchMap map)
    {
        var id = MapCatalog.Normalize(map.Name);
        var parent = map.Parent == null ? null : MapCatalog.Normalize(map.Parent);
        var results = new List<MarketResult>();
        foreach (var pack in catalog.Packs)
        {
            var assignment = pack.Assignments.FirstOrDefault(a => a.MapId == id) ?? pack.Assignments.FirstOrDefault(a => a.MapId == parent);
            if (assignment == null) continue;
            var file = pack.Files.Single(f => f.Id == assignment.FileId);
            results.Add(new(pack, file, assignment.Preview, map, assignment.MapId == id ? null : map.Parent));
        }
        return results.OrderBy(r => r.Pack.CreatorName, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Pack.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.File.RelativePath, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Pack.Id, StringComparer.Ordinal).ToArray();
    }

    private static int Score(string query, string value) =>
        query.Length == 0 ? 1 : value == query ? 4 : value.StartsWith(query, StringComparison.Ordinal) ? 3 : value.Contains(query, StringComparison.Ordinal) ? 2 : 0;
}
