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

// The parts of the library that the guided tour points at.
public enum TourStop { Selector, Detection, Packs, TileName, TilePreset, DefaultTile, PresetChoice, Preview, Views, Settings }

// The active pack as a board: every map with its preset, or every preset with its map, and the selected tile beside it.
public partial class LibraryView : UserControl
{
    public sealed record PackEntry(Pack Pack, string Initials, string Count, string Attention)
    {
        public Visibility AttentionVisibility => Attention.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // A map with the preset it uses, or a preset with the map it is known by.
    public sealed record Tile(string Key, string Title, string Caption, string? Photo, SearchMap? Map, Preset? Preset)
    {
        public bool Dimmed { get; init; }
        public bool Warning { get; init; }
        public bool Pinned { get; init; }
        // The reason a map still asks for a decision, shown beside its caption.
        public string Note { get; init; } = "";
        // The preset whose effect files the tile reports on.
        public Preset? Effects { get; init; }
        public Visibility NoteVisibility => Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility PinVisibility => Pinned ? Visibility.Visible : Visibility.Collapsed;
        public string Label => string.Join(", ", new[] { Title, Caption, Pinned ? "used when the game starts" : "", Note }.Where(part => part.Length > 0));
    }

    public static readonly DependencyProperty AuditProperty = DependencyProperty.Register(nameof(Audit), typeof(EffectAudit), typeof(LibraryView));
    public EffectAudit? Audit { get => (EffectAudit?)GetValue(AuditProperty); private set => SetValue(AuditProperty, value); }

    private const string UndecidedNote = "Uses the pack default. Choose a preset for it, or keep the default from the pack menu.";
    private MainWindow shell = null!;
    private PresetLibrary library = null!;
    private readonly DispatcherTimer messageTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private PackCoverage? coverage;
    private bool syncing;
    private bool ShowsPresets => PresetsTab.IsChecked == true;
    private Tile? SelectedTile => Tiles.SelectedItem as Tile;

    public LibraryView()
    {
        InitializeComponent();
        // A hidden window holds no tile photos, and a shown one reads the pack again.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Refresh();
            else
            {
                Tiles.ItemsSource = null;
                ((ThumbnailConverter)Resources["TilePhoto"]).Clear();
            }
        };
        messageTimer.Tick += (_, _) => Message.Close();
        Message.Closed += messageTimer.Stop;
        MapDetails.Changed += Updated;
        PresetDetails.Changed += Updated;
    }

    public void Connect(MainWindow window)
    {
        shell = window;
        library = window.Library;
        syncing = true;
        PresetsTab.IsChecked = shell.Settings.Current.PresetsView;
        syncing = false;
        ShortcutChanged();
        RefreshPacks();
        PackList.ContextMenu = PackMenu();
        PackList.ContextMenuOpening += (_, _) => PackList.ContextMenu = PackMenu();
        PackList.PreviewMouseRightButtonDown += (_, args) =>
        {
            if (ItemsControl.ContainerFromElement(PackList, args.OriginalSource as DependencyObject) is ListBoxItem item)
                item.IsSelected = true;
        };
    }

    // Shows a message above the board, where a confirmation fades on its own and a problem stays until dismissed.
    public void Show(Severity severity, string title, string message = "")
    {
        messageTimer.Stop();
        Message.Show(severity, title, message);
        if (severity is Severity.Success or Severity.Info) messageTimer.Start();
    }

    // The catalog changes when files change on disk, so the search text and selection are kept.
    public void CatalogChanged()
    {
        Audit = shell.Audit;
        Updated();
    }

    public void ShortcutChanged() => SelectorNav.SetValue(Ui.HintProperty, shell.Settings.Current.Selector.Shortcut.ShortLabel);

    private ContextMenu PackMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuEntry("Rename pack", "IconRename", RenameClick));
        var add = new MenuItem { Header = "Add presets" };
        Ui.SetIcon(add, (Geometry)FindResource("IconFilePlus"));
        AddSources(add, library.Active);
        menu.Items.Add(add);
        menu.Items.Add(MenuEntry("Add map", "IconPlus", AddMap));
        if (coverage is { Uncovered.Length: > 0 and var waiting })
            menu.Items.Add(MenuEntry(waiting == 1 ? "Keep the default on 1 map" : $"Keep the default on {waiting} maps", "IconCheck", KeepDefaults));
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

    private void PackEffects(object sender, RoutedEventArgs e) => shell.ReviewEffects(null);
    private void ShowFiles(object sender, RoutedEventArgs e) =>
        shell.Guard(() => Process.Start(new ProcessStartInfo(library.Folder(library.Active)) { UseShellExecute = true }));

    private void OpenMarket(object sender, RoutedEventArgs e) => shell.OpenMarket();
    private void ChoosePackSource(object sender, RoutedEventArgs e) => ShowSources((FrameworkElement)sender, null);
    private void AddPresets(object sender, RoutedEventArgs e) => ShowSources((FrameworkElement)sender, library.Active);

    private void ShowSources(FrameworkElement anchor, Pack? target)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddSources(menu, target);
        anchor.ContextMenu = menu;
        menu.Closed += (_, _) => { if (anchor.ContextMenu == menu) anchor.ClearValue(ContextMenuProperty); };
        menu.IsOpen = true;
    }

    private void AddSources(ItemsControl menu, Pack? target)
    {
        menu.Items.Add(MenuEntry("Browse Market", "IconMarket", (_, _) => shell.OpenMarket(target?.Id)));
        menu.Items.Add(MenuEntry("Import from computer", "IconFolder", (_, _) =>
        {
            if (target == null) ImportClick(this, new RoutedEventArgs());
            else ImportPresets(target);
        }));
    }

    private async void ImportPresets(Pack pack)
    {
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

    private async void AddMap(object sender, RoutedEventArgs e)
    {
        var name = (await Dialog.AskAsync(shell, "Add map", "Map name", "", "Add"))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        var existing = coverage?.Index.Maps.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            shell.Guard(() => library.AddMap(name));
            if (!library.Active.CustomMaps.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        }
        ListPacks();
        ShowView(false, existing?.Parent ?? existing?.Name ?? name);
    }

    // Accepts the pack default on every map that still asks for a preset.
    private void KeepDefaults(object sender, RoutedEventArgs e)
    {
        if (coverage is not { Uncovered.Length: > 0 } waiting) return;
        shell.Guard(() => library.KeepDefault(waiting.Uncovered.Select(m => m.Name)));
        Updated();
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

    // Another pack starts without the search and on the tile remembered for the view.
    private void LoadPack() => Display(ShowsPresets, null);

    // A choice in the board changed what the pack covers, so the pack list and the tiles follow.
    private void Updated()
    {
        ListPacks();
        Refresh();
    }

    // Lists the tiles of the current view and keeps the named one selected, or the one already selected, or the one remembered.
    private void Refresh(string? focus = null)
    {
        if (!IsVisible || library == null) return;
        var pack = library.Active;
        var presets = library.Presets(pack);
        var index = new SelectorIndex(library, pack);
        coverage = new PackCoverage(index, pack);
        var query = MapCatalog.Normalize(Search.Text);
        var tiles = ShowsPresets ? PresetTiles(index, presets, query) : MapTiles(index, query);
        var current = SelectedTile is { } tile && (tile.Map == null) == ShowsPresets ? tile.Key : null;
        var key = focus ?? current ?? (ShowsPresets ? pack.Selection : shell.Settings.Current.Realm);
        syncing = true;
        Tiles.ItemsSource = tiles;
        Tiles.SelectedItem = tiles.FirstOrDefault(t => t.Key == key) ?? tiles.FirstOrDefault();
        syncing = false;
        if (SelectedTile != null) Tiles.ScrollIntoView(SelectedTile);

        PackTitle.Text = pack.Name;
        PackSummary.Text = Summary(presets.Length);
        ShowBadge(MapsBadge, MapsBadgeText, MapsTab, "Maps", coverage.Uncovered.Length, "without a preset");
        ShowBadge(PresetsBadge, PresetsBadgeText, PresetsTab, "Presets", coverage.Unlinked.Length, "without a map");
        AutomationProperties.SetName(Tiles, ShowsPresets ? "Presets" : "Maps");
        NoMatchesText.Text = $"No {(ShowsPresets ? "presets" : "maps")} match \"{Search.Text.Trim()}\"";
        NoMatches.Visibility = tiles.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Board.Visibility = presets.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyPack.Visibility = presets.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowSelection();
    }

    private Tile[] MapTiles(SelectorIndex index, string query)
    {
        var waiting = coverage!.Uncovered.ToHashSet();
        return coverage.Maps.Where(m => Matches(index, m, query)).Select(m =>
        {
            var result = index.Assignment(m.Name);
            var own = result is { IsFallback: false } ? result.Preset : null;
            return new Tile(m.Name, m.Name, own?.Name ?? "Pack default", result?.Photo ?? m.Album?.Images.FirstOrDefault(), m, result?.Preset)
            {
                Dimmed = own == null,
                Effects = own,
                Note = waiting.Contains(m) ? UndecidedNote : ""
            };
        }).ToArray();
    }

    // A map answers to its own names, to the locations inside it and to the preset it uses.
    private static bool Matches(SelectorIndex index, SearchMap map, string query) => query.Length == 0 ||
        index.Maps.Where(m => m == map || m.Parent == map.Name).SelectMany(m => m.Keys).Any(key => key.Contains(query, StringComparison.Ordinal)) ||
        index.Assignment(map.Name) is { } result && MapCatalog.Normalize(result.Preset.Name).Contains(query, StringComparison.Ordinal);

    private Tile[] PresetTiles(SelectorIndex index, Preset[] presets, string query)
    {
        var named = PresetLibrary.Search(presets, query).ToHashSet();
        var unlinked = coverage!.Unlinked.ToHashSet();
        return index.Presets.Where(r => named.Contains(r.Preset) || coverage.MapsUsing(r.Preset).SelectMany(m => m.Keys).Any(key => key.Contains(query, StringComparison.Ordinal)))
            .Select(r =>
            {
                var places = coverage.Places(r.Preset);
                var photo = places.Select(m => index.Assignment(m.Name)?.Photo).FirstOrDefault(p => p != null) ?? r.Photo;
                return new Tile(r.Preset.RelativePath, r.Title, unlinked.Contains(r.Preset) ? "Not linked to a map" : Describe(r.Preset, places), photo, null, r.Preset)
                {
                    Warning = unlinked.Contains(r.Preset),
                    Pinned = shell.IsStartupPreset(r.Preset),
                    Effects = r.Preset
                };
            }).ToArray();
    }

    // Where a preset is used: its map, how many maps, or the folder it sits in when no map uses it.
    private string Describe(Preset preset, SearchMap[] places) =>
        preset == coverage!.Index.Fallback ? "Pack default"
        : places.Length > 1 ? $"{places.Length} maps"
        : places.Length == 1 ? places[0].Name
        : Path.GetDirectoryName(preset.RelativePath) is { Length: > 0 } folder ? folder : "No map";

    private string Summary(int presets)
    {
        if (coverage?.Index.Fallback is not { } fallback) return Count(presets);
        var rest = coverage.Maps.Length - coverage.Own;
        return string.Join("  ·  ", new[]
        {
            Count(presets),
            $"{coverage.Own} of {coverage.Maps.Length} maps have their own preset",
            rest == 0 ? null : $"{rest} {(rest == 1 ? "uses" : "use")} the default {fallback.Name}"
        }.Where(part => part != null));
    }

    private static void ShowBadge(Border badge, TextBlock text, RadioButton tab, string view, int count, string reason)
    {
        badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        text.Text = count.ToString(CultureInfo.InvariantCulture);
        AutomationProperties.SetName(tab, count > 0 ? $"{view}, {count} {reason}" : view);
    }

    private void ShowSelection()
    {
        var tile = SelectedTile;
        Inspector.Visibility = tile == null ? Visibility.Collapsed : Visibility.Visible;
        MapDetails.Visibility = tile?.Map != null ? Visibility.Visible : Visibility.Collapsed;
        PresetDetails.Visibility = tile is { Map: null } ? Visibility.Visible : Visibility.Collapsed;
        if (tile?.Map is { } map) MapDetails.Show(shell, coverage!.Index, map);
        else if (tile?.Preset is { } preset) PresetDetails.Show(shell, coverage!, preset);
    }

    // Each view opens on the tile it was left on.
    private void Remember()
    {
        if (SelectedTile is not { } tile) return;
        if (tile.Map == null) library.Select(tile.Preset!);
        else if (shell.Settings.Current.Realm != tile.Key) shell.Settings.Change(s => s with { Realm = tile.Key });
    }

    // Switches the board between maps and presets, on the named tile when there is one, and remembers both.
    private void ShowView(bool presets, string? focus = null)
    {
        Display(presets, focus);
        if (shell.Settings.Current.PresetsView != presets) shell.Settings.Change(s => s with { PresetsView = presets });
        if (focus != null) Remember();
    }

    // Shows a view without its search, on the named tile or on the one remembered for it.
    private void Display(bool presets, string? focus)
    {
        syncing = true;
        (presets ? PresetsTab : MapsTab).IsChecked = true;
        Search.Clear();
        Tiles.ItemsSource = null;
        syncing = false;
        Refresh(focus);
    }

    private void ViewChanged(object sender, RoutedEventArgs e)
    {
        if (syncing || library == null) return;
        var presets = ShowsPresets;
        shell.Settings.Change(s => s with { PresetsView = presets });
        // The selection follows across views: a map opens on its preset, and a preset on a map that uses it.
        var from = SelectedTile?.Preset;
        var focus = from == null ? null : presets ? from.RelativePath
            : coverage?.Maps.FirstOrDefault(m => coverage.Index.Assignment(m.Name) is { IsFallback: false } result && result.Preset == from)?.Name;
        Refresh(focus);
        if (focus != null) Remember();
    }

    private void PackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || PackList.SelectedItem is not PackEntry entry || library == null)
            return;
        library.Activate(entry.Pack.Id);
        LoadPack();
        RefreshStatus();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!syncing && library != null) Refresh();
    }

    private void TileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || library == null) return;
        Remember();
        ShowSelection();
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
        SetupDot.Fill = (Brush)FindResource(game == null || shell.DetectionError != null ? "Danger" : "Warning");
        SettingsButton.ToolTip = issue;
        AutomationProperties.SetName(SettingsButton, issue == null ? "Settings" : "Settings, " + issue);

        var missing = shell.Audit.ForPack(library.Active.Id).Missing.Length;
        var label = missing == 1 ? "1 missing effect" : $"{missing} missing effects";
        PackEffectsButton.Visibility = missing > 0 ? Visibility.Visible : Visibility.Collapsed;
        PackEffectsButton.Content = missing.ToString(CultureInfo.InvariantCulture);
        PackEffectsButton.ToolTip = ready ? label + ". Install them from the ReShade catalog." : label;
        AutomationProperties.SetName(PackEffectsButton, label);
        if (IsVisible) ShowSelection();
    }

    private void SettingsClick(object sender, RoutedEventArgs e) => shell.OpenSettings(SetupDot.Visibility == Visibility.Visible ? 1 : 0);
    private void DetectionClick(object sender, RoutedEventArgs e) => shell.OpenDetection();
    private async void RenameClick(object sender, RoutedEventArgs e)
    {
        var pack = library.Active;
        var name = await Dialog.AskAsync(shell, "Rename pack", "Pack name", pack.Name);
        if (name == null)
            return;
        shell.Guard(() => { library.Rename(pack.Id, name); Updated(); });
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
                ShowView(coverage.Uncovered.Length == 0);
        }
        catch (Exception ex) { shell.Report(ex.Message); }
        finally { ImportButton.IsEnabled = true; }
    }

    // The tour explains the board on its first map, then returns the view and the tile the user had.
    internal void EnterTour() => Display(false, coverage?.Maps.FirstOrDefault()?.Name);
    internal void LeaveTour() => Display(shell.Settings.Current.PresetsView, null);

    // The part of the page a tour step points at with the area it leaves lit, or nothing when the page does not show that part.
    internal (FrameworkElement Lit, FrameworkElement Part)? TourTarget(TourStop stop) => stop switch
    {
        TourStop.Selector => Whole(SelectorNav),
        TourStop.Detection => Whole(DetectionNav),
        TourStop.Packs => Whole(PacksArea),
        TourStop.TileName => TilePart(Tiles.Items.OfType<Tile>().FirstOrDefault(), tile => tile.NamePart),
        TourStop.TilePreset => TilePart(Tiles.Items.OfType<Tile>().FirstOrDefault(), tile => tile.CaptionPart),
        TourStop.DefaultTile => TilePart(Tiles.Items.OfType<Tile>().FirstOrDefault(t => t.Dimmed), tile => tile),
        TourStop.PresetChoice => Whole(MapDetails.PresetChoice),
        TourStop.Preview => Whole(MapDetails.PreviewAction),
        TourStop.Views => Whole(ViewSwitch),
        _ => Whole(SettingsButton)
    };

    private static (FrameworkElement, FrameworkElement)? Whole(FrameworkElement element) => element.IsVisible ? (element, element) : null;

    private (FrameworkElement, FrameworkElement)? TilePart(Tile? tile, Func<MapTile, FrameworkElement?> part) =>
        tile != null && Tiles.ItemContainerGenerator.ContainerFromItem(tile) is ListBoxItem item && Descendant<MapTile>(item) is { } face && part(face) is { IsVisible: true } target
            ? (item, target) : null;

    private static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (Descendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
