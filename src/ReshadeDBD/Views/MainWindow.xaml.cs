using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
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
    public int EffectCount => effects.Count;
    public string ConnectionText { get; private set; } = "Looking for Dead by Daylight...";
    private HashSet<string> effects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string[]> required = new(StringComparer.OrdinalIgnoreCase);
    private readonly TrayIcon tray;
    private readonly WindowPreferences preferences;
    private readonly PreviewController viewer;
    private readonly SemaphoreSlim updateCheck = new(1, 1);
    private bool exiting;
    private int detection;
    private GlobalShortcut? shortcut;
    private QuickSelectorWindow? selector;
    public string? ShortcutStatus { get; private set; }

    public MainWindow(SettingsStore settings, PresetLibrary library)
    {
        Settings = settings;
        Library = library;
        InitializeComponent();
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
        tray = new TrayIcon(ShowLibraryWindow, () => OpenSelector(), () => { ShowLibraryWindow(); OpenSettings(); }, Exit);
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

    public async Task CheckGameAsync(string? manual = null)
    {
        var request = ++detection;
        try
        {
            var saved = Settings.Current.GameFolder;
            var result = await Task.Run(() =>
            {
                var game = manual == null ? GameLocator.Discover(saved) : GameInstallation.FromFolder(manual);
                var runtime = game?.Configured == true ? new ReShadeInstallation(game) : null;
                return (game, runtime, installed: runtime?.InstalledEffects() ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            });
            if (request != detection)
                return;
            if (manual != null && result.game == null)
            {
                Report("Choose the Dead by Daylight folder containing DeadByDaylight and its Binaries folder.");
                return;
            }
            Game = result.game;
            Integration = result.runtime;
            effects = result.installed;
            if (Game != null)
                Settings.Change(s => s with { GameFolder = Game.Root });
            ConnectionText = Game == null ? "Game not found. Choose an installation." : Game.Configured ? $"{Game.Store}   /   ReShade {Game.Version}" : $"{Game.Store}   /   ReShade setup required";
        }
        catch (Exception ex)
        {
            if (request != detection) return;
            ConnectionText = ex.Message;
        }
        LibraryPage.RefreshStatus();
        SettingsPage.Refresh();
    }
    public string[] MissingEffects(Preset preset)
    {
        if (!required.TryGetValue(preset.FilePath, out var names))
            required[preset.FilePath] = names = ReShadeInstallation.RequiredEffects(preset.FilePath);
        return names.Where(n => !effects.Contains(n)).ToArray();
    }
    public void Apply(Preset preset)
    {
        if (Integration == null)
            return;
        if (MessageBox.Show(this, $"Always start Dead by Daylight with {preset.Name}? You can switch presets during play. ReShade will keep this startup default.", "Change startup preset", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        Guard(() =>
        {
            Integration.SetStartupDefault(preset, Library.Active, Settings.Root);
            Integration = new ReShadeInstallation(Game!);
            ConnectionText = $"Startup preset: {preset.Name}";
            LibraryPage.RefreshStatus();
            SettingsPage.Refresh();
        });
    }

    public void OpenSelector(bool position = false, ModifierKeys opener = ModifierKeys.None)
    {
        if (exiting) return;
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
        }
        catch (Exception ex) { RestoreShortcut(); ShortcutStatus = ex.Message; }
    }

    public void SetSelectorStatus(string text, bool notify = false)
    {
        ConnectionText = text;
        LibraryPage.RefreshStatus();
        if (notify) tray.Notify(text);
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
    public void Report(string message) => MessageBox.Show(this, message, "ReshadeDBD", MessageBoxButton.OK, MessageBoxImage.Information);
    public void Zoom(int delta) => preferences.Zoom(delta);
    private void ViewportChanged(object sender, SizeChangedEventArgs e) => FitWorkspace();
    private void FitWorkspace()
    {
        if (Viewport.ActualWidth <= 0 || Workspace == null)
            return;
        Workspace.Width = Math.Max(Workspace.MinWidth, Math.Floor(Viewport.ActualWidth / UiScale.ScaleX));
        Workspace.Height = Math.Max(Workspace.MinHeight, Math.Floor(Viewport.ActualHeight / UiScale.ScaleY));
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        preferences.Save();
        _ = viewer.CloseAsync();
        if (!exiting)
        {
            e.Cancel = true;
            Hide();
        }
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
        tray.Dispose();
        base.OnClosed(e);
    }
}
