using ReshadeDBD.Integration;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Detection;

public sealed record DetectionOptions
{
    public bool Enabled { get; init; }
    public bool HoldOnly { get; init; }
    public SelectorShortcut Shortcut { get; init; } = new(0);

    internal bool ShouldRead(bool focused, bool connected, bool held, bool test) => Enabled && focused &&
        (test || connected && (!HoldOnly || Shortcut.VirtualKey != 0 && held));
}

internal sealed record GameText(string Language, string? Model, bool ConstrainedHud)
{
    internal static GameText Read(GameInstallation? game, string? configRoot = null)
    {
        configRoot ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeadByDaylight", "Saved", "Config");
        var folders = game?.Store == "Epic Games"
            ? new[] { "EGS", "EGSClient", "WindowsClient", "WindowsNoEditor" }
            : new[] { "WindowsClient", "WindowsNoEditor", "Windows" };
        foreach (var folder in folders)
        {
            var file = Path.Combine(configRoot, folder, "GameUserSettings.ini");
            try
            {
                if (!File.Exists(file)) continue;
                string language = "";
                bool constrained = false;
                foreach (var (_, key, value) in IniSettings.Entries(File.ReadLines(file)))
                {
                    if (key.Equals("Language", StringComparison.OrdinalIgnoreCase)) language = value.Trim('"');
                    if (key.Equals("HUDConstrainedAspectRatio", StringComparison.OrdinalIgnoreCase))
                        bool.TryParse(value, out constrained);
                }
                if (language.Length > 0) return FromTag(language, constrained);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return FromTag("", false);
    }

    internal static GameText FromTag(string tag, bool constrained)
    {
        var prefix = tag.Replace('_', '-').Split('-')[0].ToLowerInvariant();
        return new(tag, prefix switch { "en" or "english" => "eng", "es" or "spanish" or "latam" => "spa", _ => null }, constrained);
    }

    public string Description => Model switch
    {
        "eng" => "Game language: English",
        "spa" => "Game language: Spanish",
        _ when Language.Length == 0 => "Open the game once to detect its language.",
        _ => $"Game language: {Language}. Choose English or Spanish in Dead by Daylight to enable detection."
    };
}
