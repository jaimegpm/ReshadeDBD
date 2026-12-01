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
    private string? ResolvePreset(string? path) => string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path.Replace(",,", ","), game.Folder);
    public bool PerformanceMode => general.GetValueOrDefault("PerformanceMode") == "1";

    public string[] SearchPaths(bool shaders)
    {
        var key = shaders ? "EffectSearchPaths" : "TextureSearchPaths";
        var standard = Path.Combine("reshade-shaders", shaders ? "Shaders" : "Textures", "**");
        var configured = general.GetValueOrDefault(key);
        return (string.IsNullOrWhiteSpace(configured) ? standard : configured).Replace(",,", "\0").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().Replace('\0', ',')).Select(s =>
            {
                var recursive = s.EndsWith("**", StringComparison.Ordinal);
                var dir = recursive ? s[..^2].TrimEnd('\\', '/') : s;
                var full = Path.GetFullPath(dir.Length == 0 ? "." : dir, game.Folder);
                return recursive ? Path.Combine(full, "**") : full;
            }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public HashSet<string> InstalledEffects()
    {
        var effects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in SearchPaths(true))
        {
            var recursive = path.EndsWith("**", StringComparison.Ordinal);
            var dir = recursive ? Path.GetDirectoryName(path)! : path;
            if (!Directory.Exists(dir))
                continue;
            foreach (var fx in Directory.EnumerateFiles(dir, "*.fx", new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                effects.Add(Path.GetFileName(fx));
        }
        return effects;
    }

    public static string[] RequiredEffects(string preset)
    {
        var techniques = IniSettings.Section(preset, "").GetValueOrDefault("Techniques", "");
        return techniques.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Contains('@')).Select(t => t[(t.IndexOf('@') + 1)..].Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public void SetStartupDefault(Preset preset, Pack pack, string data)
    {
        EnsureGameClosed(game);
        var target = Path.Combine(data, "Game presets", pack.Id, preset.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        LiveBindings.Stage(preset, target);
        IniSettings.WriteGeneral(game.Config, new() { ["StartupPresetPath"] = target.Replace(",", ",,") }, data);
    }

    public void ClearStartupDefault(string data)
    {
        EnsureGameClosed(game);
        IniSettings.WriteGeneral(game.Config, new() { ["StartupPresetPath"] = "" }, data);
    }

    internal static void EnsureGameClosed(GameInstallation game)
    {
        if (!game.Configured) throw new InvalidOperationException("Set up ReShade for this installation first.");
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(game.Binary));
        try
        {
            if (processes.Length > 0) throw new InvalidOperationException("Close Dead by Daylight before changing its ReShade settings.");
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }
}
