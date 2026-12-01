using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security;
using Microsoft.Win32;

namespace ReshadeDBD.Integration;

public sealed record GameInstallation(string Store, string Root, string Binary, string? Runtime, string? Version)
{
    public string Folder => Path.GetDirectoryName(Binary)!;
    public string BaseFolder { get; init; } = Path.GetDirectoryName(Binary)!;
    public string Config => Path.Combine(BaseFolder, "ReShade.ini");
    public ReShadeState State => ReShadeCompatibility.Evaluate(Runtime != null, Version, File.Exists(Config));
    public bool Configured => State == ReShadeState.Ready;

    public static GameInstallation? FromFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return FindBinaries(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or SecurityException) { return null; }
    }

    private static GameInstallation? FindBinaries(string path)
    {
        var directory = new DirectoryInfo(File.Exists(path) ? Path.GetDirectoryName(path)! : path);
        for (var parent = directory; parent != null; parent = parent.Parent)
        {
            foreach (var name in new[] { "Win64", "EGS" })
            {
                var bin = Path.Combine(parent.FullName, "DeadByDaylight", "Binaries", name);
                if (!Directory.Exists(bin))
                    continue;
                var exe = Directory.EnumerateFiles(bin, "DeadByDaylight*-Shipping.exe").FirstOrDefault();
                if (exe == null)
                    continue;
                var dll = new[] { "dxgi.dll", "d3d11.dll", "d3d12.dll" }.Select(n => Path.Combine(bin, n)).FirstOrDefault(p =>
                    File.Exists(p) && FileVersionInfo.GetVersionInfo(p).ProductName?.Contains("ReShade", StringComparison.OrdinalIgnoreCase) == true);
                var version = dll == null ? null : FileVersionInfo.GetVersionInfo(dll);
                return new(name == "EGS" ? "Epic Games" : "Steam", parent.FullName, exe, dll,
                    version is { ProductMajorPart: > 0 } ? $"{version.ProductMajorPart}.{version.ProductMinorPart}.{version.ProductBuildPart}" : version?.ProductVersion)
                { BaseFolder = ReShadeCompatibility.BasePath(bin) };
            }
        }
        return null;
    }
}

public static partial class GameLocator
{
    public static GameInstallation? Discover(string? saved)
    {
        var known = GameInstallation.FromFolder(saved);
        if (known != null)
            return known;
        using var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        var steamFolder = steam?.GetValue("SteamPath") as string;
        var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        return DiscoverLibraries(steamFolder, manifests);
    }

    private static string ReadManifest(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    public static GameInstallation? DiscoverLibraries(string? steam, string epicManifests)
    {
        if (!string.IsNullOrEmpty(steam))
        {
            var libraries = new List<string> { steam };
            var file = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            libraries.AddRange(VdfField(ReadManifest(file), "path").Select(p => p.Replace(@"\\", @"\")));
            foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var manifest = Path.Combine(library, "steamapps", "appmanifest_381210.acf");
                if (!File.Exists(manifest))
                    continue;
                var install = VdfField(ReadManifest(manifest), "installdir").FirstOrDefault();
                if (install != null && GameInstallation.FromFolder(Path.Combine(library, "steamapps", "common", install)) is { } game)
                    return game;
            }
        }
        if (!Directory.Exists(epicManifests))
            return null;
        foreach (var file in Directory.EnumerateFiles(epicManifests, "*.item"))
        {
            try
            {
                using var doc = JsonDocument.Parse(ReadManifest(file));
                if (doc.RootElement.TryGetProperty("InstallLocation", out var path) && path.ValueKind == JsonValueKind.String &&
                    GameInstallation.FromFolder(path.GetString()) is { } game)
                    return game;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static IEnumerable<string> VdfField(string data, string key) =>
        Regex.Matches(data, "\"" + key + "\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value);
}
