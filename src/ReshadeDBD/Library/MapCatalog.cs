using System.Text;

namespace ReshadeDBD.Library;

public sealed record Realm(string Name, string[] Aliases, string[] Images)
{
    public string[] SearchNames { get; } = Aliases.Append(Name).Select(MapCatalog.Normalize).Distinct().ToArray();
    public override string ToString() => Name;
}

public static class MapCatalog
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["Autohaven Wreckers"] = "Autohaven|AutoHeaven|Gas Heaven",
        ["Backwater Swamp"] = "Swamp|Pale Rose|Grim Pantry",
        ["Coldwind Farm"] = "Coldwind|Fractured Cowshed",
        ["Crotus Prenn Asylum"] = "Asylum|Chapel|Disturbed Ward",
        ["Dead Sands"] = "DeadSands",
        ["Dvarka Deepwood"] = "Dvarka|Toba",
        ["Fallen Refuge"] = "Refuge",
        ["Forsaken Boneyard"] = "Eyrie|Boneyard",
        ["Freddy Fazbear's Pizza"] = "Freddy|Fazbear|FNAF|Pizzeria",
        ["Garden of Joy"] = "Garden",
        ["Gideon Meat Plant"] = "TheGame|Gideon",
        ["Grave of Glenvale"] = "Saloon|Dead Dawg|Oeste",
        ["Haddonfield"] = "Lampkin",
        ["Hartshorne Mall"] = "Hartshorne|Mall|Subdivisions",
        ["Hawkins National Laboratory"] = "Hawkins",
        ["Léry's Memorial Institute"] = "Lerys|Lery|Treatment Theatre",
        ["Nostromo Wreckage"] = "Nostromo",
        ["Ormond"] = "Ormond|OrmondMine",
        ["Raccoon City"] = "RPD|Raccoon",
        ["Red Forest"] = "Redforest|Red Forest",
        ["Silent Hill"] = "Midwich",
        ["Springwood"] = "Badham|Springwood",
        ["The Decimated Borgo"] = "Borgo|Shattered Square",
        ["The MacMillan Estate"] = "Macmillan",
        ["Trickster's Delusion"] = "Trickster|Delusion|Sleepless",
        ["Withered Isle"] = "Greenville|Withered",
        ["Yamaoka Estate"] = "Yamaoka|Sanctum"
    };

    public static Realm[] Open(string assets)
    {
        return Directory.GetDirectories(Path.Combine(assets, "Maps")).Order(StringComparer.OrdinalIgnoreCase)
            .Select(dir => new Realm(Path.GetFileName(dir), Aliases.GetValueOrDefault(Path.GetFileName(dir), "").Split('|', StringSplitOptions.RemoveEmptyEntries),
                Directory.GetFiles(dir, "*.jpg").Order(StringComparer.OrdinalIgnoreCase).ToArray()))
            .Where(map => map.Images.Length > 0).ToArray();
    }

    public static string Normalize(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit)).ToLowerInvariant();

    public static Realm? Match(string name, IEnumerable<Realm> realms)
    {
        var key = Normalize(name);
        return realms.SelectMany(r => r.SearchNames.Select(alias => (Realm: r, Alias: alias)))
            .Where(pair => key.Contains(pair.Alias, StringComparison.Ordinal)).OrderByDescending(pair => pair.Alias.Length)
            .Select(pair => pair.Realm).FirstOrDefault();
    }
}
