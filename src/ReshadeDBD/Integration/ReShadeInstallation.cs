using System.Diagnostics;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Integration;

public sealed class ReShadeInstallation(GameInstallation game)
{
    private readonly Dictionary<string, string> general = IniSettings.Section(game.Config, "GENERAL");
    public string? ActivePath => ResolvePreset(general.GetValueOrDefault("PresetPath"));
    public string? StartupPath => ResolvePreset(general.GetValueOrDefault("StartupPresetPath"));
    public string? ReadActivePath() => ResolvePreset(IniSettings.Section(game.Config, "GENERAL").GetValueOrDefault("PresetPath"));
    private string? ResolvePreset(string? path) => string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path.Replace(",,", ","), game.BaseFolder);
    public bool PerformanceMode => general.GetValueOrDefault("PerformanceMode") == "1";

    public string[] SearchPaths(bool shaders)
    {
        var key = shaders ? "EffectSearchPaths" : "TextureSearchPaths";
        return IniSettings.Values(general.GetValueOrDefault(key, ".")).Where(s => s.Length > 0).Select(s =>
            {
                var recursive = Path.GetFileName(s) == "**";
                var dir = recursive ? Path.GetDirectoryName(s) : s;
                var full = Path.GetFullPath(string.IsNullOrEmpty(dir) ? "." : dir, game.BaseFolder);
                return recursive ? Path.Combine(full, "**") : full;
            }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public HashSet<string> InstalledEffects()
    {
        var effects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in SearchPaths(true))
        {
            var recursive = Path.GetFileName(path) == "**";
            var dir = recursive ? Path.GetDirectoryName(path)! : path;
            if (!Directory.Exists(dir))
                continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (Path.GetExtension(file).Equals(".fx", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".addonfx", StringComparison.OrdinalIgnoreCase))
                    effects.Add(Path.GetFileName(file));
        }
        return effects;
    }

    internal Dictionary<string, string> EffectFolderChanges(string shaders, string textures)
    {
        var changes = new Dictionary<string, string>();
        Add(true, shaders);
        Add(false, textures);
        return changes;

        void Add(bool effects, string folder)
        {
            foreach (var search in SearchPaths(effects))
            {
                if (Path.GetFileName(search) != "**") continue;
                var relative = Path.GetRelativePath(Path.GetDirectoryName(search)!, folder);
                if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(@"..\")) return;
            }
            var key = effects ? "EffectSearchPaths" : "TextureSearchPaths";
            var paths = IniSettings.Values(general.GetValueOrDefault(key, ".")).Where(path => path.Length > 0).Append(Path.Combine(folder, "**"));
            changes[key] = string.Join(',', paths.Select(path => path.Replace(",", ",,")));
        }
    }

    // The copy of a preset that the game starts with, kept outside the pack so the game never locks a pack file.
    private static string StartupCopy(Preset preset, Pack pack, string data) => Path.Combine(data, "Game presets", pack.Id, preset.RelativePath);

    public bool IsStartupDefault(Preset preset, Pack pack, string data) =>
        string.Equals(StartupPath, StartupCopy(preset, pack, data), StringComparison.OrdinalIgnoreCase);

    public void SetStartupDefault(Preset preset, Pack pack, string data)
    {
        EnsureGameClosed(game);
        var target = StartupCopy(preset, pack, data);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        LiveBindings.Stage(preset, target);
        IniSettings.WriteGeneral(game.Config, new() { ["StartupPresetPath"] = target.Replace(",", ",,") }, data);
    }

    public void ClearStartupDefault(string data)
    {
        EnsureGameClosed(game);
        IniSettings.WriteGeneral(game.Config, new() { ["StartupPresetPath"] = "" }, data);
    }

    internal static void EnsureGameClosed(GameInstallation game, string message = "Close Dead by Daylight before changing its ReShade settings.")
    {
        if (!game.Configured) throw new InvalidOperationException(ReShadeCompatibility.Describe(game.State));
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(game.Binary));
        try
        {
            if (processes.Length > 0) throw new InvalidOperationException(message);
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }
}
