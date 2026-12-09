using System.Text.Json;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

internal static class PackUpgradeChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var user = Directory.CreateDirectory(Path.Combine(root, "Upgrade profile")).FullName;
        var assets = Directory.CreateDirectory(Path.Combine(root, "New assets")).FullName;
        Directory.CreateDirectory(Path.Combine(assets, "Packs", "KL"));
        var old = Directory.CreateDirectory(Path.Combine(root, "Previous app")).FullName;
        var source = Directory.CreateDirectory(Path.Combine(old, "Assets", "Packs", "compFilters"));
        var local = Directory.CreateDirectory(Path.Combine(user, "Packs", "compFilters"));
        File.WriteAllText(Path.Combine(old, "sq.version"), "<package><metadata><id>ReshadeDBD.Desktop</id></metadata></package>");
        File.WriteAllText(Path.Combine(source.FullName, "custom.ini"), "Techniques=Old@Old.fx");
        File.WriteAllText(Path.Combine(local.FullName, "custom.ini"), "Techniques=Mine@Mine.fx");
        var nested = Directory.CreateDirectory(Path.Combine(source.FullName, "Maps"));
        File.WriteAllText(Path.Combine(nested.FullName, "Ormond.ini"), "Techniques=Snow@Snow.fx");
        var imported = new Pack(Guid.NewGuid().ToString("N"), "Tournament", false);
        var comp = new Pack("compFilters", "My competitive pack", true, "custom.ini") { DefaultPreset = "custom.ini", MapAssignments = new() { ["Ormond"] = "custom.ini" } };
        Pack[] packs = [new("NL", "NL", true), comp, imported];
        void WriteOldSettings() => File.WriteAllText(Path.Combine(user, "settings.json"), JsonSerializer.Serialize(new { Packs = packs, ActivePack = comp.Id, Zoom = 130, GuideSeen = true }));
        WriteOldSettings();
        var store = new SettingsStore(user);
        InstalledPacks.Preserve(store, assets, "ReshadeDBD.Desktop", [old]);
        InstalledPacks.Preserve(store, assets, "ReshadeDBD.Desktop", [old]);
        var saved = new SettingsStore(user).Current;
        check(saved.ShowManualConfirmation && saved.ShowAutomaticConfirmation, "an existing settings file starts with both confirmations enabled");
        check(saved.Packs.Select(p => p.Name).SequenceEqual(["KL", comp.Name, imported.Name]) && saved.ActivePack == comp.Id && saved.Zoom == 130 && saved.GuideSeen,
            "upgrading relabels the stock pack and retains the active pack, imported packs and preferences");
        var retained = saved.Packs.Single(p => p.Id == comp.Id);
        check(!retained.Bundled && retained.DefaultPreset == comp.DefaultPreset && retained.MapAssignments["Ormond"] == comp.Selection &&
              File.ReadAllText(Path.Combine(local.FullName, "Maps", "Ormond.ini")) == "Techniques=Snow@Snow.fx" &&
              File.ReadAllText(Path.Combine(local.FullName, "custom.ini")) == "Techniques=Mine@Mine.fx",
            "retiring a stock pack preserves nested presets and assignments and never overwrites local edits");
        store.Change(s => s with { Packs = s.Packs.Select(p => p.Id == "NL" ? p with { Name = "NL" } : p).ToArray() });
        check(new SettingsStore(user).Current.Packs[0].Name == "NL", "a later user rename survives the one-time stock label change");
        packs[2] = imported with { Name = "KL" };
        WriteOldSettings();
        check(new SettingsStore(user).Current.Packs[0].Name == "KL (2)", "the stock label does not take an existing user pack name");
        packs[0] = packs[0] with { Name = "My filters" };
        WriteOldSettings();
        check(new SettingsStore(user).Current.Packs[0].Name == "My filters", "a personalized name is respected on upgrade");
        var fresh = new SettingsStore(Path.Combine(root, "Clean profile"));
        InstalledPacks.Preserve(fresh, assets, "ReshadeDBD.Desktop", [old]);
        check(fresh.Current.Packs.Length == 1 && !Directory.Exists(Path.Combine(fresh.Root, "Packs", comp.Id)),
            "a clean profile never imports the retired pack from another installation");
    }
}
