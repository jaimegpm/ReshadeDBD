using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public partial class MapAssignmentsView : UserControl
{
    private sealed record Choice(string Name, string? Path)
    {
        public override string ToString() => Name;
    }

    private MainWindow? shell;
    private SelectorIndex? index;
    private bool syncing;
    public MapAssignmentsView() => InitializeComponent();

    public void Open(MainWindow window, string? name = null)
    {
        shell = window;
        syncing = true;
        var library = shell.Library;
        var pack = library.Active;
        var presets = library.Presets(pack);
        var selected = name ?? (Maps.SelectedItem as SearchMap)?.Name;
        index = new SelectorIndex(library, pack);
        Packs.ItemsSource = library.Packs;
        Packs.SelectedItem = pack;
        Fallback.ItemsSource = presets;
        Fallback.SelectedItem = index.Fallback;
        Maps.ItemsSource = index.Maps;
        Maps.SelectedItem = index.Maps.FirstOrDefault(m => m.Name == selected) ?? index.Maps.FirstOrDefault();
        var choices = new List<Choice> { new("Automatic assignment", null), new("Always use pack default", "") };
        choices.AddRange(presets.Select(p => new Choice(Path.ChangeExtension(p.RelativePath, null), p.RelativePath)));
        Files.ItemsSource = choices;
        syncing = false;
        ShowMap();
    }

    private void ShowMap()
    {
        if (shell == null || Maps.SelectedItem is not SearchMap map) return;
        syncing = true;
        var pack = shell.Library.Active;
        Files.SelectedItem = Files.Items.Cast<Choice>().FirstOrDefault(c => c.Path == pack.MapAssignments.GetValueOrDefault(map.Name));
        Resolved.Text = "Uses " + (index?.Assignment(map.Name)?.Detail ?? "no preset");
        ResetImage.IsEnabled = shell.Library.MapPhoto(pack, map.Name) != null;
        syncing = false;
    }

    private void PackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || shell == null || Packs.SelectedItem is not Pack pack) return;
        shell.Library.Activate(pack.Id);
        shell.LibraryPage.Reload();
        Open(shell);
    }
    private void MapChanged(object sender, SelectionChangedEventArgs e) { if (!syncing) ShowMap(); }
    private void FallbackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || shell == null || Fallback.SelectedItem is not Preset p) return;
        shell.Library.SetFallback(p.RelativePath);
        Open(shell);
    }
    private void FileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || shell == null || Maps.SelectedItem is not SearchMap map || Files.SelectedItem is not Choice choice) return;
        shell.Library.Assign(map.Name, choice.Path);
        Open(shell);
    }
    private void AddMap(object sender, RoutedEventArgs e)
    {
        if (shell == null) return;
        var name = InputDialog.Ask(shell, "Add map", "Map name", "", "Add")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        var existing = index?.Maps.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        shell.Guard(() =>
        {
            if (existing == null) shell.Library.AddMap(name);
            Open(shell, existing?.Name ?? name);
        });
    }
    private void ChooseImage(object sender, RoutedEventArgs e)
    {
        if (shell == null || Maps.SelectedItem is not SearchMap map) return;
        var dialog = new OpenFileDialog { Title = "Choose a map thumbnail", Filter = "Map images|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(shell) != true) return;
        shell.Guard(() => { shell.Library.SetPhoto(map.Name, dialog.FileName); Open(shell); });
    }
    private void ResetPhoto(object sender, RoutedEventArgs e)
    {
        if (shell == null || Maps.SelectedItem is not SearchMap map) return;
        shell.Guard(() => { shell.Library.SetPhoto(map.Name, null); Open(shell); });
    }
}
