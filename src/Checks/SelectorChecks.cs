using System.Drawing;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

internal static class SelectorChecks
{
    internal static void Search(SettingsStore settings, PresetLibrary library, Pack other, Action<bool, string> check)
    {
        library.Activate("NL");
        SelectorIndex Index() => new(library, library.Active);
        var index = Index();
        var auto = index.Search(SearchMode.Map, "auto").First();
        check(auto.Title == "Autohaven Wreckers" && auto.Preset.Name == "AutoHeaven" && File.Exists(auto.Photo), "map search resolves the KL alias and a local thumbnail");
        check(auto.Selection(SearchMode.Map).Detail == auto.Title && auto.Selection(SearchMode.Preset).Detail == null &&
            index.Search(SearchMode.Map, "default").First().Selection(SearchMode.Map).Detail == "Pack default",
            "confirmations distinguish a map, a direct preset and the pack default");
        check(index.Search(SearchMode.Map, "autohvaen").First().Title == auto.Title, "map search tolerates a transposed letter");
        check(index.Search(SearchMode.Map, "Lerys memorial").First().Title == "Léry's Memorial Institute", "map search ignores accents, punctuation and spaces");
        check(index.Search(SearchMode.Map, "Trickster's Delusion").First().Preset.Name == "Tricksters delusion", "a map named in a preset file resolves to that preset");
        check(index.Search(SearchMode.Map, "dead sands").First() is { Title: "Dead Sands", Preset.Name: "DeadSands_v2" } && File.Exists(index.Assignment("Hartshorne Mall")?.Photo),
            "every current realm map has photos and Dead Sands uses its own preset");
        check(index.Search(SearchMode.Preset, "00.normal").First().Preset.Name == "00.NORMAL" &&
            index.Search(SearchMode.Preset, "Blood Lodge").Length == 0, "filename mode searches filenames independently of map assignments");
        check(index.Search(SearchMode.Map, "   ").Length == 0 && index.Search(SearchMode.Map, "zzqzz").Length == 0, "empty and unmatched queries have no selection");
        check(index.Search(SearchMode.Map, "default").First() is { IsDefault: true, Title: "Default", Preset.Name: "00.NORMAL" } &&
            index.Search(SearchMode.Map, "normal").First().IsDefault && index.Search(SearchMode.Map, "lobby").First().IsDefault &&
            index.Search(SearchMode.Preset, "default").First() is { IsDefault: true, Title: "00.NORMAL" } &&
            index.Search(SearchMode.Preset, "default").Count(r => r.IsDefault) == 1, "the pack default is found by name in both search modes");

        var coldwind = index.Assignment("Coldwind Farm")!.Preset;
        library.Assign("Autohaven Wreckers", coldwind.RelativePath);
        library.Assign("Gas Heaven", "00.NORMAL.ini");
        index = Index();
        check(index.Search(SearchMode.Map, "gas heaven").First() is { Title: "Gas Heaven", Preset.Name: "00.NORMAL" } &&
            index.Assignment("Blood Lodge")?.Preset == coldwind, "an exact map outranks the realm alias and unassigned children inherit the realm");
        library.AddMap("Night Arena");
        library.Assign("Night Arena", auto.Preset.RelativePath);
        library.SetPhoto("Night Arena", auto.Photo!);
        library.SetFallback(coldwind.RelativePath);
        library.Assign("Night Arena", null);
        index = Index();
        var custom = index.Assignment("Night Arena") ?? throw new Exception("The custom map disappeared.");
        check(custom is { IsFallback: true } && custom.Preset == coldwind && File.Exists(custom.Photo) && custom.Photo != auto.Photo, "custom maps and imported thumbnails survive a return to automatic assignment");
        check(index.Search(SearchMode.Map, "default").First().Preset == coldwind, "the Default result follows the chosen pack default");
        library.Assign("Autohaven Wreckers", "");
        check(Index().Assignment("Blood Lodge") is { IsFallback: true, Preset.Name: "Coldwind_v2" }, "an explicit realm fallback applies to its unmapped locations");
        settings.Change(s => s with { Selector = s.Selector with { Mode = SearchMode.Preset, Thumbnails = false, Position = new("Side screen", 0.9, 1) } });
        var restored = new SettingsStore(settings.Root);
        var restoredLibrary = new PresetLibrary(restored, Path.Combine(AppContext.BaseDirectory, "Assets"));
        check(restored.Current.Selector is { Mode: SearchMode.Preset, Thumbnails: false, Position.Y: 1 } &&
            new SelectorIndex(restoredLibrary, restoredLibrary.Active).Assignment("Night Arena")?.Photo == custom.Photo, "search preferences, position, assignments and photos persist across launches");
        library.SetPhoto("Night Arena", null);
        check(!File.Exists(custom.Photo), "resetting a thumbnail releases its stored copy");
        library.Activate(other.Id);
        index = Index();
        check(index.Search(SearchMode.Map, "auto").First().Preset.Name == "Autohaven Test" && index.Assignment("Night Arena") == null,
            "changing the active pack isolates presets, fallbacks and custom maps");
    }

    internal static void Placement(Action<bool, string> check)
    {
        foreach (var scale in new[] { 0.75, 1.0, 1.5, 2.625 })
        {
            var work = new Rectangle(-1920, -180, 1920, 1060);
            foreach (var y in new[] { 0.0, 0.5, 1.0 })
            {
                var place = SelectorLayout.Place(work, 1, y, scale);
                foreach (var count in new[] { 0, 1, 3, 5, 60 })
                {
                    var window = place.Bounds(count);
                    if (!work.Contains(window) || place.Input.Right != work.Right ||
                        (place.Above ? window.Bottom != place.Input.Bottom : window.Top != place.Input.Top))
                        throw new Exception("Results moved the input or left the monitor.");
                }
                var fraction = SelectorLayout.Fraction(work, place.Input);
                if (SelectorLayout.Place(work, fraction.X, fraction.Y, scale).Input != place.Input ||
                    y == 0 && place.Above || y == 1 && !place.Above) throw new Exception("Invalid placement round-trip.");
            }
        }
        var tiny = new Rectangle(-225, 7, 205, 106);
        check(tiny.Contains(SelectorLayout.Place(tiny, -1, 2, 1.75).Bounds(20)),
            "results stay within small and offset monitors at different scales and preserve their anchor");
    }

    internal static void Connection(GameInstallation game, GameInstallation epic, string manifests, string data, Preset seed, Pack pack, Action<bool, string> check)
    {
        var config = "[GENERAL]\r\nPresetPath=last.ini\r\nPresetShortcutPaths=one,,two.ini\r\nPresetShortcutKeys=135,1,0,0\r\nPerformanceMode=1\r\n[INPUT]\r\nKeyOverlay=134,0,0,0\r\n";
        File.WriteAllText(game.Config, config);
        var bindings = new LiveBindings(game, data);
        bindings.Connect(seed, 133);
        var slots = bindings.Read();
        check(slots.Select(s => s.Key).SequenceEqual([132, 131]) && slots.All(s => File.ReadAllBytes(s.Path).SequenceEqual(File.ReadAllBytes(seed.FilePath))),
            "connection reserves two available keys and seeds both slots without altering existing shortcuts");
        var connected = File.ReadAllText(game.Config);
        bindings.Connect(seed, 133);
        check(connected == File.ReadAllText(game.Config), "connecting again keeps identical bindings");
        var original = Directory.GetFiles(Path.Combine(data, "Backups"), "*-original.ini").Single();
        check(File.ReadAllText(original) == config, "the first configuration backup survives subsequent changes");
        var broken = connected.Replace("135,1,0,0", "132,0,0,0");
        File.WriteAllText(game.Config, broken);
        check(bindings.Read().Length == 0, "a conflicting external shortcut requires reconnection");
        File.WriteAllText(game.Config, connected);
        var runtime = new ReShadeInstallation(game);
        runtime.SetStartupDefault(seed, pack, data);
        runtime = new ReShadeInstallation(game);
        check(File.Exists(runtime.StartupPath) && Path.GetFileName(runtime.ReadActivePath()) == "last.ini", "pinning a startup preset preserves the last live choice");
        runtime.ClearStartupDefault(data);
        runtime = new ReShadeInstallation(game);
        check(runtime.StartupPath == null && Path.GetFileName(runtime.ReadActivePath()) == "last.ini", "clearing the startup choice preserves the live preset");
        bindings.Disconnect();
        check(bindings.Read().Length == 0 && File.ReadAllText(game.Config).Contains("PresetShortcutPaths=one,,two.ini\r\nPresetShortcutKeys=135,1,0,0") &&
            File.ReadAllText(game.Config).Contains("KeyOverlay=134,0,0,0"), "disconnect preserves comma-escaped third party bindings and overlay controls");
        var malformed = config.Replace("135,1,0,0", "135,1");
        File.WriteAllText(game.Config, malformed);
        try { bindings.Connect(seed, 133); throw new Exception("Malformed bindings were accepted."); }
        catch (InvalidDataException) { }
        check(File.ReadAllText(game.Config) == malformed, "invalid shortcut configuration is preserved");
        File.WriteAllText(Path.Combine(manifests, "launch.item"), System.Text.Json.JsonSerializer.Serialize(new
        {
            InstallLocation = epic.Root, CatalogNamespace = "game", CatalogItemId = "id", AppName = "My Game"
        }));
        check(GameLauncher.Address(game, manifests) == "steam://rungameid/381210" &&
            GameLauncher.Address(epic, manifests) == "com.epicgames.launcher://apps/game%3Aid%3AMy%20Game?action=launch&silent=true",
            "Steam and Epic use their launcher protocols and the matching installation manifest");
    }
}
