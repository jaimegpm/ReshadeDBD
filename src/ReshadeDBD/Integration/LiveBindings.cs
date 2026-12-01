using ReshadeDBD.Library;

namespace ReshadeDBD.Integration;

public sealed record PresetSlot(string Path, int Key);

public sealed class LiveBindings(GameInstallation game, string data)
{
    private readonly string folder = Path.Combine(data, "Live presets");
    private sealed record Binding(string Path, string[] Keys);

    public PresetSlot[] Read()
    {
        var list = ReadBindings();
        var slots = new List<PresetSlot>();
        foreach (var path in Paths())
        {
            var owned = list.FirstOrDefault(b => Owns(b.Path, path));
            if (owned == null || !File.Exists(path) || !int.TryParse(owned.Keys[0], out var key) ||
                key is < 124 or > 135 || owned.Keys.Skip(1).Any(k => k != "0") ||
                list.Any(b => b != owned && b.Keys.SequenceEqual(owned.Keys))) return [];
            slots.Add(new(path, key));
        }
        return slots[0].Key != slots[1].Key ? slots.ToArray() : [];
    }

    // The app's own shortcut keys are reserved so ReShade never claims them.
    public void Connect(Preset seed, params int[] reservedKeys)
    {
        ReShadeInstallation.EnsureGameClosed(game);
        var bindings = ReadBindings();
        var paths = Paths();
        bindings.RemoveAll(b => paths.Any(p => Owns(b.Path, p)));
        var blocked = bindings.Select(b => b.Keys[0]).Concat(IniSettings.Section(game.Config, "INPUT")
            .Where(s => s.Key.StartsWith("Key", StringComparison.OrdinalIgnoreCase)).Select(s => s.Value.Split(',')[0]))
            .Select(s => int.TryParse(s, out var key) ? key : 0).Concat(reservedKeys).ToHashSet();
        var available = Enumerable.Range(124, 12).Reverse().Where(k => !blocked.Contains(k)).Take(2).ToArray();
        if (available.Length != 2) throw new InvalidOperationException("ReShade needs two unused function keys between F13 and F24.");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < paths.Length; i++)
        {
            if (!File.Exists(paths[i])) Stage(seed, paths[i]);
            bindings.Add(new(paths[i], [available[i].ToString(), "0", "0", "0"]));
        }
        Write(bindings);
    }

    public void Disconnect()
    {
        ReShadeInstallation.EnsureGameClosed(game);
        var bindings = ReadBindings();
        if (bindings.RemoveAll(b => Paths().Any(p => Owns(b.Path, p))) > 0) Write(bindings);
    }

    public static void Stage(Preset preset, string path)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(preset.FilePath, temp);
            File.SetAttributes(temp, FileAttributes.Normal);
            File.SetLastWriteTimeUtc(temp, DateTime.UtcNow);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private string[] Paths() => [Path.Combine(folder, "A.ini"), Path.Combine(folder, "B.ini")];

    private bool Owns(string path, string expected) =>
        string.Equals(Path.GetFullPath(path, game.BaseFolder), expected, StringComparison.OrdinalIgnoreCase);

    private List<Binding> ReadBindings()
    {
        var general = IniSettings.Section(game.Config, "GENERAL");
        var paths = IniSettings.Values(general.GetValueOrDefault("PresetShortcutPaths", ""));
        var keys = general.GetValueOrDefault("PresetShortcutKeys", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (keys.Length != paths.Length * 4 || keys.Any(k => !byte.TryParse(k, out _)))
            throw new InvalidDataException("ReShade's existing preset shortcuts are incomplete. Review them in its overlay before connecting.");
        return paths.Select((p, i) => new Binding(p, keys[(4*i)..(4*i+4)])).ToList();
    }

    private void Write(List<Binding> bindings)
    {
        IniSettings.WriteGeneral(game.Config, new()
        {
            ["PresetShortcutKeys"] = string.Join(',', bindings.SelectMany(b => b.Keys)),
            ["PresetShortcutPaths"] = string.Join(',', bindings.Select(b => b.Path.Replace(",", ",,")))
        }, data);
    }
}
