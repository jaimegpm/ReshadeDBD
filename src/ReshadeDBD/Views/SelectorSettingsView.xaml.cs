using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReshadeDBD.Integration;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class SelectorSettingsView : UserControl
{
    private MainWindow? shell;
    private bool syncing, connected;

    public SelectorSettingsView()
    {
        InitializeComponent();
        Wire(SelectorKeys, ShortcutKind.Selector, "Press a key or mouse button, with any modifiers. Escape cancels.");
        Wire(DefaultKeys, ShortcutKind.Default, "Press a key combination. Escape cancels.");
    }

    // Both recorders release the global shortcuts while they listen, so pressing the current one records it again.
    private void Wire(ShortcutRecorder recorder, ShortcutKind kind, string prompt)
    {
        var row = kind == ShortcutKind.Selector ? ShortcutRow : DefaultRow;
        recorder.RecordingStarted += () =>
        {
            shell?.SuspendShortcuts();
            row.Description = prompt;
        };
        recorder.RecordingCanceled += () =>
        {
            shell?.RestoreShortcuts();
            if (shell != null) ShowOptions(shell);
        };
        recorder.Recorded += shortcut =>
        {
            if (shell == null) return;
            shell.ChangeShortcut(kind, shortcut);
            ShowOptions(shell);
        };
    }

    public void ShowOptions(MainWindow window)
    {
        shell = window;
        syncing = true;
        var options = window.Settings.Current.Selector;
        MapMode.IsChecked = options.Mode == SearchMode.Map;
        FileMode.IsChecked = options.Mode == SearchMode.Preset;
        Photos.IsChecked = options.Thumbnails;
        Confirmation.ShowOptions(window.Settings);
        SelectorKeys.Show(options.Shortcut);
        DefaultKeys.Show(options.DefaultShortcut);
        if (!SelectorKeys.IsRecording)
            ShortcutRow.Description = window.ShortcutStatus(ShortcutKind.Selector) ?? (options.Shortcut.VirtualKey == 0
                ? "No shortcut is set. Open the selector from the tray menu, or click to record one."
                : IsBareKey(options.Shortcut)
                    ? "This key opens the selector anywhere in Windows. You can still type it in the search bar."
                    : "Opens the selector anywhere in Windows, including during a match. Click it to record another.");
        if (!DefaultKeys.IsRecording)
        {
            var name = new SelectorIndex(window.Library, window.Library.Active).Fallback?.Name ?? "the pack default";
            DefaultRow.Description = window.ShortcutStatus(ShortcutKind.Default) ?? (options.DefaultShortcut.VirtualKey == 0
                ? $"Applies {name} in the game without opening the selector. Click to record a keyboard shortcut."
                : $"Applies {name} in the game without opening the selector." +
                  (IsBareKey(options.DefaultShortcut) ? " This key works anywhere in Windows, also while typing." : ""));
        }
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

    private static bool IsBareKey(SelectorShortcut shortcut) => shortcut is { IsMouse: false, VirtualKey: not 0, Modifiers: ModifierKeys.None };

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
                var options = shell.Settings.Current.Selector;
                bindings.Connect(seed, options.Shortcut.VirtualKey, options.DefaultShortcut.VirtualKey, shell.Settings.Current.Detection.Shortcut.VirtualKey);
            }
            shell.RefreshMapDetection();
            ShowOptions(shell);
        });
    }
}
