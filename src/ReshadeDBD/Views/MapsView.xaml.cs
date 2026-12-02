using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ReshadeDBD.Controls;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

// The preset each map of the active pack uses, with the maps and presets that still need a decision.
public partial class MapsView : UserControl
{
    public sealed record Choice(string Name, string? Path)
    {
        public override string ToString() => Name;
    }
    public sealed record TileEntry(SearchMap Map, string Caption, string? Photo, bool Waiting)
    {
        public string Name => Map.Name;
        public string Label => $"{Name}, {Caption}{(Waiting ? ", needs a preset" : "")}";
    }
    public sealed record QueueEntry(Preset Preset, SearchMap? Suggestion)
    {
        public string Name => Preset.Name;
        public string Guess => Suggestion == null ? "" : "Maybe " + Suggestion.Name;
        public string Label => Suggestion == null ? Name : $"{Name}, maybe {Suggestion.Name}";
        public Visibility GuessVisibility => Suggestion == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private const double NarrowestTile = 144;
    private MainWindow shell = null!;
    private PackCoverage coverage = null!;
    private Choice[] choices = [];
    private bool syncing;
    // The map changed last, which stays listed among the waiting maps so the next choice never lands on another map.
    private string? kept;
    private string? scene;
    private TileEntry? SelectedTile => Tiles.SelectedItem as TileEntry;
    private QueueEntry? Candidate => Queue.SelectedItem as QueueEntry;

    public MapsView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && shell != null) ShowMap();
            else ShowScene(null);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || Candidate == null || Choices.IsDropDownOpen || Fallback.IsDropDownOpen) return;
            Queue.SelectedItem = null;
            e.Handled = true;
        };
    }

    // Opens on the maps that wait for a preset when there are any, optionally ready to link one preset.
    public void Open(MainWindow window, Preset? link)
    {
        shell = window;
        Message.Visibility = Visibility.Collapsed;
        kept = null;
        syncing = true;
        Filter.Clear();
        Tiles.ItemsSource = null;
        syncing = false;
        Load(null, link?.RelativePath, chooseFilter: true, reveal: true);
    }

    public void Reload() => Load(SelectedTile?.Name, Candidate?.Preset.RelativePath);

    public void Show(Severity severity, string title, string message = "") => Message.Show(severity, title, message);

    private void Load(string? map, string? preset, bool chooseFilter = false, bool reveal = false)
    {
        var library = shell.Library;
        var pack = library.Active;
        var presets = library.Presets(pack);
        coverage = new PackCoverage(library, pack);
        choices = [new("Automatic", null), new("Pack default", ""), .. presets.Select(p => new Choice(Path.ChangeExtension(p.RelativePath, null), p.RelativePath))];
        var queue = coverage.Unlinked.Select(p => new QueueEntry(p, coverage.Suggest(p))).ToArray();
        var candidate = queue.FirstOrDefault(q => q.Preset.RelativePath == preset);
        syncing = true;
        TitleText.Text = pack.Name + " maps";
        WaitingFilter.Content = $"Need a preset  {coverage.Uncovered.Length}";
        AllFilter.Content = $"All  {coverage.Index.Maps.Length}";
        if (chooseFilter) (coverage.Uncovered.Length > 0 ? WaitingFilter : AllFilter).IsChecked = true;
        Fallback.ItemsSource = presets;
        Fallback.SelectedItem = coverage.Index.Fallback;
        Choices.ItemsSource = choices;
        Queue.ItemsSource = queue;
        Queue.SelectedItem = candidate;
        QueuePanel.Visibility = queue.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        syncing = false;
        ShowTiles(map ?? candidate?.Suggestion?.Name, reveal);
    }

    // Lists the maps of the current filter and keeps the named one selected, or its place in the list once it has left the filter.
    private void ShowTiles(string? select, bool reveal = false)
    {
        var index = coverage.Index;
        var query = MapCatalog.Normalize(Filter.Text);
        if (reveal && select != null && WaitingFilter.IsChecked == true && coverage.Uncovered.All(m => m.Name != select))
        {
            syncing = true;
            AllFilter.IsChecked = true;
            syncing = false;
        }
        var waiting = WaitingFilter.IsChecked == true;
        var uncovered = coverage.Uncovered.ToHashSet();
        var tiles = index.Maps.Where(m => !waiting || uncovered.Contains(m) || m.Name == kept)
            .Where(m => query.Length == 0 || m.Keys.Any(k => k.Contains(query, StringComparison.Ordinal)) ||
                m.Parent != null && MapCatalog.Normalize(m.Parent).Contains(query, StringComparison.Ordinal))
            .Select(m => new TileEntry(m, index.Assignment(m.Name) is { IsFallback: false } own ? own.Preset.Name : "Pack default",
                index.Assignment(m.Name)?.Photo ?? m.Album?.Images.FirstOrDefault(), uncovered.Contains(m))).ToArray();
        var place = Math.Clamp(Tiles.SelectedIndex, 0, Math.Max(0, tiles.Length - 1));
        syncing = true;
        Tiles.ItemsSource = tiles;
        Tiles.SelectedItem = tiles.FirstOrDefault(t => t.Name == select) ?? tiles.ElementAtOrDefault(place);
        syncing = false;
        if (SelectedTile != null) Tiles.ScrollIntoView(SelectedTile);
        var settled = waiting && uncovered.Count == 0;
        BulkRow.Visibility = waiting && tiles.Any(t => t.Waiting) ? Visibility.Visible : Visibility.Collapsed;
        BulkText.Text = $"These maps use {index.Fallback?.Name}, the pack default.";
        NoTiles.Visibility = tiles.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoTilesIcon.Data = (Geometry)FindResource(settled ? "IconSuccess" : "IconSearch");
        NoTilesText.Text = settled ? "Every map has a preset or keeps the pack default" : $"No maps match \"{Filter.Text.Trim()}\"";
        ShowMap();
    }

    private void ShowMap()
    {
        var tile = SelectedTile;
        MapPanel.IsEnabled = tile != null;
        SceneMap.Text = MapName.Text = tile?.Name ?? "No map selected";
        MapStatus.Text = "";
        syncing = true;
        Choices.SelectedItem = null;
        if (tile != null)
        {
            var result = coverage.Index.Assignment(tile.Name);
            var uses = result == null ? "no preset" : result.IsFallback ? "the pack default, " + result.Preset.Name : result.Preset.Name;
            MapStatus.Text = tile.Map.Parent == null ? "Uses " + uses : $"Part of {tile.Map.Parent}  ·  uses {uses}";
            var saved = shell.Library.Active.MapAssignments.GetValueOrDefault(tile.Name);
            Choices.SelectedItem = choices.FirstOrDefault(c => string.Equals(c.Path, saved, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
        }
        syncing = false;
        ShowScene(IsVisible ? tile?.Map.Album?.Images.FirstOrDefault() ?? tile?.Photo : null);
        ShowActions();
    }

    // Decodes the large photo only when the scene changes, and releases it while the page is hidden.
    private void ShowScene(string? photo)
    {
        if (photo == scene) return;
        scene = photo;
        Scene.Background = null;
        if (photo != null) shell.Guard(() => Scene.Background = new ImageBrush(MapThumbnail.Load(photo, MapThumbnail.SceneWidth)) { Stretch = Stretch.UniformToFill });
    }

    // The preview and the link act on the preset being linked, or on the preset the selected map already uses.
    private void ShowActions()
    {
        var tile = SelectedTile;
        var candidate = Candidate?.Preset;
        var preset = candidate ?? (tile == null ? null : coverage.Index.Assignment(tile.Name)?.Preset);
        var ready = shell.Game?.Configured == true;
        ScenePreset.Text = preset?.Name ?? "No preset";
        PreviewButton.IsEnabled = ready && preset != null && tile?.Map.Album != null;
        PreviewButton.ToolTip = !ready ? "Set up ReShade to preview presets" : tile?.Map.Album == null ? "This map has no photos to preview" : "Open this map with real ReShade effects";
        LinkButton.IsEnabled = candidate != null && tile != null;
        LinkButton.Content = candidate == null ? "Select a preset" : tile == null ? "Select a map" : "Link to " + tile.Name;
        StandaloneButton.IsEnabled = candidate != null;
    }

    private void MapChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && shell != null) ShowMap();
    }

    private void QueueChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || shell == null) return;
        if (Candidate?.Suggestion is { } guess && SelectedTile?.Name != guess.Name) ShowTiles(guess.Name, reveal: true);
        else ShowActions();
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (syncing || shell == null) return;
        if (sender is RadioButton) kept = null;
        ShowTiles(SelectedTile?.Name);
    }

    private void ChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || SelectedTile is not { } tile || Choices.SelectedItem is not Choice choice) return;
        kept = tile.Name;
        shell.Guard(() => shell.Library.Assign(tile.Name, choice.Path));
        Reload();
    }

    private void LinkClick(object sender, RoutedEventArgs e)
    {
        if (SelectedTile is not { } tile || Candidate is not { } candidate) return;
        kept = tile.Name;
        shell.Guard(() => shell.Library.Assign(tile.Name, candidate.Preset.RelativePath));
        Load(tile.Name, null);
        FocusList();
    }

    private void StandaloneClick(object sender, RoutedEventArgs e)
    {
        if (Candidate is not { } candidate) return;
        shell.Guard(() => shell.Library.SetStandalone(candidate.Preset.RelativePath));
        Load(SelectedTile?.Name, null);
        FocusList();
    }

    // The link buttons disable themselves after acting, so focus moves to the list the user continues from.
    private void FocusList() => (Queue.HasItems ? Queue : Tiles).Focus();

    private void KeepDefaults(object sender, RoutedEventArgs e)
    {
        var listed = Tiles.Items.OfType<TileEntry>().Where(t => t.Waiting).Select(t => t.Name).ToArray();
        kept = null;
        shell.Guard(() => shell.Library.KeepDefault(listed));
        Reload();
    }

    private void FallbackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || Fallback.SelectedItem is not Preset preset) return;
        shell.Guard(() => shell.Library.SetFallback(preset.RelativePath));
        Reload();
    }

    private async void AddMap(object sender, RoutedEventArgs e)
    {
        var name = (await Dialog.AskAsync(shell, "Add map", "Map name", "", "Add"))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        var existing = coverage.Index.Maps.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            shell.Guard(() => shell.Library.AddMap(name));
            if (!shell.Library.Active.CustomMaps.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        }
        syncing = true;
        Filter.Clear();
        syncing = false;
        Load(existing?.Name ?? name, Candidate?.Preset.RelativePath, reveal: true);
    }

    private void PhotoMenu(object sender, RoutedEventArgs e)
    {
        if (SelectedTile is not { } tile) return;
        var library = shell.Library;
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom };
        var choose = new MenuItem { Header = "Choose thumbnail" };
        Ui.SetIcon(choose, (Geometry)FindResource("IconImage"));
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "Choose a thumbnail for " + tile.Name, Filter = "Map images|*.jpg;*.jpeg;*.png;*.bmp" };
            if (dialog.ShowDialog(shell) != true) return;
            shell.Guard(() => library.SetPhoto(tile.Name, dialog.FileName));
            scene = null;
            Reload();
        };
        var reset = new MenuItem { Header = "Use album photo", IsEnabled = library.MapPhoto(library.Active, tile.Name) != null };
        Ui.SetIcon(reset, (Geometry)FindResource("IconReset"));
        reset.Click += (_, _) =>
        {
            shell.Guard(() => library.SetPhoto(tile.Name, null));
            scene = null;
            Reload();
        };
        menu.Items.Add(choose);
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }

    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        var preset = Candidate?.Preset ?? (SelectedTile == null ? null : coverage.Index.Assignment(SelectedTile.Name)?.Preset);
        if (preset != null && SelectedTile?.Map.Album is { } album) shell.OpenPreview(preset, album);
    }

    private void Back(object sender, RoutedEventArgs e) => shell.OpenLibrary();

    // Tiles share each row evenly, so the grid always ends flush with its card.
    private void TilePanelSized(object sender, SizeChangedEventArgs e)
    {
        var panel = (WrapPanel)sender;
        if (!e.WidthChanged || e.NewSize.Width <= 0) return;
        var columns = Math.Max(1, (int)(e.NewSize.Width / NarrowestTile));
        panel.ItemWidth = Math.Floor(e.NewSize.Width / columns);
        panel.ItemHeight = Math.Round(panel.ItemWidth * 9 / 16);
    }
}
