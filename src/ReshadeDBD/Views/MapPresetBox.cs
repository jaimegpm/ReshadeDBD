using ReshadeDBD.Controls;

namespace ReshadeDBD.Views;

// Chooses the preset a map uses in the active pack and saves the choice at once.
public sealed class MapPresetBox : ChoiceBox
{
    private sealed record Choice(string Name, string? Path)
    {
        public override string ToString() => Name;
    }

    private MainWindow? shell;
    private string? map;
    public event Action? Assigned;

    public MapPresetBox() => Chosen += Save;

    public void Show(MainWindow window, string name)
    {
        shell = window;
        map = name;
        var pack = window.Library.Active;
        Choice[] choices = [new("Automatic", null), new("Pack default", ""),
            .. window.Library.Presets(pack).Select(p => new Choice(Path.ChangeExtension(p.RelativePath, null), p.RelativePath))];
        var saved = pack.MapAssignments.GetValueOrDefault(name);
        ItemsSource = choices;
        SelectedItem = choices.FirstOrDefault(c => string.Equals(c.Path, saved, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
    }

    private void Save()
    {
        if (shell == null || map == null || SelectedItem is not Choice choice) return;
        shell.Guard(() => shell.Library.Assign(map, choice.Path));
        Assigned?.Invoke();
    }
}
