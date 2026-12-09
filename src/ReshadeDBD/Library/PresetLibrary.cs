using ReshadeDBD.Storage;
using ReshadeDBD.Integration;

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
    private Dictionary<string, Preset[]> cache = new(StringComparer.Ordinal);
    private readonly object catalogLock = new();
    private volatile HashSet<string> pendingFiles = new(StringComparer.OrdinalIgnoreCase);
    public string ManagedRoot { get; } = Path.Combine(settings.Root, "Packs");
    public int Revision { get; private set; }
    public Pack Active => settings.Current.Packs.First(p => p.Id == settings.Current.ActivePack);
    public IReadOnlyList<Pack> Packs => settings.Current.Packs;
    public string Folder(Pack pack) => Path.Combine(pack.Bundled ? assets : settings.Root, "Packs", pack.FolderName);

    public Preset[] Presets(Pack pack)
    {
        lock (catalogLock)
        {
            if (cache.TryGetValue(pack.Id, out var presets)) return presets;
            return cache[pack.Id] = ReadPack(pack);
        }
    }

    private Preset[] ReadPack(Pack pack)
    {
        var roots = pack.Bundled ? new[] { Folder(pack), Path.Combine(ManagedRoot, pack.Id) } : [Folder(pack)];
        var entries = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase);
        var pending = pendingFiles;
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var file in Enumerate(root, true))
            {
                if (pending.Contains(file)) continue;
                try
                {
                    if ((!pack.Bundled || root != roots[0]) && !EffectRequirements.IsPreset(file)) continue;
                }
                catch (FileNotFoundException) { continue; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

                var relative = Path.GetRelativePath(root, file);
                if (!entries.ContainsKey(relative))
                    entries.Add(relative, new(relative, file, MapCatalog.Match(Path.GetFileNameWithoutExtension(file), Maps)));
            }
        }
        return entries.Values.OrderBy(p => p.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Dictionary<string, Preset[]> ReadCatalog(IEnumerable<Pack> packs) => packs.ToDictionary(p => p.Id, ReadPack, StringComparer.Ordinal);

    public void UseCatalog(Dictionary<string, Preset[]> catalog)
    {
        lock (catalogLock)
        {
            cache = pendingFiles.Count == 0 ? catalog : catalog.ToDictionary(p => p.Key,
                p => p.Value.Where(file => !pendingFiles.Contains(file.FilePath)).ToArray(), StringComparer.Ordinal);
            Revision++;
        }
    }

    internal void ExcludePendingFiles(HashSet<string> paths)
    {
        lock (catalogLock)
        {
            if (pendingFiles.SetEquals(paths)) return;
            pendingFiles = paths;
            cache.Clear();
            Revision++;
        }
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
        Update(pack with { MapAssignments = edits, StandalonePresets = pack.StandalonePresets.Where(p => !SamePath(p, path)).ToArray() });
    }

    // Accepts the pack default on these maps, so they stop asking for a preset of their own.
    public void KeepDefault(IEnumerable<string> maps)
    {
        var pack = Active;
        var edits = new Dictionary<string, string>(pack.MapAssignments, StringComparer.OrdinalIgnoreCase);
        foreach (var map in maps) edits[map] = "";
        Update(pack with { MapAssignments = edits });
    }

    // Marks a preset that belongs to no map, such as a menu or general look.
    public void SetStandalone(string path)
    {
        var pack = Active;
        if (!Presets(pack).Any(p => p.RelativePath == path)) throw new InvalidDataException("Choose a preset from this pack.");
        if (!pack.StandalonePresets.Any(p => SamePath(p, path)))
            Update(pack with { StandalonePresets = [.. pack.StandalonePresets, path] });
    }

    private static bool SamePath(string left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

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
        var candidate = AvailableName(name, Packs);
        var pack = new Pack(Guid.NewGuid().ToString("N"), ValidateName(candidate, null), false);
        var target = Folder(pack);
        var staging = target + ".partial";
        try
        {
            await Task.Run(() =>
            {
                var files = Enumerate(folder).Where(EffectRequirements.IsPreset).ToArray();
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
            settings.Change(s =>
            {
                pack = pack with { Name = AvailableName(name, s.Packs) };
                return s with { Packs = [.. s.Packs, pack], ActivePack = pack.Id };
            });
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

    public async Task AddFilesAsync(Pack pack, string[] paths)
    {
        if (paths.Length == 0) return;
        var folder = Path.Combine(ManagedRoot, pack.Id);
        await Task.Run(() =>
        {
            var existing = ReadPack(pack).Select(p => p.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var staging = Directory.CreateDirectory(Path.Combine(settings.Root, "import-" + Guid.NewGuid().ToString("N")));
            var added = new List<string>();
            try
            {
                foreach (var path in paths)
                {
                    var name = Path.GetFileName(path);
                    if (!Path.GetExtension(name).Equals(".ini", StringComparison.OrdinalIgnoreCase) || !EffectRequirements.IsPreset(path))
                        throw new InvalidDataException($"{name} is not a ReShade preset.");
                    if (!existing.Add(name)) throw new InvalidDataException($"{name} already exists in this pack.");
                    File.Copy(path, Path.Combine(staging.FullName, name));
                }
                Directory.CreateDirectory(folder);
                foreach (var file in staging.EnumerateFiles())
                {
                    var destination = Path.Combine(folder, file.Name);
                    File.Move(file.FullName, destination);
                    added.Add(destination);
                }
            }
            catch
            {
                foreach (var file in added) File.Delete(file);
                throw;
            }
            finally { staging.Delete(true); }
        });
        Invalidate(pack.Id);
    }

    public static IEnumerable<Preset> Search(IEnumerable<Preset> presets, string query)
    {
        var key = MapCatalog.Normalize(query);
        if (key.Length == 0)
            return presets;
        return presets.Select(p => (Preset: p, Score: p.MatchScore(key)))
            .Where(p => p.Score > 0).OrderByDescending(p => p.Score).ThenBy(p => p.Preset.Name, StringComparer.OrdinalIgnoreCase).Select(p => p.Preset);
    }

    public static IEnumerable<string> Enumerate(string folder, bool ignoreInaccessible = false) => Directory.EnumerateFiles(folder, "*.ini",
        new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = ignoreInaccessible });

    private string ValidateName(string name, string? id)
    {
        name = name.Trim();
        if (name.Length is 0 or > 100)
            throw new InvalidDataException("Enter a pack name between 1 and 100 characters.");
        if (Packs.Any(p => p.Id != id && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("A pack already uses that name.");
        return name;
    }
    internal static string AvailableName(string name, IEnumerable<Pack> packs)
    {
        name = name.Trim();
        if (name.Length is 0 or > 100) throw new InvalidDataException("Enter a pack name between 1 and 100 characters.");
        var used = packs.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = name;
        for (var i = 1; used.Contains(candidate); i++)
        {
            var suffix = $" ({i})";
            candidate = name[..Math.Min(name.Length, 100 - suffix.Length)].TrimEnd() + suffix;
        }
        return candidate;
    }

    internal void Invalidate(string id)
    {
        lock (catalogLock)
        {
            cache.Remove(id);
            Revision++;
        }
    }
    private void Update(Pack pack) => settings.Change(s => s with { Packs = s.Packs.Select(p => p.Id == pack.Id ? pack : p).ToArray() });
}
