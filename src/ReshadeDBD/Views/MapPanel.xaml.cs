using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using ReshadeDBD.Controls;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

// The selected map of the board: its photos, the preset it uses and what that preset can do.
public partial class MapPanel : UserControl
{
    private MainWindow shell = null!;
    private SearchMap map = null!;
    // Raised after a choice that changes what the board shows.
    public event Action? Changed;
    internal FrameworkElement PresetChoice => Choices;
    internal FrameworkElement PreviewAction => Actions.PreviewButton;

    public MapPanel()
    {
        InitializeComponent();
        Choices.Assigned += () => Changed?.Invoke();
    }

    public void Show(MainWindow window, SelectorIndex index, SearchMap shown)
    {
        shell = window;
        map = shown;
        var result = index.Assignment(map.Name);
        var custom = shell.Library.MapPhoto(shell.Library.Active, map.Name);
        Stage.Photos = map.Album?.Images ?? (custom == null ? [] : [custom]);
        MapName.Text = map.Name;
        MapStatus.Text = result == null ? "" : result.IsFallback ? "Uses the pack default, " + result.Preset.Name : "Uses " + result.Preset.Name;
        Choices.Show(shell, map.Name);
        var places = index.Maps.Count(m => m.Parent == map.Name);
        LocationsButton.Visibility = places > 0 ? Visibility.Visible : Visibility.Collapsed;
        LocationsButton.Content = places == 1 ? "1 location inside" : $"{places} locations inside";
        Actions.Show(shell, result?.Selection(SearchMode.Map), map.Album);
    }

    // Each location follows its realm until it gets a preset of its own.
    private async void LocationsClick(object sender, RoutedEventArgs e)
    {
        var realm = map;
        var rows = new StackPanel();
        void Describe()
        {
            var index = new SelectorIndex(shell.Library, shell.Library.Active);
            foreach (SettingRow row in rows.Children) row.Description = "Uses " + index.Assignment(row.Header)?.Preset.Name;
        }
        foreach (var place in new SelectorIndex(shell.Library, shell.Library.Active).Maps.Where(m => m.Parent == realm.Name))
        {
            var box = new MapPresetBox { Width = 210 };
            box.Show(shell, place.Name);
            box.Assigned += Describe;
            rows.Children.Add(new SettingRow { Header = place.Name, Content = box });
        }
        Describe();
        await shell.Modal.ShowAsync(new(realm.Name, rows) { Eyebrow = "LOCATIONS", Width = 560 });
        Changed?.Invoke();
    }

    private void PhotoMenu(object sender, RoutedEventArgs e)
    {
        var library = shell.Library;
        var name = map.Name;
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom };
        var choose = new MenuItem { Header = "Choose tile photo" };
        Ui.SetIcon(choose, (Geometry)FindResource("IconImage"));
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "Choose a photo for " + name, Filter = "Map images|*.jpg;*.jpeg;*.png;*.bmp" };
            if (dialog.ShowDialog(shell) != true) return;
            shell.Guard(() => library.SetPhoto(name, dialog.FileName));
            Changed?.Invoke();
        };
        var reset = new MenuItem { Header = "Use album photo", IsEnabled = library.MapPhoto(library.Active, name) != null };
        Ui.SetIcon(reset, (Geometry)FindResource("IconReset"));
        reset.Click += (_, _) =>
        {
            shell.Guard(() => library.SetPhoto(name, null));
            Changed?.Invoke();
        };
        menu.Items.Add(choose);
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }
}
