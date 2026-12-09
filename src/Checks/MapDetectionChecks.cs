using System.Diagnostics;
using System.Drawing;
using ReshadeDBD.Detection;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

internal static class MapDetectionChecks
{
    internal static void Run(PresetLibrary library, SettingsStore store, Action<bool, string> check)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Detection", "Map names.json");
        var english = new MapNames(path, "eng");
        var spanish = new MapNames(path, "spa");
        var west = spanish.Match("ALA OESTE DE LA COMISARÍA DE RACCOON CITY", "RACCOON CITY", true);
        check(west?.Name == "Raccoon City Police Station West Wing", "Spanish titles select the correct wing");
        check(spanish.Match("Ala este del departamento de policía de Raccoon City", "", true)?.Name.EndsWith("East Wing") == true, "Latin American Spanish titles select the correct wing");
        check(english.Match("Mount Ormond Res0rt", "ORMOND", true)?.Name == "Mount Ormond Resort", "the realm confirms a noisy title");
        check(english.Match("Mount Ormond Resort", "Coldwind Farm", true) == null, "conflicting map and realm do not switch");
        check(english.Match("MATCH START", "", false) == null && english.Match("Raccoon City Police Station est Wing", "", true) == null, "unrelated text and uncertain wings do not switch");
        var index = new SelectorIndex(library, library.Active);
        check(west!.Resolve(index) == index.Assignment(west.Name)?.Preset, "recognized names use the active pack's selector assignments");
        var separate = new SettingsStore(Path.Combine(store.Root, "Detection checks"));
        var scoped = new PresetLibrary(separate, Path.Combine(AppContext.BaseDirectory, "Assets"));
        var choices = scoped.Presets(scoped.Active).Take(2).ToArray();
        const string station = "Raccoon City Police Station";
        scoped.Assign(station + " East Wing", choices[0].RelativePath);
        scoped.Assign(station + " West Wing", choices[1].RelativePath);
        var scopedIndex = new SelectorIndex(scoped, scoped.Active);
        check(new DetectedMap(station, "Raccoon City").Resolve(scopedIndex) == null && west.Resolve(scopedIndex) == choices[1],
            "an ambiguous station cannot choose between separately assigned wings");
        scoped.AddMap("Badham Preschool I");
        scoped.AddMap("Badham Preschool II");
        scoped.Assign("Badham Preschool I", choices[0].RelativePath);
        scoped.Assign("Badham Preschool II", choices[1].RelativePath);
        scopedIndex = new(scoped, scoped.Active);
        check(english.Match("BADHAM PRESCHOOL |", "SPRINGWOOD", true)?.Resolve(scopedIndex) == choices[0] &&
            english.Match("BADHAM PRESCHOOL II", "SPRINGWOOD", true)?.Resolve(scopedIndex) == choices[1] &&
            english.Match("BADHAM PRESCHOOL", "SPRINGWOOD", true)?.Resolve(scopedIndex) == null,
            "a visible numeral resolves the right variant and a missing numeral cannot choose between presets");
        scoped.KeepDefault(["Haddonfield"]);
        scopedIndex = new(scoped, scoped.Active);
        check(new DetectedMap("Lampkin Lane", "Haddonfield").Resolve(scopedIndex) == scopedIndex.Fallback, "a known map without a preset uses the active pack default");
        var gate = new BannerGate();
        check(!gate.Observe(west, 0) && gate.Observe(west, 180) && !gate.IsQuiet(181), "two independent frames request a switch without claiming it was applied");
        gate.Failed(west);
        gate.Interrupt();
        var different = new DetectedMap("Mount Ormond Resort", "Ormond");
        check(!gate.Observe(different, 200) && !gate.Observe(different, 380), "a failed intro cannot spend its retry on a different title");
        check(!gate.Observe(west, 400) && gate.Observe(west, 580), "a failed switch can retry after focus returns and two fresh frames agree");
        gate.Failed(west);
        check(!gate.Observe(west, 800) && !gate.Observe(west, 980), "a persistent title cannot repeatedly retry a failing switch");
        gate.Observe(null, 1200);
        gate.Observe(null, 2200);
        check(!gate.Observe(west, 2400) && gate.Observe(west, 2580), "the same map in a new intro gets its own attempt");
        gate.Suppress(2600);
        gate.Interrupt();
        check(!gate.Observe(west, 22700) && !gate.Observe(west, 22900), "a persistent title cannot repeat a confirmed switch after the quiet period");
        gate.Observe(null, 23000);
        gate.Observe(null, 24000);
        check(!gate.Observe(west, 30000) && !gate.Observe(null, 30200) && !gate.Observe(west, 30400), "a missed or interrupted frame clears the pending match");
        gate.Suppress(30400);
        check(!gate.Observe(west, 30600) && !gate.Observe(west, 30800), "manual selection overrides pending recognition");
        check(!store.Current.Detection.Enabled && GameText.FromTag("es-MX", false).Model == "spa" && GameText.FromTag("fr", false).Model == null, "detection is opt in and gates unsupported languages");
        var hold = new DetectionOptions { Enabled = true, HoldOnly = true, Shortcut = new(6) };
        check(hold.ShouldRead(true, true, true, false) && !hold.ShouldRead(true, true, false, false) &&
            !hold.ShouldRead(false, true, true, true) && !new DetectionOptions().ShouldRead(true, true, true, true),
            "hold mode reads only for a held shortcut in the focused game and the master switch stops all reads");
        check(hold.ShouldRead(true, false, false, true) && !hold.ShouldRead(true, false, true, false),
            "a capture test can run without a ReShade connection and disconnected play cannot switch");
        var client = new Rectangle(-3440, 80, 3440, 1440);
        check(TitleLayout.For(client, true).All(l => client.Contains(l.Probe)) && TitleLayout.For(client, true).First().View.Width == 2560, "ultrawide probes stay inside the correct monitor and honor HUD constraint");
        check(new SelectorShortcut(5).IsMouse && new SelectorShortcut(6).IsMouse && !new SelectorShortcut(0xBA).IsMouse, "side buttons and regional keyboard keys remain distinct");
    }

    internal static void Samples(string directory, string model)
    {
        using var reader = new TitleReader(model);
        foreach (var file in Directory.EnumerateFiles(directory, "*.bmp").Order())
        {
            using var image = new Bitmap(file);
            var timer = Stopwatch.StartNew();
            var frame = MapFrame.Read(new Rectangle(Point.Empty, image.Size), false, (area, size) =>
            {
                if (size == area.Size) return PixelBand.Read(image, area);
                using var resized = new Bitmap(size.Width, size.Height);
                using (var g = Graphics.FromImage(resized)) g.DrawImage(image, new Rectangle(Point.Empty, size), area, GraphicsUnit.Pixel);
                return PixelBand.Read(resized, new Rectangle(Point.Empty, size));
            }, () => reader, false, default);
            var title = frame.Map?.Name ?? "";
            if (frame.Map?.Variant is { } variant) title += " " + variant;
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(file)}\t{title}\t{timer.ElapsedMilliseconds}");
        }
    }
}
