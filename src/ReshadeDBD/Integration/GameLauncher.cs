using System.Diagnostics;
using System.Text.Json;

namespace ReshadeDBD.Integration;

public static class GameLauncher
{
    public static string Address(GameInstallation game, string manifests)
    {
        if (game.Store == "Steam") return "steam://rungameid/381210";
        if (Directory.Exists(manifests))
        {
            foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
            {
                try
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(file));
                    var root = document.RootElement;
                    if (!root.TryGetProperty("InstallLocation", out var location) || location.ValueKind != JsonValueKind.String ||
                        !Path.TrimEndingDirectorySeparator(Path.GetFullPath(location.GetString()!)).Equals(game.Root, StringComparison.OrdinalIgnoreCase)) continue;
                    var ids = new[] { "CatalogNamespace", "CatalogItemId", "AppName" }
                        .Select(k => root.TryGetProperty(k, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null).ToArray();
                    if (ids.Any(string.IsNullOrWhiteSpace)) continue;
                    return "com.epicgames.launcher://apps/" + string.Join("%3A", ids.Select(id => Uri.EscapeDataString(id!))) + "?action=launch&silent=true";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
            }
        }
        throw new InvalidOperationException("Open Dead by Daylight from your Epic Games library. The launch record for this installation is unavailable.");
    }

    public static void Launch(GameInstallation game)
    {
        var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        Process.Start(new ProcessStartInfo(Address(game, manifests)) { UseShellExecute = true });
    }
}
