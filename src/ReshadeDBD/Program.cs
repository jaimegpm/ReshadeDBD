using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Preview;
using ReshadeDBD.Storage;
using ReshadeDBD.Views;
using ReshadeDBD.Windows;
using Velopack;

namespace ReshadeDBD;

internal static class Program
{
    public static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets");
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--market-maps", _] or ["--market-render", _, _])
            return MarketRender.Run(args);
        try
        {
            if (args is ["--exit"])
            {
                Signal(@"Local\ReshadeDBD.Exit");
                return 0;
            }
            bool preview = args is ["--preview", _, _, _, _, _, _];
            bool tray = args is [StartupRegistration.TrayArgument];
            if (!preview)
            {
                if (args.Length == 0 && Signal(@"Local\ReshadeDBD.Activate")) return 0;
                VelopackApp.Build().SetAutoApplyOnStartup(false)
                    .OnAfterUpdateFastCallback(_ => InstalledPacks.PreserveDuringSetup(false))
                    .OnAfterInstallFastCallback(_ => InstalledPacks.PreserveDuringSetup(true))
                    .OnBeforeUninstallFastCallback(_ => StartupRegistration.Set(false)).Run();
            }
            return Run(args, preview, tray);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(SettingsStore.DefaultRoot);
            File.WriteAllText(Path.Combine(SettingsStore.DefaultRoot, "startup-error.txt"), ex.ToString());
            MessageBox.Show(ex.Message, "ReshadeDBD", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }

    private static bool Signal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var signal)) return false;
        using (signal) return signal.Set();
    }

    private static int Run(string[] args, bool preview, bool tray)
    {
        using var mutex = preview ? null : new Mutex(false, @"Local\ReshadeDBD.Library");
        using var activation = preview ? null : new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ReshadeDBD.Activate", out _);
        try
        {
            if (mutex != null && !mutex.WaitOne(0))
            {
                // A sign-in start leaves a running copy as it is; any other start brings its window forward.
                if (!tray) activation!.Set();
                return 0;
            }
        }
        catch (AbandonedMutexException) { }
        var app = new Application { ShutdownMode = preview ? ShutdownMode.OnMainWindowClose : ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ReshadeDBD;component/Theme/Premium.xaml", UriKind.Relative) });
        EventManager.RegisterClassHandler(typeof(TextBox), ContextMenuService.ContextMenuOpeningEvent, new ContextMenuEventHandler(TextMenu));
        var settings = new SettingsStore(SettingsStore.DefaultRoot);
        var library = new PresetLibrary(settings, Assets);
        if (preview)
        {
            var game = GameInstallation.FromFolder(args[4]) ?? throw new InvalidDataException("The selected game installation is unavailable.");
            if (!game.Configured)
                throw new InvalidDataException(ReShadeCompatibility.Describe(game.State));
            var pack = library.Packs.Single(p => p.Id == args[1]);
            using var close = EventWaitHandle.OpenExisting(args[6]);
            using var parent = Process.GetProcessById(int.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture));
            var previewWindow = new PreviewWindow(game, library, pack, args[2], args[3], settings);
            using var parentExit = new CancellationTokenSource();
            _ = parent.WaitForExitAsync(parentExit.Token).ContinueWith(
                _ => app.Dispatcher.BeginInvoke(previewWindow.Close), CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            var stop = ThreadPool.RegisterWaitForSingleObject(close, (_, _) => app.Dispatcher.BeginInvoke(previewWindow.Close), null, Timeout.Infinite, true);
            try
            {
                return app.Run(previewWindow);
            }
            finally { parentExit.Cancel(); stop.Unregister(null); }
        }
        var window = new MainWindow(settings, library);
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ReshadeDBD.Exit");
        var shutdown = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => app.Dispatcher.BeginInvoke(window.Exit), null, Timeout.Infinite, true);
        var wait = ThreadPool.RegisterWaitForSingleObject(activation!, (_, _) => app.Dispatcher.BeginInvoke(window.ShowLibraryWindow), null, Timeout.Infinite, false);
        try
        {
            if (!tray) return app.Run(window);
            window.StartHidden();
            return app.Run();
        }
        finally { wait.Unregister(null); shutdown.Unregister(null); mutex!.ReleaseMutex(); }
    }

    private static void TextMenu(object sender, ContextMenuEventArgs e)
    {
        var text = (TextBox)sender;
        var menu = new ContextMenu();
        var commands = new[]
        {
            ("Cut", ApplicationCommands.Cut),
            ("Copy", ApplicationCommands.Copy),
            ("Paste", ApplicationCommands.Paste),
            ("Select all", ApplicationCommands.SelectAll)
        };
        foreach (var (label, command) in commands)
            menu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = text });
        text.ContextMenu = menu;
    }
}
