using ReshadeDBD.Library;

namespace ReshadeDBD.Selector;

public sealed record SearchMap(string Name, Realm? Album, string? Parent, string[] Aliases)
{
    public string[] Keys { get; } = Aliases.Prepend(Name).Select(MapCatalog.Normalize).Distinct().ToArray();
    public override string ToString() => Name;
}

public static class MapDirectory
{
    private static readonly Dictionary<string, string[]> Locations = new()
    {
        ["Autohaven Wreckers"] = ["Azarov's Resting Place", "Blood Lodge", "Gas Heaven", "Wreckers' Yard", "Wretched Shop"],
        ["Backwater Swamp"] = ["The Pale Rose", "Grim Pantry"],
        ["Coldwind Farm"] = ["Fractured Cowshed", "Rancid Abattoir", "The Thompson House", "Rotten Fields", "Torment Creek"],
        ["Crotus Prenn Asylum"] = ["Disturbed Ward", "Father Campbell's Chapel"],
        ["Dvarka Deepwood"] = ["Toba Landing"],
        ["Forsaken Boneyard"] = ["Eyrie of Crows"],
        ["Gideon Meat Plant"] = ["The Game"],
        ["Grave of Glenvale"] = ["Dead Dawg Saloon"],
        ["Haddonfield"] = ["Lampkin Lane"],
        ["Hawkins National Laboratory"] = ["The Underground Complex"],
        ["Léry's Memorial Institute"] = ["Treatment Theatre"],
        ["Ormond"] = ["Mount Ormond Resort", "Ormond Lake Mine"],
        ["Raccoon City"] = ["Raccoon City Police Station East Wing", "Raccoon City Police Station West Wing"],
        ["Red Forest"] = ["Mother's Dwelling", "The Temple of Purgation"],
        ["Silent Hill"] = ["Midwich Elementary School"],
        ["Springwood"] = ["Badham Preschool"],
        ["The Decimated Borgo"] = ["The Shattered Square", "Forgotten Ruins"],
        ["The MacMillan Estate"] = ["Coal Tower", "Groaning Storehouse", "Ironworks of Misery", "Shelter Woods", "Suffocation Pit"],
        ["Withered Isle"] = ["Greenville Square"],
        ["Yamaoka Estate"] = ["Family Residence", "Sanctum of Wrath"]
    };

    private static readonly string[] AdditionalMaps = ["Trickster's Delusion", "Freddy Fazbear's Pizza", "Fallen Refuge", "Dead Sands", "Hartshorne Mall"];

    public static SearchMap[] Open(Realm[] albums, IEnumerable<string> customNames)
    {
        var maps = new Dictionary<string, SearchMap>(StringComparer.OrdinalIgnoreCase);
        foreach (var album in albums)
        {
            maps[album.Name] = new(album.Name, album, null, album.Aliases);
            foreach (var name in Locations.GetValueOrDefault(album.Name) ?? [])
                maps[name] = new(name, album, album.Name, []);
        }
        foreach (var name in AdditionalMaps.Concat(customNames))
            maps.TryAdd(name, new(name, null, null, []));
        return maps.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
