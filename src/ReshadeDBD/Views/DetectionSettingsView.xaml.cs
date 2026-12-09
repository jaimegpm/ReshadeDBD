using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReshadeDBD.Detection;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class DetectionSettingsView : UserControl
{
    private MainWindow? shell;
    private PixelBand? image;
    private bool syncing;

    public DetectionSettingsView()
    {
        InitializeComponent();
        Keys.RecordingStarted += () =>
        {
            shell?.SuspendShortcuts();
            KeyRow.Description = "Press a key or mouse button, with any modifiers. Escape cancels.";
        };
        Keys.RecordingCanceled += () =>
        {
            shell?.RestoreShortcuts();
            if (shell != null) ShowOptions(shell);
        };
        Keys.Recorded += value =>
        {
            if (shell == null) return;
            shell.ChangeShortcut(ShortcutKind.Detection, value);
            ShowOptions(shell);
        };
    }

    public void ShowOptions(MainWindow window)
    {
        shell = window;
        var options = window.Settings.Current.Detection;
        var detector = window.Detector;
        syncing = true;
        EnabledSwitch.IsChecked = options.Enabled;
        HoldSwitch.IsChecked = options.HoldOnly;
        Confirmation.ShowOptions(window.Settings);
        Options.IsEnabled = options.Enabled;
        KeyRow.IsEnabled = options.Enabled && options.HoldOnly;
        Keys.Show(options.Shortcut);
        if (!Keys.IsRecording) KeyRow.Description = window.ShortcutStatus(ShortcutKind.Detection) ??
            (options.Shortcut.VirtualKey == 0 ? "Choose a shortcut to use hold detection." : "Listens only while the game is in focus.");
        LanguageRow.Header = options.Enabled ? detector?.Language ?? "Waiting for the game" : "English and Spanish";
        LanguageRow.Description = "Test the capture on the game monitor without changing presets.";
        LinkRow.Visibility = options.Enabled && detector?.Connected == false ? Visibility.Visible : Visibility.Collapsed;
        TestButton.IsEnabled = options.Enabled && shell.Game != null && detector?.CanTest == true;
        TestButton.Content = detector?.Testing == true ? "Cancel test" : "Test capture";
        StatusText.Text = detector?.Status;
        StatusText.Visibility = string.IsNullOrEmpty(StatusText.Text) ? Visibility.Collapsed : Visibility.Visible;
        if (image != detector?.Preview)
        {
            image = detector?.Preview;
            Sample.Source = image == null ? null : BitmapSource.Create(image.Width, image.Height, 96, 96,
                PixelFormats.Gray8, null, image.Gray, image.Width);
        }
        syncing = false;
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        if (syncing || shell == null) return;
        shell.Settings.Change(s => s with { Detection = s.Detection with { Enabled = EnabledSwitch.IsChecked == true, HoldOnly = HoldSwitch.IsChecked == true } });
        shell.RefreshMapDetection();
        ShowOptions(shell);
    }

    private void Test(object sender, RoutedEventArgs e) => shell?.Detector?.ToggleTest();
    private void Connect(object sender, RoutedEventArgs e) => shell?.OpenSelectorSettings();
}
