using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using ReshadeDBD.Controls;
using ReshadeDBD.Selector;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Preview;
using ReshadeDBD.Storage;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class MainWindow : Window
{
    public SettingsStore Settings { get; }
    public PresetLibrary Library { get; }
    public GameInstallation? Game { get; private set; }
    public ReShadeInstallation? Integration { get; private set; }
    public string UpdateStatus { get; private set; } = "Checking for updates...";
    public EffectAudit Audit { get; private set; } = new();
    public event Action? AuditUpdated;
    public string? DetectionError { get; private set; }
    private readonly SemaphoreSlim auditGate = new(1, 1);
    private readonly EffectFileMonitor monitor;
    private readonly HashSet<string> changedPresets = new(StringComparer.OrdinalIgnoreCase);
    private bool fullAudit;
    private string? pendingFolder;
    private readonly TrayIcon tray;
    private readonly WindowPreferences preferences;
    private readonly PreviewController viewer;
    private readonly SemaphoreSlim updateCheck = new(1, 1);
    private bool exiting;
    private bool switching;
    private int detection;
    private GlobalShortcut? shortcut;
    private QuickSelectorWindow? selector;
    public string? ShortcutStatus { get; private set; }

    public MainWindow(SettingsStore settings, PresetLibrary library)
    {
        Settings = settings;
        Library = library;
        InitializeComponent();
        monitor = new EffectFileMonitor(Dispatcher, changed => _ = CheckGameAsync(changed: changed));
        LibraryPage.Connect(this);
        viewer = new PreviewController(settings.Root);
        preferences = new WindowPreferences(this, settings, false, percent =>
        {
            UiScale.ScaleX = UiScale.ScaleY = percent / 100d;
            FitWorkspace();
            SettingsPage.Refresh();
        });
        Guide.Finished += () => settings.Change(s => s with { GuideSeen = true });
        SourceInitialized += (_, _) =>
        {
            shortcut = new GlobalShortcut((HwndSource)PresentationSource.FromVisual(this)!, () => OpenSelector(false, Settings.Current.Selector.Shortcut.Modifiers));
            RestoreShortcut();
        };
        tray = new TrayIcon(ShowLibraryWindow, () => OpenSelector(), () => Settings.Current.Selector.Shortcut.ShortLabel, Exit);
        Application.Current.SessionEnding += (_, _) => { exiting = true; preferences.Save(); _ = viewer.CloseAsync(); };
        Loaded += async (_, _) =>
        {
            await Task.Run(() => PreviewSessions.CleanInactive(settings.Root));
            await CheckGameAsync();
            if (!settings.Current.GuideSeen && IsVisible)
                ShowGuide();
            await CheckUpdates();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Guide.IsVisible && e.Key == Key.Escape)
            {
                Guide.End();
                e.Handled = true;
            }
        };
    }

    public async Task CheckUpdates()
    {
        await updateCheck.WaitAsync();
        try
        {
            UpdateStatus = await ReleaseUpdates.CheckAsync(Settings);
        }
        catch (Exception)
        {
            UpdateStatus = "The update channel is currently unavailable.";
        }
        finally { updateCheck.Release(); }
        SettingsPage.Refresh();
    }

    public async Task CheckGameAsync(string? manual = null, string[]? changed = null)
    {
        if (manual != null) pendingFolder = manual;
        if (changed == null) fullAudit = true;
        else changedPresets.UnionWith(changed);
        var request = ++detection;
        await auditGate.WaitAsync();
        try
        {
            if (request != detection || exiting) return;
            var saved = Settings.Current.GameFolder;
            var packs = Library.Packs.ToArray();
            manual = pendingFolder;
            var previous = fullAudit ? new EffectAudit() : Audit;
            var edited = changedPresets.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var result = await Task.Run(() =>
            {
                var game = manual == null ? GameLocator.Discover(saved) : GameInstallation.FromFolder(manual);
                var runtime = game?.Runtime != null && File.Exists(game.Config) ? new ReShadeInstallation(game) : null;
                var catalog = Library.ReadCatalog(packs);
                return (game, runtime, catalog, audit: EffectAudit.Scan(catalog, runtime?.InstalledEffects(), previous, edited));
            });
            if (request != detection || exiting) return;
            pendingFolder = null;
            if (manual != null && result.game == null)
            {
                Report("Choose the Dead by Daylight installation folder or its shipping executable.");
                return;
            }
            Game = result.game;
            Integration = result.runtime;
            Audit = result.audit;
            fullAudit = false;
            changedPresets.Clear();
            Library.UseCatalog(result.catalog);
            if (Game != null && Game.Root != Settings.Current.GameFolder)
                Settings.Change(s => s with { GameFolder = Game.Root });
            DetectionError = null;
            monitor.Observe(Library.ManagedRoot, Game, Integration);
            LibraryPage.CatalogChanged();
            AuditUpdated?.Invoke();
        }
        catch (Exception ex)
        {
            if (request != detection || exiting) return;
            DetectionError = ex.Message;
        }
        finally { auditGate.Release(); }
        LibraryPage.RefreshStatus();
        SettingsPage.Refresh();
    }

    public void ReviewEffects(bool pack)
    {
        if (!pack && LibraryPage.Selected == null) return;
        new EffectDetailsWindow(this, Library.Active, pack ? null : LibraryPage.Selected).ShowDialog();
    }

    public async Task SwitchPresetAsync(Preset preset, nint previous, ModifierKeys opener, Action? dismiss = null)
    {
        if (switching) throw new InvalidOperationException("A preset change is already in progress.");
        switching = true;
        try
        {
            var game = Game ?? throw new InvalidOperationException("Choose your game in Settings first.");
            var target = ForegroundWindow.FindGame(game, previous);
            if (target == 0) throw new InvalidOperationException("Open Dead by Daylight to apply this preset. You can preview it here while the game is closed.");
            if (!game.Configured) throw new InvalidOperationException(ReShadeCompatibility.Describe(game.State));
            var slots = new LiveBindings(game, Settings.Root).Read();
            if (slots.Length == 0) throw new InvalidOperationException("Connect ReShade under Settings > Quick selector before playing.");
            if (!ForegroundWindow.Activate(target)) throw new InvalidOperationException("Windows could not focus the game. Focus it and try again.");
            dismiss?.Invoke();
            HideToTray();
            await LivePresetSwitch.ApplyAsync(game, preset, slots, target, opener);
            ForegroundWindow.FinishGameActivation(target, game);
            var missing = Audit.For(preset).Missing.Length;
            Announce(Severity.Success, preset.Name + " applied", missing == 0 ? "" : $"{missing} effect {(missing == 1 ? "file is" : "files are")} missing, the others are active.");
        }
        finally { switching = false; }
    }

    public void SetStartupDefault(Preset preset)
    {
        if (Game?.Configured != true || Integration == null)
            return;
        if (!Dialog.Confirm(this, "Use at game launch", $"Start Dead by Daylight with {preset.Name}? You can still switch presets during play, and ReShade keeps this choice for every launch.", "Use preset"))
            return;
        Guard(() =>
        {
            Integration.SetStartupDefault(preset, Library.Active, Settings.Root);
            Integration = new ReShadeInstallation(Game!);
            LibraryPage.CatalogChanged();
            Announce(Severity.Success, preset.Name + " will load when the game starts");
            SettingsPage.Refresh();
        });
    }

    public void OpenSelector(bool position = false, ModifierKeys opener = ModifierKeys.None)
    {
        if (exiting || switching) return;
        Guard(() =>
        {
            selector ??= new QuickSelectorWindow(this);
            selector.Open(position, opener);
        });
    }

    public void SuspendShortcut() => shortcut?.Bind(new SelectorShortcut(0));

    public void RestoreShortcut()
    {
        ShortcutStatus = shortcut?.Bind(Settings.Current.Selector.Shortcut) == false
            ? "Windows could not register this shortcut. Choose another or use the tray menu." : null;
    }

    public void ChangeShortcut(SelectorShortcut choice)
    {
        try
        {
            if (Game?.Configured == true && new LiveBindings(Game, Settings.Root).Read().Any(s => s.Key == choice.VirtualKey))
                throw new InvalidOperationException("That function key is assigned to ReShade. Choose a different shortcut.");
            if (shortcut?.Bind(choice) != true) throw new InvalidOperationException("That shortcut is already in use.");
            Settings.Change(s => s with { Selector = s.Selector with { Shortcut = choice } });
            ShortcutStatus = null;
            LibraryPage.ShortcutChanged();
        }
        catch (Exception ex) { RestoreShortcut(); ShortcutStatus = ex.Message; }
    }

    // Shows a message on the visible page. Problems also reach the notification area while the window is hidden.
    public void Announce(Severity severity, string title, string message = "")
    {
        if (!IsVisible && severity >= Severity.Warning) tray.Notify(message.Length == 0 ? title : title + " " + message);
        if (SettingsPage.IsVisible) SettingsPage.Show(severity, title, message);
        else LibraryPage.Show(severity, title, message);
    }

    public void LaunchGame() => Guard(() => GameLauncher.Launch(Game ?? throw new InvalidOperationException("Choose your game installation first.")));

    public async void OpenPreview(Preset preset, Realm realm)
    {
        if (Game?.Configured != true)
            return;
        try
        {
            await viewer.OpenAsync(Game, Library.Active, preset, realm, () => !exiting && IsVisible);
        }
        catch (Exception ex) { if (!exiting) Report(ex.Message); }
    }

    public void OpenSettings(int section = 0)
    {
        if (Guide.IsVisible)
            Guide.End();
        LibraryPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Visible;
        SettingsPage.Open(this, section);
    }
    public void OpenLibrary()
    {
        if (SettingsPage.IsVisible) LibraryPage.CatalogChanged();
        SettingsPage.Visibility = Visibility.Collapsed;
        LibraryPage.Visibility = Visibility.Visible;
    }
    public void ShowLibraryWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        OpenLibrary();
    }
    public void ShowGuide()
    {
        OpenLibrary();
        Guide.Start(LibraryPage.TourTargets);
    }
    public void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) { Report(ex.Message); }
    }
    public void Report(string message) => Announce(Severity.Warning, message);
    public void Zoom(int delta) => preferences.Zoom(delta);
    private void ViewportChanged(object sender, SizeChangedEventArgs e) => FitWorkspace();
    // The workspace fills the window at the chosen scale. Scroll bars appear only below its minimum size,
    // and the room they take is subtracted first so they never keep each other visible.
    private void FitWorkspace()
    {
        if (Viewport.ActualWidth <= 0 || Workspace == null)
            return;
        var scale = UiScale.ScaleX;
        var bar = (double)FindResource(SystemParameters.VerticalScrollBarWidthKey);
        var tall = Viewport.ActualHeight / scale < Workspace.MinHeight;
        var wide = (Viewport.ActualWidth - (tall ? bar : 0)) / scale < Workspace.MinWidth;
        tall = (Viewport.ActualHeight - (wide ? bar : 0)) / scale < Workspace.MinHeight;
        Viewport.VerticalScrollBarVisibility = tall ? ScrollBarVisibility.Visible : ScrollBarVisibility.Disabled;
        Viewport.HorizontalScrollBarVisibility = wide ? ScrollBarVisibility.Visible : ScrollBarVisibility.Disabled;
        Workspace.Width = Math.Max(Workspace.MinWidth, Math.Floor((Viewport.ActualWidth - (tall ? bar : 0)) / scale));
        Workspace.Height = Math.Max(Workspace.MinHeight, Math.Floor((Viewport.ActualHeight - (wide ? bar : 0)) / scale));
    }
    public void HideToTray()
    {
        if (!IsVisible) return;
        preferences.Save();
        _ = viewer.CloseAsync();
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!exiting)
        {
            e.Cancel = true;
            HideToTray();
        }
        else preferences.Save();
        base.OnClosing(e);
    }

    internal async void Exit()
    {
        if (exiting)
            return;
        exiting = true;
        selector?.Close();
        shortcut?.Dispose();
        await viewer.CloseAsync();
        Close();
        Application.Current.Shutdown();
    }

    protected override void OnClosed(EventArgs e)
    {
        monitor.Dispose();
        tray.Dispose();
        base.OnClosed(e);
    }
}
