using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

internal static class CoverageChecks
{
    internal static async Task Run(string temp, Action<bool, string> check)
    {
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var store = new SettingsStore(Path.Combine(temp, "Coverage"));
        var library = new PresetLibrary(store, assets);
        PackCoverage Coverage() => new(library, library.Active);
        var stock = Coverage();
        check(stock.Maps.Length == 27 && stock.Own == 20 && stock.Uncovered.Length == 7 && stock.Unlinked.Length == 1,
            "KL gives 20 of the 27 realms their own preset and reports the rest");

        var source = Directory.CreateDirectory(Path.Combine(temp, "Coverage pack")).FullName;
        foreach (var name in new[] { "00.NORMAL", "Coldwind", "Coldwind_alt", "Harthorne v2", "night look" })
            File.WriteAllText(Path.Combine(source, name + ".ini"), "Techniques=Example@Example.fx");
        await library.ImportAsync(source);
        var imported = Coverage();
        check(imported.Own == 1 && imported.Uncovered.Length == 26 && imported.Unlinked.Select(p => p.Name).SequenceEqual(["Harthorne v2", "night look"]),
            "an imported pack reports maps on its default and presets no map uses, but not a second preset for a covered map");
        var typo = imported.Unlinked[0];
        check(imported.Suggest(typo)?.Name == "Hartshorne Mall" && imported.Suggest(imported.Unlinked[1]) == null,
            "a misspelled map name gets a suggestion and an unrelated name gets none");

        library.Assign("Hartshorne Mall", typo.RelativePath);
        library.SetStandalone("night look.ini");
        var linked = Coverage();
        check(linked.Own == 2 && linked.Unlinked.Length == 0 && linked.Uncovered.Length == 25, "linking a preset or marking it as standalone clears its warning");
        library.KeepDefault(linked.Uncovered.Select(m => m.Name));
        check(Coverage() is { Attention: 0, Own: 2 }, "accepting the pack default clears the map warnings without counting those maps as covered");

        library.Assign("Fallen Refuge", "night look.ini");
        library.Assign("Haddonfield", null);
        library.AddMap("Night Arena");
        var reopened = new PresetLibrary(new SettingsStore(store.Root), assets);
        var later = new PackCoverage(reopened, reopened.Active);
        check(later.Own == 3 && reopened.Active.StandalonePresets.Length == 0 && later.Unlinked.Length == 0 &&
            later.Uncovered.Select(m => m.Name).SequenceEqual(["Haddonfield", "Night Arena"]),
            "coverage choices persist, and a map returned to automatic or added later asks again on its own");

        reopened.Assign("Coldwind Farm", "Coldwind_alt.ini");
        File.Delete(reopened.Presets(reopened.Active).First(p => p.RelativePath == "Coldwind_alt.ini").FilePath);
        var pruned = new PresetLibrary(new SettingsStore(store.Root), assets);
        check(new SelectorIndex(pruned, pruned.Active).Assignment("Coldwind Farm") is { IsFallback: false, Preset.Name: "Coldwind" },
            "a map whose chosen preset was removed goes back to the preset named after it");
    }
}
