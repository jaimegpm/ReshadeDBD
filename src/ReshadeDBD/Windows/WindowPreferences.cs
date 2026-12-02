using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Windows;

internal sealed class WindowPreferences
{
    private readonly Window window;
    private readonly SettingsStore settings;
    private readonly bool preview;
    private readonly Action<int> applyZoom;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool ready;
    public bool SuspendPlacement { get; set; }

    public WindowPreferences(Window window, SettingsStore settings, bool preview, Action<int> applyZoom)
    {
        this.window = window;
        this.settings = settings;
        this.preview = preview;
        this.applyZoom = applyZoom;
        // Loaded can arrive before SourceInitialized, so nothing is saved until the stored placement is back on the window.
        window.SourceInitialized += (_, _) =>
        {
            WindowPlacement.Restore(window, SavedPlacement(settings.Current));
            ready = true;
            Save();
        };
        window.Loaded += (_, _) => { ApplyScale(); Save(); };
        window.Activated += (_, _) => { settings.Reload(); ApplyScale(); };
        window.Deactivated += (_, _) => Save();
        window.LocationChanged += (_, _) => Schedule();
        window.SizeChanged += (_, _) => Schedule();
        window.StateChanged += (_, _) => Schedule();
        window.Closed += (_, _) => timer.Stop();
        window.PreviewKeyDown += OnKey;
        window.PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                return;
            Zoom(e.Delta > 0 ? 10 : -10);
            e.Handled = true;
        };
        timer.Tick += (_, _) => Save();
        ApplyScale();
    }

    public void Zoom(int change)
    {
        settings.Change(s => s with { Zoom = change == 0 ? 100 : Math.Clamp(s.Zoom + change, 75, 175) });
        ApplyScale();
    }

    public void Save()
    {
        timer.Stop();
        if (!ready || !window.IsVisible || SuspendPlacement || window.WindowState == WindowState.Minimized)
            return;
        settings.Change(s =>
        {
            var bounds = WindowPlacement.Capture(window, SavedPlacement(s));
            return preview ? s with
            {
                PreviewWindow = bounds
            } : s with
            {
                Window = bounds
            };
        });
    }

    private void ApplyScale() => applyZoom(settings.Current.Zoom);

    private Placement? SavedPlacement(Preferences state) => preview ? state.PreviewWindow : state.Window;

    private void Schedule()
    {
        if (!ready || SuspendPlacement || !window.IsVisible)
            return;
        timer.Stop();
        timer.Start();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            return;
        switch (e.Key)
        {
            case Key.OemPlus:
            case Key.Add:
                Zoom(10);
                break;
            case Key.OemMinus:
            case Key.Subtract:
                Zoom(-10);
                break;
            case Key.D0:
            case Key.NumPad0:
                Zoom(0);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
