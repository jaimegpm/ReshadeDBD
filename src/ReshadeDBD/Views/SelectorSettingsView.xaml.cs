using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReshadeDBD.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class SelectorSettingsView : UserControl
{
    private MainWindow? shell;
    private bool syncing, recording, connected;

    public SelectorSettingsView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (!IsVisible) EndCapture(); };
    }

    public void ShowOptions(MainWindow window)
    {
        shell = window;
        syncing = true;
        var options = window.Settings.Current.Selector;
        MapMode.IsChecked = options.Mode == SearchMode.Map;
        FileMode.IsChecked = options.Mode == SearchMode.Preset;
        Photos.IsChecked = options.Thumbnails;
        if (!recording)
        {
            Record.Content = Keys(options.Shortcut);
            ShortcutRow.Description = window.ShortcutStatus ?? (options.Shortcut.VirtualKey == 0
                ? "No shortcut is set. Open the selector from the tray menu, or click to record one."
                : options.Shortcut is { IsMouse: false, Modifiers: ModifierKeys.None }
                    ? "This key opens the selector anywhere in Windows. You can still type it in the search bar."
                    : "Opens the selector anywhere in Windows, including during a match. Click it to record another.");
        }
        ClearButton.Visibility = options.Shortcut.VirtualKey == 0 ? Visibility.Collapsed : Visibility.Visible;
        connected = false;
        try
        {
            if (window.Game?.Configured == true)
                connected = new LiveBindings(window.Game, window.Settings.Root).Read().Length == 2;
            ConnectionRow.Header = connected ? "Connected to ReShade" : "Not connected to ReShade";
        }
        catch (Exception ex) { ConnectionRow.Header = ex.Message; }
        ConnectButton.IsEnabled = window.Game?.Configured == true;
        ConnectButton.Content = connected ? "Disconnect" : "Connect";
        ConnectButton.Style = (Style)FindResource(connected ? typeof(Button) : "Primary");
        syncing = false;
    }

    // The shortcut drawn as keys, so it reads the way it is pressed.
    private UIElement Keys(SelectorShortcut shortcut)
    {
        if (shortcut.VirtualKey == 0) return new TextBlock { Text = "Record a shortcut", Foreground = (Brush)FindResource("Muted") };
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        var parts = shortcut.Label.Split(" + ");
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) keys.Children.Add(new TextBlock { Text = "+", Foreground = (Brush)FindResource("Subtle"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (shortcut.IsMouse && i == parts.Length - 1)
                label.Children.Add(new Icon { Data = (Geometry)FindResource("IconMouse"), Size = 13, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = parts[i], FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            keys.Children.Add(new Border { Style = (Style)FindResource("KeyCap"), Child = label });
        }
        return keys;
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (syncing || shell == null) return;
        var mode = MapMode.IsChecked == true ? SearchMode.Map : SearchMode.Preset;
        shell.Settings.Change(s => s with { Selector = s.Selector with { Mode = mode } });
    }
    private void PhotosChanged(object sender, RoutedEventArgs e)
    {
        if (!syncing && shell != null)
            shell.Settings.Change(s => s with { Selector = s.Selector with { Thumbnails = Photos.IsChecked == true } });
    }
    private void Open(object sender, RoutedEventArgs e) => shell?.OpenSelector();
    private void Position(object sender, RoutedEventArgs e) => shell?.OpenSelector(true);
    private void ResetPosition(object sender, RoutedEventArgs e) =>
        shell?.Settings.Change(s => s with { Selector = s.Selector with { Position = null } });

    private void Connect(object sender, RoutedEventArgs e)
    {
        if (shell?.Game == null) return;
        shell.Guard(() =>
        {
            var bindings = new LiveBindings(shell.Game, shell.Settings.Root);
            if (connected) bindings.Disconnect();
            else
            {
                var seed = new SelectorIndex(shell.Library, shell.Library.Active).Fallback ?? throw new InvalidOperationException("Import a pack with at least one preset.");
                bindings.Connect(seed, shell.Settings.Current.Selector.Shortcut.VirtualKey);
            }
            ShowOptions(shell);
        });
    }

    private void RecordClick(object sender, RoutedEventArgs e)
    {
        if (shell == null) return;
        recording = true;
        shell.SuspendShortcut();
        Record.Content = new TextBlock { Text = "Press a shortcut", Foreground = (Brush)FindResource("AccentText"), FontWeight = FontWeights.SemiBold };
        Record.BorderBrush = (Brush)FindResource("Accent");
        ShortcutRow.Description = "Press a key combination or middle click. Escape cancels.";
        Record.Focus();
    }

    private void EndCapture()
    {
        if (!recording || shell == null) return;
        recording = false;
        Record.ClearValue(BorderBrushProperty);
        shell.RestoreShortcut();
        ShowOptions(shell);
    }

    private void RecordingEnded(object sender, KeyboardFocusChangedEventArgs e) => EndCapture();

    private void RecordKey(object sender, KeyEventArgs e)
    {
        if (!recording) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { EndCapture(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        SaveShortcut(new(KeyInterop.VirtualKeyFromKey(key), Keyboard.Modifiers));
    }

    private void RecordMouse(object sender, MouseButtonEventArgs e)
    {
        if (!recording || e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        SaveShortcut(new(4, Keyboard.Modifiers));
    }
    private void Clear(object sender, RoutedEventArgs e) => SaveShortcut(new(0));

    private void SaveShortcut(SelectorShortcut shortcut)
    {
        if (shell == null) return;
        recording = false;
        Record.ClearValue(BorderBrushProperty);
        shell.ChangeShortcut(shortcut);
        ShowOptions(shell);
    }
}
