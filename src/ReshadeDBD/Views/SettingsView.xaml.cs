using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using ReshadeDBD.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class SettingsView : UserControl
{
    private static readonly string[] Descriptions =
    [
        "How ReshadeDBD starts and looks on this PC.",
        "Your game, its ReShade runtime and the preset it starts with.",
        "A search bar that opens over the game. Type a map and press Enter. It searches the active pack only.",
        "The preset each map uses in the active pack. Maps without one use the pack default.",
        "Version, updates and the guided setup."
    ];
    private MainWindow shell = null!;
    private bool syncing;
    public SettingsView() => InitializeComponent();

    public void Open(MainWindow window, int section)
    {
        shell = window;
        Message.Visibility = Visibility.Collapsed;
        if (section == 3 && section == Sections.SelectedIndex) Assignments.Open(shell);
        Sections.SelectedIndex = section;
        VersionText.Text = "Version " + typeof(SettingsView).Assembly.GetName().Version!.ToString(3);
        Refresh();
    }

    public void Show(Severity severity, string title, string message = "") => Message.Show(severity, title, message);

    public void Refresh()
    {
        if (shell == null)
            return;
        ScaleLabel.Text = $"{shell.Settings.Current.Zoom}%";
        syncing = true;
        StartWithWindows.IsChecked = StartupRegistration.IsEnabled;
        syncing = false;
        var game = shell.Game;
        GameRow.Header = game == null ? "Installation not found" : $"Found on {game.Store}";
        GameRow.Description = shell.DetectionError ?? game?.Binary ?? "Choose the Dead by Daylight folder from your Steam or Epic library.";
        RuntimeRow.Header = game?.Runtime == null ? "ReShade not detected" : $"ReShade {game.Version ?? "with an unknown version"}";
        var details = new List<string> { game == null ? $"Needs version {ReShadeCompatibility.Minimum} or newer." : ReShadeCompatibility.Describe(game.State) };
        if (game?.Configured == true && shell.Integration != null)
        {
            details.Add($"Performance mode {(shell.Integration.PerformanceMode ? "on" : "off")}");
            details.Add($"{shell.Audit.InstalledCount} effect files");
        }
        RuntimeRow.Description = string.Join("  ·  ", details);
        SetupNotice.Visibility = game?.Configured == true ? Visibility.Collapsed : Visibility.Visible;
        if (game == null)
            SetupNotice.Show(Severity.Info, "Locate the game first", "The official ReShade setup needs the game executable.");
        else if (!game.Configured)
            SetupNotice.Show(Severity.Warning, "ReShade needs to be set up", "In the official setup, select this executable and DirectX 10/11/12, then check again here.");
        SetupButton.Visibility = game != null && !game.Configured ? Visibility.Visible : Visibility.Collapsed;
        var startup = shell.Integration?.StartupPath;
        StartupRow.Description = startup == null ? "ReShade starts with the preset you used last." : Path.GetFileNameWithoutExtension(startup) + " loads every time the game starts.";
        ClearStartup.Visibility = startup == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateRow.Description = shell.UpdateStatus;
        if (Sections.SelectedIndex == 2) SelectorSettings.ShowOptions(shell);
        if (Sections.SelectedIndex == 3) Assignments.Open(shell);
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (General == null)
            return;
        var index = Sections.SelectedIndex;
        TitleText.Text = (Sections.SelectedItem as ListBoxItem)?.Tag as string;
        SubtitleText.Text = index >= 0 ? Descriptions[index] : "";
        General.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        Installation.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SelectorSettings.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        Assignments.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        About.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        Message.Visibility = Visibility.Collapsed;
        Page.ScrollToTop();
        if (shell != null && index == 2) SelectorSettings.ShowOptions(shell);
        if (shell != null && index == 3) Assignments.Open(shell);
    }

    private void ChangeGameClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ChangeGame, Placement = PlacementMode.Bottom };
        menu.Items.Add(Entry("Choose folder", "IconFolder", Browse));
        menu.Items.Add(Entry("Choose executable", "IconFile", BrowseExecutable));
        menu.IsOpen = true;
    }

    private MenuItem Entry(string header, string icon, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = header };
        Ui.SetIcon(item, (Geometry)FindResource(icon));
        item.Click += click;
        return item;
    }

    private void StartupChanged(object sender, RoutedEventArgs e)
    {
        if (syncing || shell == null) return;
        var enabled = StartWithWindows.IsChecked == true;
        shell.Guard(() => StartupRegistration.Set(enabled));
        Refresh();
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
        var value = Dialog.Ask(shell, "Update location", "HTTPS address or shared release folder", shell.Settings.Current.UpdateSource ?? "", "Use location", 2048);
        if (value == null)
            return;
        value = value.Trim();
        if (value.Length > 0 && !ReleaseUpdates.IsValid(value))
        {
            Show(Severity.Warning, "Enter an HTTPS address or an absolute folder path");
            return;
        }
        shell.Settings.Change(s => s with { UpdateSource = value.Length > 0 ? value : null });
        await shell.CheckUpdates();
    }
    private void Guide(object sender, RoutedEventArgs e) => shell.ShowGuide();
}
