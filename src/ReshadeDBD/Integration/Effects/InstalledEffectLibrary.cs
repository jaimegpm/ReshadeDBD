namespace ReshadeDBD.Integration.Effects;

internal sealed class InstalledEffectLibrary(string data)
{
    private readonly string dataFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data));
    internal string Root { get; } = Path.Combine(Path.GetFullPath(data), "Installed effects");
    private string Shaders => Path.Combine(Root, "Shaders");
    private string Textures => Path.Combine(Root, "Textures");

    internal HashSet<string> FindStored(HashSet<string> missing)
    {
        if (!Directory.Exists(Shaders)) return new(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateFiles(Shaders, "*", options).Select(Path.GetFileName).OfType<string>()
            .Where(name => EffectArchive.IsShader(name) && missing.Contains(name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal Dictionary<string, string> Changes(GameInstallation game) => new ReShadeInstallation(game).EffectFolderChanges(Shaders, Textures);

    internal static void EnsureCanConnect(GameInstallation game) => ReShadeInstallation.EnsureGameClosed(game,
        "Close Dead by Daylight once to connect the effects folder, then try again. You can already apply presets with the files you have.");

    internal void Publish(GameInstallation game, string stage, string[] files, CancellationToken token)
    {
        var changes = Changes(game);
        if (changes.Count > 0) EnsureCanConnect(game);
        var created = new List<string>();
        try
        {
            // Publish dependencies before effects so an interrupted install can be retried.
            foreach (var file in files.OrderBy(EffectArchive.IsShader))
            {
                token.ThrowIfCancellationRequested();
                var target = Path.Combine(Root, Path.GetRelativePath(stage, file));
                var directory = Path.GetDirectoryName(target)!;
                for (var parent = new DirectoryInfo(directory); parent != null && !parent.FullName.Equals(dataFolder, StringComparison.OrdinalIgnoreCase); parent = parent.Parent)
                    if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("The effect destination contains a redirected folder.");
                Directory.CreateDirectory(directory);
                if (File.Exists(target)) continue;
                File.Move(file, target);
                created.Add(target);
            }
            token.ThrowIfCancellationRequested();
            if (changes.Count > 0)
            {
                EnsureCanConnect(game);
                IniSettings.WriteGeneral(game.Config, changes, dataFolder);
            }
        }
        catch
        {
            foreach (var file in created) File.Delete(file);
            throw;
        }
    }
}
