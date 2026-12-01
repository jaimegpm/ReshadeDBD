using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

internal static class EffectChecks
{
    internal static async Task Run(GameInstallation game, PresetLibrary library, Pack imported, string temp, Action<bool, string> check)
    {
        check(ReShadeCompatibility.Evaluate(false, null, false) == ReShadeState.Missing &&
            ReShadeCompatibility.Evaluate(true, "custom", true) == ReShadeState.UnknownVersion &&
            ReShadeCompatibility.Evaluate(true, "5.9.9", true) == ReShadeState.Outdated &&
            ReShadeCompatibility.Evaluate(true, "6.0.0", false) == ReShadeState.MissingConfiguration &&
            new[] { "6.0", "6.0.0", "6.6.2", "6.10.0.1", "7.0.0" }.All(v => ReShadeCompatibility.Evaluate(true, v, true) == ReShadeState.Ready),
            "version checks distinguish missing, unknown, old, unconfigured and supported installations");

        var customBase = Directory.CreateDirectory(Path.Combine(game.Folder, "Separate ReShade base")).FullName;
        File.WriteAllText(game.Config, "[INSTALL]\nBasePath=Separate ReShade base\n");
        var located = GameInstallation.FromFolder(game.Root)!;
        check(located.BaseFolder == customBase && located.Config == Path.Combine(customBase, "ReShade.ini"), "the game bootstrap can select a separate ReShade configuration directory");
        game = game with { BaseFolder = customBase };
        var effectsFolder = Directory.CreateDirectory(Path.Combine(customBase, "Effects, local")).FullName;
        var nested = Directory.CreateDirectory(Path.Combine(effectsFolder, "Nested")).FullName;
        File.WriteAllText(Path.Combine(effectsFolder, "Shared.fx"), "");
        File.WriteAllText(Path.Combine(nested, "Utility.addonfx"), "");
        File.WriteAllText(Path.Combine(nested, "NotAnEffect.fxh"), "");
        File.WriteAllText(Path.Combine(customBase, "AtRoot.fx"), "");
        File.WriteAllText(game.Config, "[GENERAL]\n");
        check(new ReShadeInstallation(game).InstalledEffects().SetEquals(["AtRoot.fx"]), "missing search-path setting uses the runtime base nonrecursively");
        File.WriteAllText(game.Config, "[GENERAL]\nEffectSearchPaths=Effects,, local\n");
        check(new ReShadeInstallation(game).InstalledEffects().SetEquals(["Shared.fx"]), "comma-escaped shader paths respect nonrecursive scans");
        File.WriteAllText(game.Config, "[GENERAL]\nEffectSearchPaths=Effects,, local\\**\n");
        var available = new ReShadeInstallation(game).InstalledEffects();
        check(available.SetEquals(["Shared.fx", "Utility.addonfx"]), "recursive shader searches recognize effect source files and omit include files");

        var source = Directory.CreateDirectory(Path.Combine(temp, "New preset files")).FullName;
        var file = Path.Combine(source, "Effect check.ini");
        File.WriteAllText(file, "Techniques=One@Shared.fx,Two@shared.fx,Extra@Absent.fx,Plain\nTechniqueSorting=Inactive@No.fx\n[No.fx]\nTechniques=Ignored@Another.fx\n");
        await library.AddFilesAsync(imported, [file]);
        var nl = library.Packs.First(p => p.Id == "NL");
        await library.AddFilesAsync(nl, [file]);
        var catalog = library.ReadCatalog(library.Packs);
        library.UseCatalog(catalog);
        var chosen = library.Presets(imported).Single(p => p.Name == "Effect check");
        check(library.Presets(nl).Any(p => p.Name == "Effect check" && p.FilePath.StartsWith(library.ManagedRoot)) &&
            !File.Exists(Path.Combine(library.Folder(nl), "Effect check.ini")), "additions to a bundled pack go to user data and survive application updates");
        var audit = EffectAudit.Scan(catalog, available, new());
        var report = audit.For(chosen);
        check(report.Required.Length == 2 && report.Present == 1 && report.Missing.SequenceEqual(["Absent.fx"]) && report.Unqualified.SequenceEqual(["Plain"]),
            "only enabled techniques contribute missing filenames and bare technique names remain unverified");
        check(audit.ForPack(imported.Id).Missing.Count(n => n == "Absent.fx") == 1, "pack checks deduplicate shared missing files");
        var setup = Path.Combine(temp, "Setup selection.ini");
        EffectAudit.WriteSetupPreset(setup, report);
        check(File.ReadAllText(setup).Trim() == "Techniques=Extra@Absent.fx", "the official setup receives just the missing source files from real techniques");
        check(!EffectAudit.Scan(catalog, null, audit).For(chosen).Checked && EffectAudit.Scan(catalog, null, audit).For(chosen).Missing.Length == 0,
            "an unknown installation never labels every effect as missing");
        var stored = chosen.FilePath;
        File.WriteAllText(stored, "Techniques=Replacement@Utility.addonfx\n");
        var after = EffectAudit.Scan(catalog, available, audit);
        check(after.For(chosen).Present == 1 && after.For(chosen).Missing.Length == 0 && after.For(chosen).Unqualified.Length == 0,
            "editing a stored preset invalidates its requirements on the next event");
        var savedTime = File.GetLastWriteTimeUtc(stored);
        File.WriteAllText(stored, "Techniques=Replacement@Another.addonfx\n");
        File.SetLastWriteTimeUtc(stored, savedTime);
        after = EffectAudit.Scan(catalog, available, after, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { stored });
        check(after.For(chosen).Missing.SequenceEqual(["Another.addonfx"]), "an edit event refreshes a preset even when both its length and timestamp stay the same");
        File.Delete(stored);
        check(EffectAudit.Scan(catalog, available, after).For(chosen).Unreadable.Length == 1 &&
            !library.ReadCatalog([imported])[imported.Id].Any(p => p.FilePath == stored), "deleted presets are safely handled between enumeration and checking");
        var invalid = Path.Combine(source, "Not a preset.ini");
        File.WriteAllText(invalid, "[GENERAL]\nPresetPath=foo.ini");
        try { await library.AddFilesAsync(imported, [file, invalid]); throw new Exception("Invalid batch was imported."); }
        catch (InvalidDataException) { }
        check(!File.Exists(stored), "an invalid batch cannot leave a partial import");
    }
}
