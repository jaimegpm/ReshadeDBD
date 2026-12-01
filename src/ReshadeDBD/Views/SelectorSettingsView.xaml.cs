using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        Mode.SelectedIndex = (int)options.Mode;
        Photos.IsChecked = options.Thumbnails;
        if (!recording)
        {
            Record.Content = options.Shortcut.Label;
            ShortcutHelp.Text = window.ShortcutStatus ?? (options.Shortcut is { IsMouse: false, VirtualKey: > 0, Modifiers: ModifierKeys.None }
                ? "This key opens the selector across Windows. You can type it normally in the search bar."
                : "Choose a keyboard shortcut or middle click. The tray menu also opens the selector.");
        }
        connected = false;
        try
        {
            if (window.Game?.Configured == true)
                connected = new LiveBindings(window.Game, window.Settings.Root).Read().Length == 2;
            Connection.Text = connected ? "ReShade shortcuts are connected." : "ReShade shortcuts are not connected.";
        }
        catch (Exception ex) { Connection.Text = ex.Message; }
        ConnectButton.IsEnabled = window.Game?.Configured == true;
        ConnectButton.Content = connected ? "Disconnect ReShade" : "Connect ReShade";
        syncing = false;
    }

    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && shell != null && Mode.SelectedIndex >= 0)
            shell.Settings.Change(s => s with { Selector = s.Selector with { Mode = (SearchMode)Mode.SelectedIndex } });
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
    private void Launch(object sender, RoutedEventArgs e) => shell?.LaunchGame();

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
        Record.Content = "Press a shortcut";
        ShortcutHelp.Text = "Press a key combination or middle click. Escape cancels.";
        Record.Focus();
    }

    private void EndCapture()
    {
        if (!recording || shell == null) return;
        recording = false;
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
        shell.ChangeShortcut(shortcut);
        ShowOptions(shell);
    }
}
