using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ReshadeDBD.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public partial class LibraryView : UserControl
{
    public sealed record PackEntry(Pack Pack, string Initials, string Count, string Attention)
    {
        public Visibility AttentionVisibility => Attention.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    public sealed record PresetEntry(Preset Preset, string Title, string Detail, string? Photo, string Initial, Visibility StartupVisibility, Visibility UnlinkedVisibility);

    public static readonly DependencyProperty AuditProperty = DependencyProperty.Register(nameof(Audit), typeof(EffectAudit), typeof(LibraryView));
    public EffectAudit? Audit { get => (EffectAudit?)GetValue(AuditProperty); private set => SetValue(AuditProperty, value); }

    private MainWindow shell = null!;
    private PresetLibrary library = null!;
    private readonly DispatcherTimer messageTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private PackCoverage? coverage;
    private bool syncing;
    private int photo;
    public Preset? Selected => (PresetList.SelectedItem as PresetEntry)?.Preset;
    public Realm? SceneMap => RealmBox.SelectedItem as Realm;
    public FrameworkElement[] TourTargets => [PackList, ImportButton, PreviewButton, SettingsButton];

    public LibraryView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) ShowPhoto();
            else Scene.Background = null;
        };
        messageTimer.Tick += (_, _) => Message.Close();
        Message.Closed += messageTimer.Stop;
    }

    public void Connect(MainWindow window)
    {
        shell = window;
        library = window.Library;
        RealmBox.ItemsSource = library.Maps;
        SelectorNav.SetValue(Ui.HintProperty, shell.Settings.Current.Selector.Shortcut.ShortLabel);
        RefreshPacks();
        PackList.ContextMenu = PackMenu();
        PackList.ContextMenuOpening += (_, _) => PackList.ContextMenu = PackMenu();
        PackList.PreviewMouseRightButtonDown += (_, args) =>
        {
            if (ItemsControl.ContainerFromElement(PackList, args.OriginalSource as DependencyObject) is ListBoxItem item)
                item.IsSelected = true;
        };
    }

    // Shows a message above the presets. Confirmations fade on their own; problems stay until dismissed.
    public void Show(Severity severity, string title, string message = "")
    {
        messageTimer.Stop();
        Message.Show(severity, title, message);
        if (severity is Severity.Success or Severity.Info) messageTimer.Start();
    }

    public void Reload() => RefreshPacks();

    // The catalog changes when files change on disk, so the search text and selection are kept.
    public void CatalogChanged()
    {
        Audit = shell.Audit;
        ListPacks();
        PackTitle.Text = library.Active.Name;
        RefreshPresets();
    }

    public void ShortcutChanged() => SelectorNav.SetValue(Ui.HintProperty, shell.Settings.Current.Selector.Shortcut.ShortLabel);

    private ContextMenu PackMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuEntry("Rename pack", "IconRename", RenameClick));
        if (coverage?.Index.Fallback != null) menu.Items.Add(MenuEntry("Maps", "IconMap", MapsClick));
        menu.Items.Add(MenuEntry("Add presets", "IconFilePlus", AddPresets));
        menu.Items.Add(MenuEntry("Show files", "IconFolder", ShowFiles));
        menu.Items.Add(new Separator());
        // Opening the effect files installs what is missing, so the entry says so.
        var install = shell.Game?.Configured == true && shell.Audit.ForPack(library.Active.Id).Missing.Length > 0;
        menu.Items.Add(MenuEntry(install ? "Install missing effects" : "Effect files", install ? "IconDownload" : "IconLibrary", PackEffects));
        return menu;
    }

    private MenuItem MenuEntry(string header, string icon, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = header };
        Ui.SetIcon(item, (Geometry)FindResource(icon));
        item.Click += click;
        return item;
    }

    private void PackMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = PackMenu();
        menu.PlacementTarget = PackMenuButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void PackEffects(object sender, RoutedEventArgs e) => shell.ReviewEffects(true);
    private void PresetEffects(object sender, RoutedEventArgs e) => shell.ReviewEffects(false);
    private void ShowFiles(object sender, RoutedEventArgs e) =>
        shell.Guard(() => Process.Start(new ProcessStartInfo(library.Folder(library.Active)) { UseShellExecute = true }));

    private async void AddPresets(object sender, RoutedEventArgs e)
    {
        var pack = library.Active;
        var dialog = new OpenFileDialog { Title = "Add presets to " + pack.Name, Filter = "ReShade presets|*.ini", Multiselect = true };
        if (dialog.ShowDialog(shell) != true) return;
        try
        {
            await library.AddFilesAsync(pack, dialog.FileNames);
            await shell.CheckGameAsync();
            Show(Severity.Success, $"Added {dialog.FileNames.Length} {(dialog.FileNames.Length == 1 ? "preset" : "presets")} to {pack.Name}");
        }
        catch (Exception ex) { shell.Report(ex.Message); }
    }

    private void SelectorClick(object sender, RoutedEventArgs e) => shell.OpenSelector();

    private void RefreshPacks()
    {
        ListPacks();
        LoadPack();
    }

    private void ListPacks()
    {
        syncing = true;
        var entries = library.Packs.Select(p => new PackEntry(p, Initials(p.Name), Count(library.Presets(p).Length), new PackCoverage(library, p).Summary)).ToArray();
        PackList.ItemsSource = entries;
        PackList.SelectedItem = entries.FirstOrDefault(e => e.Pack.Id == library.Active.Id);
        syncing = false;
    }

    private static string Count(int presets) => presets == 1 ? "1 preset" : $"{presets} presets";

    private static string Initials(string name)
    {
        var words = name.Split([' ', '_', '-', '.'], StringSplitOptions.RemoveEmptyEntries);
        var letters = words.Length > 1 ? $"{words[0][0]}{words[1][0]}" : name.Length > 1 ? name[..2] : name;
        return letters.ToUpperInvariant();
    }

    private void LoadPack()
    {
        var pack = library.Active;
        PackTitle.Text = pack.Name;
        syncing = true;
        Search.Clear();
        syncing = false;
        RefreshPresets();
    }

    private void RefreshPresets()
    {
        var pack = library.Active;
        var all = library.Presets(pack);
        var index = new SelectorIndex(library, pack);
        coverage = new PackCoverage(index, pack);
        var matches = PresetLibrary.Search(all, Search.Text).ToHashSet();
        var startup = shell.Integration?.StartupPath;
        var entries = index.Presets.Where(r => matches.Contains(r.Preset)).Select(r =>
        {
            var unlinked = coverage.Unlinked.Contains(r.Preset);
            return new PresetEntry(r.Preset, r.Title, unlinked ? "Not linked to a map" : Describe(r), r.Photo, unlinked ? "" : r.Initial,
                IsStartup(r.Preset, startup) ? Visibility.Visible : Visibility.Collapsed, unlinked ? Visibility.Visible : Visibility.Collapsed);
        }).ToArray();
        var fallback = index.Fallback?.Name;
        PackCount.Text = Count(all.Length) + (fallback == null ? "" : "  ·  Default " + fallback);
        syncing = true;
        PresetList.ItemsSource = entries;
        PresetList.SelectedItem = entries.FirstOrDefault(p => p.Preset.RelativePath == pack.Selection) ?? entries.FirstOrDefault();
        syncing = false;
        NoMatchesText.Text = all.Length == 0 ? "No presets in this pack" : "No presets match \"" + Search.Text.Trim() + "\"";
        NoMatches.Visibility = entries.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = entries.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyPack.Visibility = all.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowCoverage(coverage);
        ShowSelection();
        RefreshStatus();
    }

    private void ShowCoverage(PackCoverage coverage)
    {
        var waiting = coverage.Attention > 0 ? Visibility.Visible : Visibility.Collapsed;
        MapsButton.IsEnabled = coverage.Index.Fallback != null;
        MapsBadge.Visibility = CoverageCard.Visibility = waiting;
        MapsBadgeText.Text = coverage.Attention.ToString(CultureInfo.InvariantCulture);
        AutomationProperties.SetName(MapsButton, coverage.Attention > 0 ? "Maps, " + coverage.Summary : "Maps");
        var decided = coverage.Maps.Length - coverage.Uncovered.Length;
        CoverageTitle.Text = $"{decided} of {coverage.Maps.Length} maps have a preset";
        CoverageMeter.Value = decided;
        CoverageMeter.Maximum = coverage.Maps.Length;
        CoverageDetail.Text = coverage.Summary;
    }

    // The map a preset is known by, or where it sits when no map matches it.
    private static string Describe(SelectorResult result) =>
        result.Detail != result.Preset.RelativePath ? result.Detail
        : Path.GetDirectoryName(result.Preset.RelativePath) is { Length: > 0 } folder ? folder : "No map";

    private bool IsStartup(Preset preset, string? startup) => startup != null &&
        string.Equals(startup, Path.Combine(shell.Settings.Root, "Game presets", library.Active.Id, preset.RelativePath), StringComparison.OrdinalIgnoreCase);

    private void PackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || PackList.SelectedItem is not PackEntry entry || library == null)
            return;
        library.Activate(entry.Pack.Id);
        LoadPack();
    }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!syncing && library != null)
            RefreshPresets();
    }
    private void PresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && library != null)
        {
            ShowSelection();
            RefreshStatus();
        }
    }

    private void ShowSelection()
    {
        if (Selected is not { } preset)
            return;
        var prior = library.Active.Selection;
        library.Select(preset);
        PresetTitle.Text = preset.Name;
        FileLabel.Text = library.Active.Name + "  /  " + preset.RelativePath;
        FileLabel.ToolTip = preset.FilePath;
        var saved = library.Maps.FirstOrDefault(m => m.Name == shell.Settings.Current.Realm);
        RealmBox.SelectedItem = prior == preset.RelativePath ? saved ?? preset.Map ?? library.Maps[0] : preset.Map ?? saved ?? library.Maps[0];
    }

    public void RefreshStatus()
    {
        var game = shell.Game;
        var ready = game?.Configured == true;
        // The settings entry carries a dot only while the installation needs attention.
        var issue = shell.DetectionError is { } error ? "The installation check failed. " + error
            : game == null ? "Dead by Daylight was not found. Choose its folder under Installation."
            : ready ? null : ReShadeCompatibility.Describe(game.State);
        SetupDot.Visibility = issue == null ? Visibility.Collapsed : Visibility.Visible;
        SetupDot.Fill = Brush(game == null || shell.DetectionError != null ? "Danger" : "Warning");
        SettingsButton.ToolTip = issue;
        AutomationProperties.SetName(SettingsButton, issue == null ? "Settings" : "Settings, " + issue);

        var packReport = shell.Audit.ForPack(library.Active.Id);
        PackEffectsButton.Visibility = packReport.Missing.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PackEffectsButton.Content = packReport.Missing.Length == 1 ? "1 missing effect" : $"{packReport.Missing.Length} missing effects";
        PackEffectsButton.ToolTip = ready ? "Install the missing files from the ReShade catalog" : packReport.Summary;

        LiveButton.IsEnabled = PreviewButton.IsEnabled = ready && Selected != null;
        var pinned = Selected != null && IsStartup(Selected, shell.Integration?.StartupPath);
        StartupButton.Content = pinned ? "Used at game launch" : "Use at game launch";
        StartupButton.Foreground = Brush(pinned ? "AccentText" : "Muted");
        StartupButton.IsEnabled = !pinned && ready && Selected != null;
        StartupButton.ToolTip = pinned ? "Change it in Settings, Installation" : "Start Dead by Daylight with this preset";

        SetupNotice.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        if (!ready)
            SetupNotice.Show(Severity.Info, game == null ? "Locate Dead by Daylight to use your presets" : "Set up ReShade to apply and preview presets",
                game == null ? "Choose the game folder from your Steam or Epic library." : ReShadeCompatibility.Describe(game.State));

        LinkNotice.Visibility = Visibility.Collapsed;
        if (Selected is not { } preset)
            return;
        if (coverage?.Unlinked.Contains(preset) == true)
            LinkNotice.Show(Severity.Warning, "Which map is this preset for?", coverage.Suggest(preset) is { } guess ? $"Its name is close to {guess.Name}." : "");
        var report = shell.Audit.For(preset);
        var missing = report.Missing.Length;
        var attention = missing > 0 || report.Unqualified.Length > 0 || report.Unreadable.Length > 0;
        EffectsNotice.Visibility = attention && report.Checked ? Visibility.Visible : Visibility.Collapsed;
        EffectsReady.Visibility = !attention && report.Checked && report.Required.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        EffectsReadyText.Text = report.Required.Length == 1 ? "Its effect file is installed" : $"All {report.Required.Length} effect files are installed";
        if (!attention) return;
        if (missing > 0)
            EffectsNotice.Show(Severity.Warning, missing == 1 ? "1 effect file is missing" : $"{missing} effect files are missing",
                string.Join(", ", report.Missing) + ". The preset still runs without them.");
        else
            EffectsNotice.Show(Severity.Info, report.Unreadable.Length > 0 ? "Some effect files could not be read" : "Some techniques are matched by name",
                report.Summary);
        PresetEffectsButton.Content = missing > 0 && ready ? "Install" : "Details";
        PresetEffectsButton.ToolTip = missing > 0 && ready ? "Install the missing files from the ReShade catalog" : "Review the effect files";
    }

    private Brush Brush(string key) => (Brush)FindResource(key);

    private void RealmChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SceneMap is not { } realm || shell == null)
            return;
        photo = 0;
        ShowPhoto();
        shell.Settings.Change(s => s with { Realm = realm.Name });
    }

    private void ShowPhoto()
    {
        if (!IsVisible || SceneMap is not { } map || map.Images.Length == 0)
            return;
        photo = (photo + map.Images.Length) % map.Images.Length;
        Scene.Background = new ImageBrush(MapThumbnail.Load(map.Images[photo], MapThumbnail.SceneWidth)) { Stretch = Stretch.UniformToFill };
        PhotoCount.Text = $"{photo + 1} / {map.Images.Length}";
    }
    private void StageSized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && e.NewSize.Width > 0)
            Stage.Height = Math.Clamp(Math.Round(e.NewSize.Width * 9 / 16), 160, 480);
    }
    private void PreviousPhoto(object sender, RoutedEventArgs e)
    {
        photo--;
        ShowPhoto();
    }
    private void NextPhoto(object sender, RoutedEventArgs e)
    {
        photo++;
        ShowPhoto();
    }
    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (Selected != null && SceneMap != null)
            shell.OpenPreview(Selected, SceneMap);
    }
    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        try { await shell.SwitchPresetAsync(Selected, 0, System.Windows.Input.ModifierKeys.None); }
        catch (Exception ex) { shell.Report(ex.Message); }
    }
    private async void StartupClick(object sender, RoutedEventArgs e)
    {
        if (Selected != null) await shell.SetStartupDefaultAsync(Selected);
    }
    private void MapsClick(object sender, RoutedEventArgs e) => shell.OpenMaps();
    private void LinkPreset(object sender, RoutedEventArgs e) => shell.OpenMaps(Selected);
    private void StandalonePreset(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } preset) return;
        shell.Guard(() => { library.SetStandalone(preset.RelativePath); CatalogChanged(); });
    }
    private void SettingsClick(object sender, RoutedEventArgs e) => shell.OpenSettings(SetupDot.Visibility == Visibility.Visible ? 1 : 0);
    private void GameClick(object sender, RoutedEventArgs e) => shell.OpenSettings(1);
    private void DetectionClick(object sender, RoutedEventArgs e) => shell.OpenDetection();
    private async void RenameClick(object sender, RoutedEventArgs e)
    {
        var pack = library.Active;
        var name = await Dialog.AskAsync(shell, "Rename pack", "Pack name", pack.Name);
        if (name == null)
            return;
        shell.Guard(() => { library.Rename(pack.Id, name); RefreshPacks(); });
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Import a preset folder", Multiselect = false };
        if (picker.ShowDialog(shell) != true)
            return;
        ImportButton.IsEnabled = false;
        try
        {
            var pack = await library.ImportAsync(picker.FolderName);
            RefreshPacks();
            await shell.CheckGameAsync();
            Show(Severity.Success, $"Imported {Count(library.Presets(pack).Length)} into {pack.Name}", "The original files and folders are kept.");
            if (coverage is { Attention: > 0 } && library.Active.Id == pack.Id && await ImportSummary.ReviewAsync(shell, pack, coverage))
                shell.OpenMaps();
        }
        catch (Exception ex) { shell.Report(ex.Message); }
        finally { ImportButton.IsEnabled = true; }
    }
}
