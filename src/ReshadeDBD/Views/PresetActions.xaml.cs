using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReshadeDBD.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;

namespace ReshadeDBD.Views;

// What a preset can do from the library: apply to the game, preview on a map, load at launch, and report its effect files.
public partial class PresetActions : UserControl
{
    private MainWindow shell = null!;
    private PresetSelection? selection;
    private Preset? Preset => selection?.Preset;
    private Realm? scene;

    public PresetActions() => InitializeComponent();

    // Shows the actions for a preset, with the map whose photos a preview opens on.
    internal void Show(MainWindow window, PresetSelection? shown, Realm? photos)
    {
        shell = window;
        selection = shown;
        var preset = Preset;
        scene = photos;
        var game = shell.Game;
        var ready = game?.Configured == true;
        LiveButton.IsEnabled = ready && preset != null;
        PreviewButton.IsEnabled = ready && preset != null && scene != null;
        PreviewButton.ToolTip = scene == null ? "This map has no photos to preview" : "Open this map with real ReShade effects";
        var pinned = preset != null && shell.IsStartupPreset(preset);
        StartupButton.Content = pinned ? "Used at launch" : "Use at launch";
        StartupButton.Foreground = Brush(pinned ? "AccentText" : "Muted");
        StartupButton.IsEnabled = !pinned && ready && preset != null;
        StartupButton.ToolTip = pinned ? "Dead by Daylight starts with this preset. Change it in Settings, Installation." : "Start Dead by Daylight with this preset";
        SetupBlock.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        if (!ready)
            SetupNotice.Show(Severity.Info, game == null ? "Locate Dead by Daylight to use your presets" : "Set up ReShade to apply and preview presets",
                game == null ? "Choose the game folder from your Steam or Epic library." : ReShadeCompatibility.Describe(game.State));
        ShowEffects(preset == null ? EffectReport.Empty : shell.Audit.For(preset), ready);
    }

    private void ShowEffects(EffectReport report, bool ready)
    {
        var missing = report.Missing.Length;
        var attention = report.Checked && (missing > 0 || report.Unqualified.Length > 0 || report.Unreadable.Length > 0);
        var complete = report.Checked && !attention && report.Required.Length > 0;
        EffectsIcon.Data = (Geometry)FindResource(complete ? "IconSuccess" : missing > 0 ? "IconAlert" : "IconInfo");
        EffectsIcon.Foreground = Brush(complete ? "SuccessText" : missing > 0 ? "Warning" : "Subtle");
        EffectsText.Text = complete ? report.Required.Length == 1 ? "Its effect file is installed" : $"All {report.Required.Length} effect files are installed"
            : missing == 1 ? "1 effect file is missing" : missing > 1 ? $"{missing} effect files are missing"
            : report.Unreadable.Length > 0 ? "Some effect files could not be read"
            : report.Unqualified.Length > 0 ? "Some techniques are matched by name" : report.Summary;
        var files = missing > 0 ? report.Missing : report.Required;
        EffectsFiles.Text = string.Join(", ", files) + (missing > 0 ? ". The preset still runs without them." : "");
        EffectsFiles.Visibility = files.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        EffectsButton.Visibility = attention ? Visibility.Visible : Visibility.Collapsed;
        EffectsButton.Content = missing > 0 && ready ? "Install missing effects" : "Details";
        Ui.SetIcon(EffectsButton, missing > 0 && ready ? (Geometry)FindResource("IconDownload") : null);
        EffectsButton.ToolTip = missing > 0 && ready ? "Install the missing files from the ReShade catalog" : "Review the effect files";
    }

    private Brush Brush(string key) => (Brush)FindResource(key);

    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (selection == null) return;
        try { await shell.SwitchPresetAsync(selection, 0, ModifierKeys.None); }
        catch (Exception ex) { shell.Report(ex.Message); }
    }

    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (Preset is { } preset && scene != null) shell.OpenPreview(preset, scene);
    }

    private async void StartupClick(object sender, RoutedEventArgs e)
    {
        if (Preset is { } preset) await shell.SetStartupDefaultAsync(preset);
    }

    private void InstallationClick(object sender, RoutedEventArgs e) => shell.OpenSettings(1);
    private void EffectsClick(object sender, RoutedEventArgs e) => shell.ReviewEffects(Preset);
}
