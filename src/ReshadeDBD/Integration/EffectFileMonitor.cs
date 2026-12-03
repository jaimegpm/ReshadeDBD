using System.Windows.Threading;

namespace ReshadeDBD.Integration;

internal sealed class EffectFileMonitor : IDisposable
{
    private enum Source { Presets, Shaders, Game }
    private sealed record Root(string Path, bool Recursive, Source Source);
    private readonly Dictionary<Root, FileSystemWatcher> watchers = [];
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer timer;
    private readonly Action<string[]?> refresh;
    private readonly HashSet<string> changedPresets = new(StringComparer.OrdinalIgnoreCase);
    private bool rescanPresets;
    private GameInstallation? game;
    private string signature = "";
    private int dirty, queued;
    private bool disposed;

    public EffectFileMonitor(Dispatcher dispatcher, Action<string[]?> refresh)
    {
        this.dispatcher = dispatcher;
        this.refresh = refresh;
        timer = new(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var reason = Interlocked.Exchange(ref dirty, 0);
            if (reason != 2 && (reason != 1 || Signature() == signature)) return;
            string[]? changed;
            lock (changedPresets)
            {
                changed = rescanPresets ? null : changedPresets.ToArray();
                rescanPresets = false;
                changedPresets.Clear();
            }
            refresh(changed);
        };
    }

    public void Observe(string packs, GameInstallation? installation, ReShadeInstallation? runtime)
    {
        game = installation;
        signature = Signature();
        var roots = new HashSet<Root> { new(Directory.CreateDirectory(packs).FullName, true, Source.Presets) };
        if (game != null)
        {
            roots.Add(new(game.Folder, false, Source.Game));
            roots.Add(new(game.BaseFolder, false, Source.Game));
        }
        foreach (var path in runtime?.SearchPaths(true) ?? [])
        {
            var recursive = Path.GetFileName(path) == "**";
            var directory = recursive ? Path.GetDirectoryName(path)! : path;
            var parent = new DirectoryInfo(directory);
            while (parent != null && !parent.Exists) parent = parent.Parent;
            if (parent != null) roots.Add(new(parent.FullName, recursive && Directory.Exists(directory), Source.Shaders));
        }
        foreach (var key in watchers.Keys.Except(roots).ToArray())
        {
            watchers[key].Dispose();
            watchers.Remove(key);
        }
        foreach (var root in roots.Where(r => !watchers.ContainsKey(r)))
        {
            try
            {
                var watch = new FileSystemWatcher(root.Path) { IncludeSubdirectories = root.Recursive,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                watch.Changed += (_, e) => Changed(root.Source, e.FullPath, e.ChangeType);
                watch.Created += (_, e) => Changed(root.Source, e.FullPath, e.ChangeType);
                watch.Deleted += (_, e) => Changed(root.Source, e.FullPath, e.ChangeType);
                watch.Renamed += (_, e) => { Changed(root.Source, e.OldFullPath, e.ChangeType); Changed(root.Source, e.FullPath, e.ChangeType); };
                watch.Error += (_, _) => dispatcher.BeginInvoke(() => Recover(root, watch));
                watchers.Add(root, watch);
                watch.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (watchers.Remove(root, out var watch)) watch.Dispose();
            }
        }
    }

    internal void BeginFullScan()
    {
        timer.Stop();
        Interlocked.Exchange(ref dirty, 0);
        lock (changedPresets)
        {
            rescanPresets = false;
            changedPresets.Clear();
        }
    }

    private void Recover(Root root, FileSystemWatcher failed)
    {
        if (disposed || !watchers.TryGetValue(root, out var current) || current != failed) return;
        watchers.Remove(root);
        failed.Dispose();
        lock (changedPresets) rescanPresets = true;
        Queue(true);
    }

    private void Changed(Source source, string path, WatcherChangeTypes change)
    {
        var ext = Path.GetExtension(path);
        if (source == Source.Game)
        {
            var name = Path.GetFileName(path);
            if (name.Equals("ReShade.ini", StringComparison.OrdinalIgnoreCase)) Queue(false);
            else if (name.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase) || name.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase)) Queue(true);
            return;
        }
        var relevant = source == Source.Presets ? ext.Equals(".ini", StringComparison.OrdinalIgnoreCase) :
            ext.Equals(".fx", StringComparison.OrdinalIgnoreCase) || ext.Equals(".addonfx", StringComparison.OrdinalIgnoreCase);
        if (!relevant && (change == WatcherChangeTypes.Changed || ext.Length != 0 && !Directory.Exists(path))) return;
        if (source == Source.Presets)
        {
            lock (changedPresets)
            {
                if (relevant) changedPresets.Add(path);
                else rescanPresets = true;
            }
        }
        Queue(true);
    }

    private string Signature()
    {
        if (game == null) return "";
        try
        {
            var path = ReShadeCompatibility.BasePath(game.Folder);
            var ini = Path.Combine(path, "ReShade.ini");
            if (!File.Exists(ini)) return path;
            var general = IniSettings.Section(ini, "GENERAL");
            return string.Join('|', path, general.GetValueOrDefault("EffectSearchPaths", "."), general.GetValueOrDefault("PerformanceMode"),
                general.GetValueOrDefault("StartupPresetPath"), general.GetValueOrDefault("PresetShortcutKeys"), general.GetValueOrDefault("PresetShortcutPaths"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private void Queue(bool inventory)
    {
        if (inventory) Interlocked.Exchange(ref dirty, 2);
        else Interlocked.CompareExchange(ref dirty, 1, 0);
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref queued, 0);
            if (disposed) return;
            timer.Stop();
            timer.Start();
        });
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        foreach (var watch in watchers.Values) watch.Dispose();
        watchers.Clear();
    }
}
