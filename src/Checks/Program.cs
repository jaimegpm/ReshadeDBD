using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

if (args is ["--market-intake", var port])
{
    await MarketIntakeCheck.Run(port);
    return;
}

if (args is ["--tray-profile", var mode] && mode is "cold" or "market")
{
    TrayChecks.Run(mode == "market");
    return;
}

if (args is ["--map-desktop" or "--map-perf", var sample, var locale])
{
    DetectionDesktopChecks.Run(Path.GetFullPath(sample), locale, args[0] == "--map-perf");
    return;
}

if (args is ["--map-settings", var screenshot])
{
    DetectionViewChecks.Run(screenshot);
    return;
}

if (args is ["--shell", ..])
{
    ShellChecks.Run(args.ElementAtOrDefault(1));
    return;
}

if (args is ["--map-samples", var directory, var language])
{
    MapDetectionChecks.Samples(directory, language);
    return;
}

var temp = Directory.CreateTempSubdirectory("ReshadeDBD-check-");
try
{
    var store = new SettingsStore(Path.Combine(temp.FullName, "User"));
    var catalog = new PresetLibrary(store, Path.Combine(AppContext.BaseDirectory, "Assets"));
    Check(catalog.Packs.Count == 1 && catalog.Active.Name == "KL" && Path.GetFileName(catalog.Folder(catalog.Active)) == "KL" &&
        catalog.Presets(catalog.Active).Length == 22, "a fresh library includes only KL with its 22 presets");
    MapDetectionChecks.Run(catalog, store, Check);
    PresetConfirmationChecks.Geometry(Check);
    var auto = PresetLibrary.Search(catalog.Presets(catalog.Active), "autohaven").Single();
    Check(auto.Name == "AutoHeaven", "map aliases resolve spelling differences in KL");
    var mapsFolder = Directory.CreateDirectory(Path.Combine(temp.FullName, "Other maps"));
    File.WriteAllText(Path.Combine(mapsFolder.FullName, "Autohaven Test.ini"), "Techniques=Example@Example.fx");
    var otherMaps = await catalog.ImportAsync(mapsFolder.FullName);
    Check(PresetLibrary.Search(catalog.Presets(catalog.Active), "autohaven").Single().Name == "Autohaven Test", "search uses only the active pack");
    Check(!PresetLibrary.Search(catalog.Presets(catalog.Active), "00.NORMAL").Any(), "an empty search stays inside the pack");
    Check(catalog.Maps.Length == 27 && catalog.Maps.Sum(m => m.Images.Length) == 116, "27 map albums provide 116 local photos");
    Check(EffectRequirements.Read(auto.FilePath).Files.Count == 5, "preset reports its enabled effects");

    var source = Path.Combine(temp.FullName, "Imported");
    Directory.CreateDirectory(Path.Combine(source, "sub"));
    File.WriteAllText(Path.Combine(source, "sample.ini"), "Techniques = Example@Example.fx");
    File.WriteAllText(Path.Combine(source, "sub", "sample.ini"), "Techniques=");
    File.WriteAllText(Path.Combine(source, "ReShade.ini"), "[GENERAL]\nPresetPath=other.ini");
    var imported = await catalog.ImportAsync(source);
    Check(catalog.Active.Id == imported.Id && catalog.Presets(imported).Length == 2, "folder import retains nested presets and excludes runtime configuration");
    catalog.Rename(imported.Id, "Tournament");
    var chosen = catalog.Presets(imported).Single(p => p.RelativePath.Contains(Path.DirectorySeparatorChar));
    catalog.Select(chosen);
    store.Change(s => s with { Zoom = 120, GuideSeen = true, Window = new("screen", 32, 50, 960, 640, false) });
    var restored = new SettingsStore(store.Root);
    var reopened = new PresetLibrary(restored, Path.Combine(AppContext.BaseDirectory, "Assets"));
    Check(reopened.Active.Name == "Tournament" && reopened.Active.Selection == chosen.RelativePath && restored.Current.Zoom == 120 && restored.Current.Window?.X == 32, "selection, name, zoom and placement survive a restart");
    restored.Change(s => s with { PreviewWindow = new("preview", 12, 14, 900, 600, false) });
    store.Change(s => s with { Zoom = 130 });
    Check(new SettingsStore(store.Root).Current.PreviewWindow?.X == 12 && store.Current.Zoom == 130, "simultaneous window preferences preserve other writers");
    Check(File.Exists(Path.Combine(source, "sub", "sample.ini")), "import preserves the user's files");
    var empty = Directory.CreateDirectory(Path.Combine(temp.FullName, "Empty")).FullName;
    try
    {
        await catalog.ImportAsync(empty);
        throw new Exception("An empty folder was accepted.");
    }
    catch (InvalidDataException) { }
    Check(catalog.Packs.Count == 3, "failed import leaves the library intact");

    var steam = Path.Combine(temp.FullName, "Steam");
    var library = Path.Combine(temp.FullName, "SteamLibrary");
    var apps = Directory.CreateDirectory(Path.Combine(library, "steamapps")).FullName;
    Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
    File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"path\" \"" + library.Replace(@"\", @"\\") + "\"");
    File.WriteAllText(Path.Combine(apps, "appmanifest_381210.acf"), "\"installdir\" \"Dead by Daylight\"");
    var steamRoot = Path.Combine(apps, "common", "Dead by Daylight");
    MakeGame(steamRoot, "Win64");
    var epic = Directory.CreateDirectory(Path.Combine(temp.FullName, "EpicManifests")).FullName;
    var detected = GameLocator.DiscoverLibraries(steam, epic);
    Check(detected?.Store == "Steam" && detected.Root == steamRoot, "Steam discovery resolves a non-default library");
    var epicRoot = Path.Combine(temp.FullName, "Unusual Epic path");
    var epicExe = MakeGame(epicRoot, "EGS");
    File.WriteAllText(Path.Combine(epic, "bad.item"), "{broken");
    File.WriteAllText(Path.Combine(epic, "dbd.item"), System.Text.Json.JsonSerializer.Serialize(new
    {
        InstallLocation = epicRoot
    }));
    Check(GameLocator.DiscoverLibraries(null, epic)?.Binary == epicExe, "Epic discovery accepts EGS and skips malformed manifests");
    Check(GameInstallation.FromFolder(epicExe)?.Root == epicRoot && GameInstallation.FromFolder(empty) == null, "manual location validates the executable and rejects unrelated folders");

    var fixture = detected! with
    {
        Runtime = Path.Combine(detected!.Folder, "dxgi.dll"),
        Binary = Path.Combine(detected.Folder, "Isolated-DBD-check.exe"),
        Version = "6.0.0"
    };
    var config = "[GENERAL]\r\nPresetPath=old.ini\r\nStartupPresetPath=old.ini\r\nPerformanceMode=1\r\n[INPUT]\r\nKeyEffects=4,0,0,0\r\n";
    File.WriteAllText(fixture.Config, config);
    new ReShadeInstallation(fixture).SetStartupDefault(auto, catalog.Packs[0], store.Root);
    var bytes = File.ReadAllBytes(fixture.Config);
    Check(!bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble), "editing a plain UTF-8 ReShade config preserves its encoding");
    var content = File.ReadAllText(fixture.Config);
    Check(content.Contains("PerformanceMode=1") && content.Contains("KeyEffects=4,0,0,0") && content.Contains("PresetPath=old.ini\r\n") && !content.Contains("StartupPresetPath=old.ini"), "application changes only the official preset entries");
    Check(File.ReadAllText(fixture.Config + ".ReshadeDBD.bak") == config && File.Exists(new ReShadeInstallation(fixture).StartupPath), "previous ReShade settings are recoverable and the new preset exists");
    File.WriteAllText(fixture.Config, config, new System.Text.UTF8Encoding(true));
    var otherData = Path.Combine(store.Root, "with,comma");
    new ReShadeInstallation(fixture).SetStartupDefault(auto, catalog.Packs[0], otherData);
    Check(File.ReadAllBytes(fixture.Config).AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) &&
          File.ReadAllText(fixture.Config).Contains("with,,comma") && File.Exists(new ReShadeInstallation(fixture).StartupPath),
          "BOM and comma-containing ReShade paths round-trip");
    SelectorChecks.Search(store, catalog, otherMaps, Check);
    SelectorChecks.Placement(Check);
    SelectorChecks.Connection(fixture, GameInstallation.FromFolder(epicRoot)!, epic, Path.Combine(store.Root, "Selector, binding checks"), auto, catalog.Packs[0], Check);
    await EffectChecks.Run(fixture, catalog, imported, temp.FullName, Check);
    await EffectInstallChecks.Run(Path.Combine(temp.FullName, "Effect installation"), Check);
    await UpdateChecks.Run(temp.FullName, Check);
    await ReleaseSourceChecks.Run(temp.FullName, Check);
    PackUpgradeChecks.Run(temp.FullName, Check);
    await CoverageChecks.Run(temp.FullName, Check);
    await MarketChecks.Run(temp.FullName, Check);
    Console.WriteLine("All checks passed.");
}
finally { temp.Delete(true); }

static void Check(bool success, string label)
{
    if (!success)
        throw new InvalidOperationException(label);
    Console.WriteLine("PASS  " + label);
}
static string MakeGame(string root, string binaries)
{
    var bin = Directory.CreateDirectory(Path.Combine(root, "DeadByDaylight", "Binaries", binaries));
    var exe = Path.Combine(bin.FullName, "DeadByDaylight-" + binaries + "-Shipping.exe");
    File.WriteAllBytes(exe, []);
    return exe;
}
