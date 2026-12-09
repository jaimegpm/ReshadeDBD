using System.Windows;
using System.Windows.Controls;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

// The selected preset of the board: photos of any map, the maps that use it and what it can do.
public partial class PresetPanel : UserControl
{
    private sealed record MapOption(SearchMap Map)
    {
        public override string ToString() => Map.Parent == null ? Map.Name : $"{Map.Name}  ·  {Map.Parent}";
    }

    private const int MostNames = 3;
    private MainWindow shell = null!;
    private Preset preset = null!;
    private SearchMap? guess;
    private bool syncing;
    // Raised after a choice that changes what the board shows.
    public event Action? Changed;

    public PresetPanel()
    {
        InitializeComponent();
        MapBox.Chosen += () =>
        {
            if (MapBox.SelectedItem is MapOption option) Link(option.Map);
        };
    }

    public void Show(MainWindow window, PackCoverage coverage, Preset shown)
    {
        shell = window;
        var library = shell.Library;
        var index = coverage.Index;
        var same = preset?.RelativePath == shown.RelativePath;
        preset = shown;
        PresetTitle.Text = preset.Name;
        FileLabel.Text = library.Active.Name + "  /  " + preset.RelativePath;
        FileLabel.ToolTip = preset.FilePath;

        var places = coverage.Places(preset);
        var fallback = preset == index.Fallback;
        var unlinked = coverage.Unlinked.Contains(preset);
        var general = library.Active.StandalonePresets.Contains(preset.RelativePath, StringComparer.OrdinalIgnoreCase);
        guess = unlinked ? coverage.Suggest(preset) : null;
        Usage.Text = places.Length > MostNames ? $"Used on {places.Length} maps" : places.Length > 0 ? "Used on " + string.Join(", ", places.Select(m => m.Name))
            : fallback ? "The pack default, for menus and maps without a preset" : unlinked ? "No map uses this preset yet" : general ? "A general preset, used on no map" : "No map uses this preset";
        UsageIcon.Visibility = Visible(unlinked);
        GuessButton.Visibility = Visible(guess != null);
        GuessButton.Content = "Link to " + guess?.Name;
        StandaloneButton.Visibility = Visible(unlinked);
        DefaultButton.Visibility = Visible(!fallback);

        syncing = true;
        MapBox.ItemsSource = index.Maps.Select(m => new MapOption(m)).ToArray();
        MapBox.SelectedItem = null;
        RealmBox.ItemsSource = library.Maps;
        // A preset keeps the photos the user chose for it, and a newly selected one opens on its own map.
        if (!same || RealmBox.SelectedItem == null)
            RealmBox.SelectedItem = places.Select(m => m.Album).FirstOrDefault(a => a != null) ?? preset.Map ??
                library.Maps.FirstOrDefault(m => m.Name == shell.Settings.Current.Realm) ?? library.Maps.FirstOrDefault();
        syncing = false;
        ShowScene();
    }

    private static Visibility Visible(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowScene()
    {
        var realm = RealmBox.SelectedItem as Realm;
        Stage.Photos = realm?.Images ?? [];
        Actions.Show(shell, new(preset), realm);
    }

    private void RealmChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing) ShowScene();
    }

    private void LinkGuess(object sender, RoutedEventArgs e)
    {
        if (guess != null) Link(guess);
    }

    private void Link(SearchMap map)
    {
        shell.Guard(() => shell.Library.Assign(map.Name, preset.RelativePath));
        Changed?.Invoke();
    }

    private void StandaloneClick(object sender, RoutedEventArgs e)
    {
        shell.Guard(() => shell.Library.SetStandalone(preset.RelativePath));
        Changed?.Invoke();
    }

    private void DefaultClick(object sender, RoutedEventArgs e)
    {
        shell.Guard(() => shell.Library.SetFallback(preset.RelativePath));
        Changed?.Invoke();
    }
}
