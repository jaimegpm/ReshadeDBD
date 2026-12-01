using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using ReshadeDBD.Controls;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public partial class MapAssignmentsView : UserControl
{
    public sealed record Choice(string Name, string? Path)
    {
        public override string ToString() => Name;
    }

    // One map in the list. Choosing a preset saves it at once and refreshes what every map resolves to.
    public sealed class MapRow(MapAssignmentsView owner, SearchMap map, Choice[] choices, Choice choice) : INotifyPropertyChanged
    {
        private Choice choice = choice;
        public SearchMap Map { get; } = map;
        public string Name => Map.Name;
        public Choice[] Choices { get; } = choices;
        public string? Photo { get; private set; }
        public string Resolved { get; private set; } = "";
        public event PropertyChangedEventHandler? PropertyChanged;

        public Choice Choice
        {
            get => choice;
            set
            {
                if (value == null || value == choice) return;
                choice = value;
                owner.Assign(this);
            }
        }

        public void Update(SelectorResult? result, string? photo)
        {
            Photo = photo;
            var uses = result == null ? "No preset" : result.IsFallback ? "Pack default, " + result.Preset.Name : result.Preset.Name;
            Resolved = Map.Parent == null ? "Uses " + uses : $"Part of {Map.Parent}  ·  uses {uses}";
            PropertyChanged?.Invoke(this, new(nameof(Photo)));
            PropertyChanged?.Invoke(this, new(nameof(Resolved)));
        }
    }

    private MainWindow? shell;
    private MapRow[] rows = [];
    private bool syncing;
    public MapAssignmentsView() => InitializeComponent();

    public void Open(MainWindow window)
    {
        shell = window;
        syncing = true;
        var library = shell.Library;
        var pack = library.Active;
        var presets = library.Presets(pack);
        var index = new SelectorIndex(library, pack);
        Packs.ItemsSource = library.Packs;
        Packs.SelectedItem = pack;
        Fallback.ItemsSource = presets;
        Fallback.SelectedItem = index.Fallback;
        var choices = new List<Choice> { new("Automatic", null), new("Pack default", "") };
        choices.AddRange(presets.Select(p => new Choice(Path.ChangeExtension(p.RelativePath, null), p.RelativePath)));
        var options = choices.ToArray();
        rows = index.Maps.Select(m => new MapRow(this, m, options,
            options.FirstOrDefault(c => c.Path == pack.MapAssignments.GetValueOrDefault(m.Name)) ?? options[0])).ToArray();
        Resolve(index);
        syncing = false;
        ShowRows();
    }

    private void Resolve(SelectorIndex index)
    {
        var pack = shell!.Library.Active;
        foreach (var row in rows)
            row.Update(index.Assignment(row.Name), shell.Library.MapPhoto(pack, row.Name) ?? row.Map.Album?.Images.FirstOrDefault());
    }

    private void ShowRows()
    {
        var text = Filter.Text.Trim();
        var visible = text.Length == 0 ? rows : rows.Where(r => r.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            r.Map.Parent?.Contains(text, StringComparison.OrdinalIgnoreCase) == true).ToArray();
        Maps.ItemsSource = visible;
        var assigned = rows.Count(r => r.Choice.Path != null);
        MapCount.Text = $"{rows.Length} maps  ·  {assigned} chosen by hand, the rest automatic";
        NoMaps.Text = $"No maps match \"{text}\"";
        NoMaps.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Assign(MapRow row)
    {
        if (syncing || shell == null) return;
        shell.Guard(() =>
        {
            shell.Library.Assign(row.Name, row.Choice.Path);
            Resolve(new SelectorIndex(shell.Library, shell.Library.Active));
            ShowRows();
        });
    }

    private void FilterChanged(object sender, TextChangedEventArgs e) { if (shell != null) ShowRows(); }

    private void PackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || shell == null || Packs.SelectedItem is not Pack pack) return;
        shell.Library.Activate(pack.Id);
        shell.LibraryPage.Reload();
        Open(shell);
    }

    private void FallbackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || shell == null || Fallback.SelectedItem is not Preset p) return;
        shell.Library.SetFallback(p.RelativePath);
        Open(shell);
    }

    private void AddMap(object sender, RoutedEventArgs e)
    {
        if (shell == null) return;
        var name = Dialog.Ask(shell, "Add map", "Map name", "", "Add")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        var existing = rows.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        shell.Guard(() =>
        {
            if (existing == null) shell.Library.AddMap(name);
            Open(shell);
            Filter.Text = existing?.Name ?? name;
        });
    }

    private void PhotoMenu(object sender, RoutedEventArgs e)
    {
        if (shell == null || sender is not Button { DataContext: MapRow row } button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        var choose = new MenuItem { Header = "Choose thumbnail" };
        Ui.SetIcon(choose, (Geometry)FindResource("IconImage"));
        choose.Click += (_, _) => ChooseImage(row);
        var reset = new MenuItem { Header = "Use album photo", IsEnabled = shell.Library.MapPhoto(shell.Library.Active, row.Name) != null };
        Ui.SetIcon(reset, (Geometry)FindResource("IconReset"));
        reset.Click += (_, _) => shell.Guard(() => { shell.Library.SetPhoto(row.Name, null); Resolve(new SelectorIndex(shell.Library, shell.Library.Active)); });
        menu.Items.Add(choose);
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }

    private void ChooseImage(MapRow row)
    {
        if (shell == null) return;
        var dialog = new OpenFileDialog { Title = "Choose a thumbnail for " + row.Name, Filter = "Map images|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(shell) != true) return;
        shell.Guard(() => { shell.Library.SetPhoto(row.Name, dialog.FileName); Resolve(new SelectorIndex(shell.Library, shell.Library.Active)); });
    }
}
