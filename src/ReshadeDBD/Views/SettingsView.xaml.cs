using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ReshadeDBD.Windows;
using ReshadeDBD.Integration;

namespace ReshadeDBD.Views;

public partial class SettingsView : UserControl
{
    private MainWindow shell = null!;
    public SettingsView() => InitializeComponent();
    public void Open(MainWindow window, int section)
    {
        shell = window;
        if (section == 3 && section == Sections.SelectedIndex) Assignments.Open(shell);
        Sections.SelectedIndex = section;
        VersionText.Text = "Version " + typeof(SettingsView).Assembly.GetName().Version!.ToString(3);
        Refresh();
    }
    public void Refresh()
    {
        if (shell == null)
            return;
        ScaleLabel.Text = $"{shell.Settings.Current.Zoom}%";
        var game = shell.Game;
        GameLabel.Text = game == null ? "Installation not found" : $"Detected on {game.Store}";
        GamePath.Text = game?.Binary ?? "Choose the Dead by Daylight installation folder from your Steam or Epic library.";
        RuntimeLabel.Text = game?.Runtime == null ? "ReShade not detected" : $"ReShade {game.Version ?? "(unknown version)"}";
        RuntimeDetail.Text = game == null ? $"Minimum version {ReShadeCompatibility.Minimum}." : ReShadeCompatibility.Describe(game.State);
        if (game?.Configured == true && shell.Integration != null)
            RuntimeDetail.Text += $"  /  Performance mode {(shell.Integration.PerformanceMode ? "on" : "off")}  /  {shell.Audit.InstalledCount} effect files found";
        SetupHelp.Text = game == null ? "Locate the game before selecting its executable in the official setup." :
            game.Configured ? "" : "In the official setup, select this executable and DirectX 10/11/12. Then choose Check again.";
        SetupHelp.Visibility = SetupHelp.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Sections.SelectedIndex == 3) Assignments.Open(shell);
        UpdateText.Text = shell.UpdateStatus;
        var startup = shell.Integration?.StartupPath;
        StartupText.Text = "Game startup: " + (startup == null ? "Last used preset" : Path.GetFileNameWithoutExtension(startup));
        ClearStartup.Visibility = startup == null ? Visibility.Collapsed : Visibility.Visible;
        if (Sections.SelectedIndex == 2) SelectorSettings.ShowOptions(shell);
    }
    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Appearance == null)
            return;
        var index = Sections.SelectedIndex;
        TitleText.Text = (Sections.SelectedItem as ListBoxItem)?.Content?.ToString();
        Appearance.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        Installation.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SelectorSettings.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        Assignments.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (shell != null && index == 2) SelectorSettings.ShowOptions(shell);
        if (shell != null && index == 3) Assignments.Open(shell);
        About.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Launch(object sender, RoutedEventArgs e) => shell.LaunchGame();
    private async void ForgetStartup(object sender, RoutedEventArgs e)
    {
        shell.Guard(() => shell.Integration?.ClearStartupDefault(shell.Settings.Root));
        await shell.CheckGameAsync();
    }
    private void Back(object sender, RoutedEventArgs e) => shell.OpenLibrary();
    private void Smaller(object sender, RoutedEventArgs e) => shell.Zoom(-10);
    private void Larger(object sender, RoutedEventArgs e) => shell.Zoom(10);
    private void ResetZoom(object sender, RoutedEventArgs e) => shell.Zoom(0);
    private async void Check(object sender, RoutedEventArgs e) => await shell.CheckGameAsync();
    private async void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select the Dead by Daylight installation folder" };
        if (dialog.ShowDialog(shell) == true)
            await shell.CheckGameAsync(dialog.FolderName);
    }
    private void OfficialSetup(object sender, RoutedEventArgs e) => shell.Guard(() => Process.Start(new ProcessStartInfo(ReShadeCompatibility.SetupPage) { UseShellExecute = true }));
    private async void BrowseExecutable(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose the Dead by Daylight shipping executable", Filter = "Dead by Daylight|DeadByDaylight*-Shipping.exe" };
        if (dialog.ShowDialog(shell) == true) await shell.CheckGameAsync(dialog.FileName);
    }
    private async void UpdateLocation(object sender, RoutedEventArgs e)
    {
        var value = InputDialog.Ask(shell, "Update location", "HTTPS address or shared release folder", shell.Settings.Current.UpdateSource ?? "", "Use location", 2048);
        if (value == null)
            return;
        value = value.Trim();
        if (value.Length > 0 && !ReleaseUpdates.IsValid(value))
        {
            shell.Report("Enter an HTTPS address or an absolute folder path.");
            return;
        }
        shell.Settings.Change(s => s with { UpdateSource = value.Length > 0 ? value : null });
        await shell.CheckUpdates();
    }
    private void Guide(object sender, RoutedEventArgs e) => shell.ShowGuide();
}
