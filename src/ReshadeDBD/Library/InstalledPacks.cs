using System.Xml.Linq;
using Microsoft.Win32;
using ReshadeDBD.Storage;
using Velopack.Locators;

namespace ReshadeDBD.Library;

internal static class InstalledPacks
{
    internal static void PreserveDuringSetup(bool installing)
    {
        var settings = new SettingsStore(SettingsStore.DefaultRoot);
        var locator = VelopackLocator.Current;
        if (locator.AppId == null || locator.RootAppDir == null) return;
        var previous = installing ? PreviousInstallations(locator.RootAppDir, locator.AppId) : Children(locator.AppTempDir);
        Preserve(settings, Program.Assets, locator.AppId, previous);
    }

    internal static void Preserve(SettingsStore settings, string assets, string appId, IEnumerable<string> previousContent)
    {
        var retired = settings.Current.Packs.Where(p => p.Bundled && !Directory.Exists(Path.Combine(assets, "Packs", p.FolderName))).ToArray();
        if (retired.Length == 0) return;
        var sources = previousContent.Where(folder => BelongsToApp(folder, appId)).ToArray();
        foreach (var pack in retired)
        {
            var original = sources.Select(folder => Path.Combine(folder, "Assets", "Packs", pack.FolderName)).FirstOrDefault(Directory.Exists);
            if (original == null) continue;
            var target = Path.Combine(settings.Root, "Packs", pack.Id);
            foreach (var file in PresetLibrary.Enumerate(original))
            {
                var copy = Path.Combine(target, Path.GetRelativePath(original, file));
                if (File.Exists(copy)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                var staging = copy + "." + Guid.NewGuid().ToString("N") + ".partial";
                try
                {
                    File.Copy(file, staging);
                    File.Move(staging, copy, false);
                }
                catch (IOException) when (File.Exists(copy)) { }
                finally { File.Delete(staging); }
            }
            settings.Change(s => s with { Packs = s.Packs.Select(p => p.Id == pack.Id ? p with { Bundled = false } : p).ToArray() });
        }
    }

    // Velopack keeps the previous content on disk until the new app's setup callback returns.
    private static IEnumerable<string> PreviousInstallations(string root, string appId)
    {
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + appId, "InstallLocation", null) is string registered)
            yield return Path.Combine(registered, "current");
        var name = Path.GetFileNameWithoutExtension(root) + ".";
        foreach (var folder in Children(Path.GetDirectoryName(root), name + "*").OrderByDescending(Directory.GetLastWriteTimeUtc))
        {
            var suffix = Path.GetFileName(folder)[name.Length..];
            if (suffix.Length == 16 && suffix.All(char.IsAsciiLetterOrDigit))
                yield return Path.Combine(folder, "current");
        }
    }

    private static IEnumerable<string> Children(string? folder, string pattern = "*") =>
        Directory.Exists(folder) ? Directory.EnumerateDirectories(folder, pattern, new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }) : [];

    private static bool BelongsToApp(string folder, string id)
    {
        var manifest = Path.Combine(folder, "sq.version");
        if (!File.Exists(manifest)) return false;
        try { return XDocument.Load(manifest).Descendants().Any(e => e.Name.LocalName == "id" && e.Value == id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return false; }
    }
}
