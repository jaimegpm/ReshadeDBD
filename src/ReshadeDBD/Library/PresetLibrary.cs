using ReshadeDBD.Storage;

namespace ReshadeDBD.Library;

public sealed record Preset(string RelativePath, string FilePath, Realm? Map)
{
    public string Name => Path.GetFileNameWithoutExtension(FilePath);
    private readonly string[] searchNames = [MapCatalog.Normalize(Path.GetFileNameWithoutExtension(FilePath)), .. Map?.SearchNames ?? []];

    public int MatchScore(string query)
    {
        var score = 0;
        foreach (var name in searchNames)
        {
            if (name == query) return 3;
            if (name.StartsWith(query, StringComparison.Ordinal)) score = 2;
            else if (score == 0 && name.Contains(query, StringComparison.Ordinal)) score = 1;
        }
        return score;
    }

    public override string ToString() => Name;
}

public sealed class PresetLibrary(SettingsStore settings, string assets)
{
    public Realm[] Maps { get; } = MapCatalog.Open(assets);
    private readonly Dictionary<string, Preset[]> cache = new(StringComparer.Ordinal);
    public Pack Active => settings.Current.Packs.First(p => p.Id == settings.Current.ActivePack);
    public IReadOnlyList<Pack> Packs => settings.Current.Packs;
    public string Folder(Pack pack) => Path.Combine(pack.Bundled ? assets : settings.Root, "Packs", pack.Id);

    public Preset[] Presets(Pack pack)
    {
        if (cache.TryGetValue(pack.Id, out var presets))
            return presets;
        var root = Folder(pack);
        if (!Directory.Exists(root))
            return [];
        return cache[pack.Id] = Enumerate(root).Order(StringComparer.OrdinalIgnoreCase)
            .Select(f => new Preset(Path.GetRelativePath(root, f), f, MapCatalog.Match(Path.GetFileNameWithoutExtension(f), Maps))).ToArray();
    }

    public void Activate(string id) => settings.Change(s => s with { ActivePack = s.Packs.Single(p => p.Id == id).Id });
    public void Select(Preset preset)
    {
        if (Active.Selection != preset.RelativePath)
            Update(Active with
            {
                Selection = preset.RelativePath
            });
    }

    public void SetFallback(string path)
    {
        if (!Presets(Active).Any(p => p.RelativePath == path)) throw new InvalidDataException("Choose a preset from this pack.");
        Update(Active with { DefaultPreset = path });
    }

    public void AddMap(string name)
    {
        name = name.Trim();
        if (MapCatalog.Normalize(name).Length == 0 || name.Length > 100)
            throw new InvalidDataException("Enter a map name with at least one letter or number and up to 100 characters.");
        var pack = Active;
        if (!pack.CustomMaps.Contains(name, StringComparer.OrdinalIgnoreCase))
            Update(pack with { CustomMaps = [.. pack.CustomMaps, name] });
    }

    public void Assign(string map, string? path)
    {
        var pack = Active;
        if (!string.IsNullOrEmpty(path) && !Presets(pack).Any(p => p.RelativePath == path))
            throw new InvalidDataException("Choose a preset from this pack.");
        var edits = new Dictionary<string, string>(pack.MapAssignments, StringComparer.OrdinalIgnoreCase);
        if (path == null) edits.Remove(map);
        else edits[map] = path;
        Update(pack with { MapAssignments = edits });
    }

    public string? MapPhoto(Pack pack, string map)
    {
        if (!pack.MapPhotos.TryGetValue(map, out var id) || !Guid.TryParseExact(id, "N", out _)) return null;
        var file = Path.Combine(settings.Root, "Thumbnails", id + ".jpg");
        return File.Exists(file) ? file : null;
    }

    public void SetPhoto(string map, string? file)
    {
        var pack = Active;
        var photos = new Dictionary<string, string>(pack.MapPhotos, StringComparer.OrdinalIgnoreCase);
        var previous = MapPhoto(pack, map);
        if (file == null) photos.Remove(map);
        else photos[map] = MapThumbnail.Import(file, Path.Combine(settings.Root, "Thumbnails"));
        Update(pack with { MapPhotos = photos });
        if (previous != null) File.Delete(previous);
    }

    public void Rename(string id, string name)
    {
        var pack = Packs.Single(p => p.Id == id);
        Update(pack with
        {
            Name = ValidateName(name, id)
        });
    }

    public async Task<Pack> ImportAsync(string folder)
    {
        var name = new DirectoryInfo(folder).Name;
        var candidate = name;
        for (var n = 2; Packs.Any(p => p.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = $"{name} ({n})";
        var pack = new Pack(Guid.NewGuid().ToString("N"), ValidateName(candidate, null), false);
        var target = Folder(pack);
        var staging = target + ".partial";
        try
        {
            await Task.Run(() =>
            {
                var files = Enumerate(folder).Where(IsPreset).ToArray();
                if (files.Length == 0)
                    throw new InvalidDataException("This folder contains no ReShade preset files.");
                foreach (var file in files)
                {
                    var copy = Path.Combine(staging, Path.GetRelativePath(folder, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(file, copy);
                }
                Directory.Move(staging, target);
            });
            settings.Change(s => s with { Packs = [.. s.Packs, pack], ActivePack = pack.Id });
            return pack;
        }
        catch
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            if (Directory.Exists(target))
                Directory.Delete(target, true);
            throw;
        }
    }

    public static IEnumerable<Preset> Search(IEnumerable<Preset> presets, string query)
    {
        var key = MapCatalog.Normalize(query);
        if (key.Length == 0)
            return presets;
        return presets.Select(p => (Preset: p, Score: p.MatchScore(key)))
            .Where(p => p.Score > 0).OrderByDescending(p => p.Score).ThenBy(p => p.Preset.Name, StringComparer.OrdinalIgnoreCase).Select(p => p.Preset);
    }

    public static IEnumerable<string> Enumerate(string folder) => Directory.EnumerateFiles(folder, "*.ini",
        new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });

    private static bool IsPreset(string path)
    {
        var root = Integration.IniSettings.Section(path, "");
        return root.ContainsKey("Techniques") || root.ContainsKey("TechniqueSorting");
    }
    private string ValidateName(string name, string? id)
    {
        name = name.Trim();
        if (name.Length is 0 or > 100)
            throw new InvalidDataException("Enter a pack name between 1 and 100 characters.");
        if (Packs.Any(p => p.Id != id && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("A pack already uses that name.");
        return name;
    }
    private void Update(Pack pack) => settings.Change(s => s with { Packs = s.Packs.Select(p => p.Id == pack.Id ? pack : p).ToArray() });
}
