using System.Text.Json;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Storage;

public sealed record Pack(string Id, string Name, bool Bundled, string? Selection = null)
{
    public string? DefaultPreset { get; init; }
    public string[] CustomMaps { get; init; } = [];
    public Dictionary<string, string> MapAssignments { get; init; } = [];
    public Dictionary<string, string> MapPhotos { get; init; } = [];
    public override string ToString() => Name;
}
public sealed record Placement(string Monitor, double X, double Y, double Width, double Height, bool Maximized);
public sealed record Preferences
{
    public Pack[] Packs { get; init; } = [new("NL", "NL", true), new("compFilters", "Comp Filters", true)];
    public string ActivePack { get; init; } = "NL";
    public string? GameFolder { get; init; }
    public string? UpdateSource { get; init; }
    public string? Realm { get; init; }
    public int Zoom { get; init; } = 100;
    public SelectorOptions Selector { get; init; } = new();
    public bool GuideSeen { get; init; }
    public Placement? Window { get; init; }
    public Placement? PreviewWindow { get; init; }
}

public sealed class SettingsStore
{
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReshadeDBD", "Data");
    public string Root { get; }
    public Preferences Current { get; private set; }
    private readonly string file;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public SettingsStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        file = Path.Combine(root, "settings.json");
        Current = Load(file) ?? Load(file + ".bak") ?? new();
    }

    public void Reload() => Current = Load(file) ?? Load(file + ".bak") ?? Current;

    public void Change(Func<Preferences, Preferences> update)
    {
        using var mutex = new Mutex(false, @"Local\ReshadeDBD.Settings");
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException) { }
        try
        {
            Reload();
            Save(update(Current));
        }
        finally { mutex.ReleaseMutex(); }
    }

    private void Save(Preferences next)
    {
        if (next == Current)
            return;
        var temporary = file + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, next, Json);
            stream.Flush(true);
        }
        if (File.Exists(file))
            File.Replace(temporary, file, file + ".bak");
        else
            File.Move(temporary, file);
        Current = next;
    }

    private static Preferences? Load(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if (value is null || value.Packs is not { Length: > 0 } packs || packs.Any(p => p is null ||
                string.IsNullOrWhiteSpace(p.Name) || (p.Bundled ? p.Id is not ("NL" or "compFilters") : !Guid.TryParseExact(p.Id, "N", out _))))
                return null;
            return value with
            {
                Zoom = Math.Clamp(value.Zoom, 75, 175),
                ActivePack = packs.Any(p => p.Id == value.ActivePack) ? value.ActivePack : packs[0].Id
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
}
