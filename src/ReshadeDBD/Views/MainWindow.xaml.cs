using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ReshadeDBD.Controls;
using ReshadeDBD.Detection;
using ReshadeDBD.Selector;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Market;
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
    public ReleaseUpdates Updates { get; }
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
    private readonly SettingsView settingsView = new();
    private SelectorSettingsView? selectorSettings;
    private readonly DetectionSettingsView detectionView = new();
    private readonly DispatcherTimer updateTimer = new(DispatcherPriority.Background) { Interval = ReleaseUpdates.Interval };
    private bool exiting;
    private bool offering;
    private string? offeredUpdate;
    private bool switching;
    private readonly SemaphoreSlim switchGate = new(1, 1);
    private RawShortcuts? raw;
    internal MapDetection? Detector { get; private set; }
    private int detection;
    private readonly Dictionary<ShortcutKind, GlobalShortcut> shortcuts = [];
    private readonly Dictionary<ShortcutKind, string?> shortcutStatus = [];
    private QuickSelectorWindow? selector;
    private PresetConfirmation? confirmation;
    private Task? startup;

    public MainWindow(SettingsStore settings, PresetLibrary library, ReleaseUpdates? updates = null)
    {
        Settings = settings;
        Library = library;
        Updates = updates ?? ReleaseUpdates.ForInstallation();
        InitializeComponent();
        Updates.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ReleaseUpdates.State)) OfferUpdate(); };
        updateTimer.Tick += (_, _) => _ = Updates.CheckAsync();
        monitor = new EffectFileMonitor(Dispatcher, changed => _ = CheckGameAsync(changed: changed));
        var recovered = MarketInstaller.Recover(settings, library);
        LibraryPage.Connect(this);
        if (!recovered) LibraryPage.Show(Severity.Warning, "An unfinished Market install will be checked again when you open Market.");
        viewer = new PreviewController(settings.Root);
        preferences = new WindowPreferences(this, settings, false, percent =>
        {
            UiScale.ScaleX = UiScale.ScaleY = percent / 100d;
            FitWorkspace();
            settingsView.Refresh();
        });
        Guide.Finished += () => settings.Change(s => s with { GuideSeen = true });
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            raw = new RawShortcuts(source);
            Detector = new MapDetection(raw, Dispatcher, ApplyDetectedAsync, () => detectionView.ShowOptions(this));
            shortcuts[ShortcutKind.Selector] = new GlobalShortcut(source, raw, 0x52D, () => OpenSelector(false, Settings.Current.Selector.Shortcut.Modifiers));
            shortcuts[ShortcutKind.Default] = new GlobalShortcut(source, raw, 0x560, ApplyDefault);
            RestoreShortcuts();
        };
        tray = new TrayIcon(ShowLibraryWindow, () => OpenSelector(), () => Settings.Current.Selector.Shortcut.ShortLabel, Exit);
        Application.Current.SessionEnding += (_, _) => { exiting = true; preferences.Save(); _ = viewer.CloseAsync(); };
        Loaded += async (_, _) =>
        {
            await StartAsync();
            if (!settings.Current.GuideSeen && IsVisible)
                ShowGuide();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Guide.IsVisible && !Modal.IsOpen && e.Key == Key.Escape)
            {
                Guide.End();
                e.Handled = true;
            }
        };
    }

    // Starts in the notification area: the window exists for the shortcuts but stays hidden until it is opened.
    public void StartHidden()
    {
        new WindowInteropHelper(this).EnsureHandle();
        // The dispatcher runs the startup so everything it awaits returns to this thread.
        Dispatcher.BeginInvoke(() => _ = StartAsync());
    }

    // Detection, cleanup and the update check run once, whether the window opens or the app starts in the tray.
    private Task StartAsync() => startup ??= StartupAsync();

    private async Task StartupAsync()
    {
        updateTimer.Start();
        _ = Updates.CheckAsync();
        await Task.Run(() => PreviewSessions.CleanInactive(Settings.Root));
        Guard(StartupRegistration.Refresh);
        await CheckGameAsync();
    }

    // Offers each release once per run, in a card that waits inside the hidden window until it is opened.
    private async void OfferUpdate()
    {
        if (offering || exiting || Updates.State is not { HasDownload: true, Version: { } version } state || version == offeredUpdate) return;
        offering = true;
        offeredUpdate = version;
        try
        {
            if (state.Phase == UpdatePhase.Ready || await Dialog.OfferUpdateAsync(this, version)) await HandleUpdateAsync();
        }
        finally
        {
            offering = false;
            offeredUpdate = Updates.State.Version ?? offeredUpdate;
        }
    }

    internal async Task HandleUpdateAsync()
    {
        if (exiting || Updates.State.IsBusy) return;
        if (Updates.State.Phase == UpdatePhase.Idle)
        {
            await Updates.CheckManuallyAsync();
            return;
        }
        if (Updates.State.Phase == UpdatePhase.Available)
        {
            await Updates.DownloadAsync();
            if (exiting) return;
            if (Updates.State.Phase != UpdatePhase.Ready)
            {
                Report(Updates.State.Description);
                return;
            }
        }
        // The install question takes the place of a panel the request came from.
        Modal.ClosePanel();
        if (await Dialog.FinishUpdateAsync(this, Updates.State.Version!) is bool reopen && !exiting)
            Guard(() => { Updates.Apply(reopen); Exit(); });
    }

    public async Task CheckGameAsync(string? manual = null, string[]? changed = null)
    {
        if (manual != null) pendingFolder = manual;
        if (changed == null)
        {
            monitor.BeginFullScan();
            fullAudit = true;
        }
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
            RefreshMapDetection();
            AuditUpdated?.Invoke();
        }
        catch (Exception ex)
        {
            if (request != detection || exiting) return;
            DetectionError = ex.Message;
        }
        finally { auditGate.Release(); }
        LibraryPage.RefreshStatus();
        settingsView.Refresh();
        if (selectorSettings?.IsVisible == true) selectorSettings.ShowOptions(this);
        detectionView.ShowOptions(this);
    }

    // Reviews the effect files of one preset, or of the whole active pack.
    public void ReviewEffects(Preset? preset) => new EffectDetailsWindow(this, Library.Active, preset).ShowDialog();

    public bool IsStartupPreset(Preset preset) => Integration?.IsStartupDefault(preset, Library.Active, Settings.Root) == true;

    internal async Task SwitchPresetAsync(PresetSelection selection, nint previous, ModifierKeys opener, Action? dismiss = null)
    {
        if (switching) throw new InvalidOperationException("A preset change is already in progress.");
        Detector?.ManualOverride();
        switching = true;
        await switchGate.WaitAsync();
        try
        {
            var game = Game ?? throw new InvalidOperationException("Choose your game in Settings first.");
            var target = ForegroundWindow.FindGame(game, previous);
            if (target == 0) throw new InvalidOperationException("Open Dead by Daylight to apply this preset. You can preview it here while the game is closed.");
            if (!game.Configured) throw new InvalidOperationException(ReShadeCompatibility.Describe(game.State));
            var slots = new LiveBindings(game, Settings.Root).Read();
            if (slots.Length == 0) throw new InvalidOperationException("Open Quick selector under Tools and connect ReShade before playing.");
            if (!ForegroundWindow.Activate(target)) throw new InvalidOperationException("Windows could not focus the game. Focus it and try again.");
            dismiss?.Invoke();
            HideToTray();
            var preset = selection.Preset;
            await LivePresetSwitch.ApplyAsync(game, preset, slots, target, opener);
            ForegroundWindow.FinishGameActivation(target, game);
            ShowConfirmation(target, selection, Settings.Current.ShowManualConfirmation);
            var missing = Audit.For(preset).Missing.Length;
            Announce(Severity.Success, preset.Name + " applied", missing == 0 ? "" : $"{missing} effect {(missing == 1 ? "file is" : "files are")} missing, the others are active.");
        }
        finally { switching = false; switchGate.Release(); }
    }

    internal void RefreshMapDetection()
    {
        bool linked = false;
        if (Settings.Current.Detection.Enabled && Game?.Configured == true)
        {
            try { linked = new LiveBindings(Game, Settings.Root).Read().Length == 2; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException) { }
        }
        Detector?.Configure(Settings.Current.Detection, Game, linked);
    }

    private async Task<Preset?> ApplyDetectedAsync(DetectedMap map, nint target, CancellationToken token)
    {
        await switchGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            var game = Game ?? throw new InvalidOperationException("Choose your game in Settings first.");
            var pack = Library.Active;
            var index = new SelectorIndex(Library, pack);
            var preset = map.Resolve(index);
            if (preset == null) return null;
            var slots = new LiveBindings(game, Settings.Root).Read();
            var revision = Library.Revision;
            bool Current() => !exiting && !switching && Game == game && Settings.Current.Detection.Enabled &&
                Library.Active.Id == pack.Id && Library.Revision == revision && ForegroundWindow.GetForegroundWindow() == target;
            await LivePresetSwitch.ApplyAsync(game, preset, slots, target, ModifierKeys.None, token, Current);
            if (!token.IsCancellationRequested && Current())
                ShowConfirmation(target, new(preset, map.Title, preset == index.Fallback), Settings.Current.ShowAutomaticConfirmation);
            return preset;
        }
        finally { switchGate.Release(); }
    }

    private void ShowConfirmation(nint target, PresetSelection selection, bool enabled)
    {
        if (!enabled || exiting || ForegroundWindow.GetForegroundWindow() != target)
        {
            confirmation?.Dismiss();
            return;
        }
        confirmation ??= new PresetConfirmation();
        confirmation.ShowFor(target, selection, Settings.Current.Zoom);
    }

    public async Task SetStartupDefaultAsync(Preset preset)
    {
        if (Game?.Configured != true || Integration == null)
            return;
        var pack = Library.Active;
        if (!await Dialog.ConfirmAsync(this, "Use at game launch", $"Start Dead by Daylight with {preset.Name}? You can still switch presets during play, and ReShade keeps this choice for every launch.", "Use preset"))
            return;
        Guard(() =>
        {
            if (Game?.Configured != true || Integration == null) return;
            Integration.SetStartupDefault(preset, pack, Settings.Root);
            Integration = new ReShadeInstallation(Game);
            LibraryPage.CatalogChanged();
            Announce(Severity.Success, preset.Name + " will load when the game starts");
            settingsView.Refresh();
        });
    }

    public void OpenSelector(bool position = false, ModifierKeys opener = ModifierKeys.None)
    {
        if (exiting || switching) return;
        Guard(() =>
        {
            if (!position) Detector?.CancelPending();
            selector ??= new QuickSelectorWindow(this);
            selector.Open(position, opener);
        });
    }

    public SelectorShortcut ShortcutFor(ShortcutKind kind) =>
        kind switch
        {
            ShortcutKind.Selector => Settings.Current.Selector.Shortcut,
            ShortcutKind.Detection => Settings.Current.Detection.Shortcut,
            _ => Settings.Current.Selector.DefaultShortcut
        };

    public string? ShortcutStatus(ShortcutKind kind) => shortcutStatus.GetValueOrDefault(kind);

    // Releases the shortcuts while one is recorded, or only the bare keys while the search box needs them as letters.
    public bool SuspendShortcuts(bool bareKeysOnly = false)
    {
        var suspended = false;
        foreach (var (kind, shortcut) in shortcuts)
        {
            if (bareKeysOnly && ShortcutFor(kind) is not { IsMouse: false, VirtualKey: not 0, Modifiers: ModifierKeys.None }) continue;
            shortcut.Bind(new SelectorShortcut(0));
            suspended = true;
        }
        return suspended;
    }

    public void RestoreShortcuts()
    {
        foreach (var (kind, shortcut) in shortcuts)
            shortcutStatus[kind] = shortcut.Bind(ShortcutFor(kind)) ? null
                : "Windows could not register this shortcut. Choose another" + (kind == ShortcutKind.Selector ? " or use the tray menu." : ".");
    }

    public void ChangeShortcut(ShortcutKind kind, SelectorShortcut choice)
    {
        var previous = ShortcutFor(kind);
        try
        {
            if (choice.VirtualKey != 0)
            {
                if (kind == ShortcutKind.Default && choice.IsMouse)
                    throw new InvalidOperationException("Choose a keyboard shortcut for the pack default.");
                if (kind == ShortcutKind.Detection && choice.IsWheel)
                    throw new InvalidOperationException("Choose a key or button that can be held down.");
                if (Enum.GetValues<ShortcutKind>().Any(k => k != kind && ShortcutFor(k) == choice))
                    throw new InvalidOperationException("Another action already uses this shortcut.");
                if (Game?.Configured == true && new LiveBindings(Game, Settings.Root).Read().Any(s => s.Key == choice.VirtualKey))
                    throw new InvalidOperationException("That function key is assigned to ReShade. Choose a different shortcut.");
            }
            shortcutStatus.Remove(kind);
            SaveShortcut(kind, choice);
            RestoreShortcuts();
            if (ShortcutStatus(kind) != null)
            {
                SaveShortcut(kind, previous);
                throw new InvalidOperationException("Another app already uses that shortcut. Choose a different one.");
            }
            RefreshMapDetection();
        }
        catch (Exception ex)
        {
            RestoreShortcuts();
            shortcutStatus[kind] = ex.Message;
        }
    }

    private void SaveShortcut(ShortcutKind kind, SelectorShortcut value) => Settings.Change(s => kind switch
    {
        ShortcutKind.Detection => s with { Detection = s.Detection with { Shortcut = value } },
        ShortcutKind.Selector => s with { Selector = s.Selector with { Shortcut = value } },
        _ => s with { Selector = s.Selector with { DefaultShortcut = value } }
    });

    // Applies the active pack's default in the game without opening the selector.
    private async void ApplyDefault()
    {
        if (exiting || switching) return;
        try
        {
            var preset = new SelectorIndex(Library, Library.Active).Fallback ?? throw new InvalidOperationException("Import a pack with at least one preset.");
            await SwitchPresetAsync(new(preset, IsDefault: true), ForegroundWindow.GetForegroundWindow(), Settings.Current.Selector.DefaultShortcut.Modifiers);
        }
        catch (Exception ex) { Report(ex.Message); }
    }

    // Shows a message on the visible page. Problems also reach the notification area while the window is hidden.
    public void Announce(Severity severity, string title, string message = "")
    {
        if (!IsVisible && severity >= Severity.Warning) tray.Notify(message.Length == 0 ? title : title + " " + message);
        if (selectorSettings?.IsVisible == true) selectorSettings.Message.Show(severity, title, message);
        else if (settingsView.IsVisible) settingsView.Show(severity, title, message);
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

    public void OpenDetection()
    {
        detectionView.ShowOptions(this);
        ShowPanel(new("Map detection", detectionView) { Eyebrow = "BETA", Width = 640 });
    }

    internal void OpenSelectorSettings()
    {
        selectorSettings ??= new SelectorSettingsView();
        selectorSettings.Message.Close();
        selectorSettings.ShowOptions(this);
        ShowPanel(new("Quick selector", selectorSettings) { Width = 680 });
    }

    public void OpenSettings(int section = 0)
    {
        settingsView.Open(this, section);
        ShowPanel(new("Settings", settingsView) { Width = 900, Height = 640 });
    }

    internal void OpenMarket(string? target = null)
    {
        var market = new MarketView(this, target);
        ShowPanel(new("Market", market) { Width = 960, Height = 680, Focus = market.InitialFocus });
    }

    internal void OpenMarketPack(string id)
    {
        Guard(() => Library.Activate(id));
        Modal.ClosePanel();
        LibraryPage.CatalogChanged();
    }

    // Settings and map detection open as panels over the page, and one takes the place of the other.
    private async void ShowPanel(ModalCard panel)
    {
        Modal.ClosePanel();
        await Modal.ShowAsync(panel);
    }

    public void ShowLibraryWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }
    public void ShowGuide()
    {
        Modal.ClosePanel();
        Guide.Start(LibraryPage, Settings.Current.Selector.Shortcut);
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
    private void FrameChanged(object sender, SizeChangedEventArgs e) => Frame.Margin = WindowPlacement.MaximizedInset(this);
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
        updateTimer.Stop();
        Updates.Dispose();
        selector?.Close();
        Detector?.Dispose();
        foreach (var shortcut in shortcuts.Values) shortcut.Dispose();
        raw?.Dispose();
        await viewer.CloseAsync();
        Close();
        Application.Current.Shutdown();
    }

    protected override void OnClosed(EventArgs e)
    {
        confirmation?.Dismiss();
        updateTimer.Stop();
        Updates.Dispose();
        monitor.Dispose();
        tray.Dispose();
        base.OnClosed(e);
    }
}
