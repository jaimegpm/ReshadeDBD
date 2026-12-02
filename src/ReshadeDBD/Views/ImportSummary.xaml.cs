using System.Windows;
using System.Windows.Controls;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

// What an imported pack matched on its own and what is left to review, shown once after the import.
public partial class ImportSummary : UserControl
{
    public sealed record MapEntry(string Name, string? Photo);
    public sealed record PresetEntry(string Name, string Guess);

    private const int MostMaps = 10, MostPresets = 4;
    private const double DialogWidth = 560;

    private ImportSummary(PackCoverage coverage)
    {
        InitializeComponent();
        var index = coverage.Index;
        Matched.Text = $"{coverage.Own} of {coverage.Maps.Length} maps matched a preset by name.";
        Share.Value = coverage.Own;
        Share.Maximum = coverage.Maps.Length;

        var maps = coverage.Uncovered;
        MapsSection.Visibility = maps.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MapsTitle.Text = $"{Count(maps.Length, "map")} will use {index.Fallback?.Name}";
        Maps.ItemsSource = maps.Take(MostMaps).Select(m => new MapEntry(m.Name, index.Assignment(m.Name)?.Photo)).ToArray();
        ShowRest(MoreMaps, maps.Length - MostMaps);

        var presets = coverage.Unlinked;
        PresetsSection.Visibility = presets.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PresetsTitle.Text = presets.Length == 1 ? "1 preset needs a map" : $"{presets.Length} presets need a map";
        Presets.ItemsSource = presets.Take(MostPresets).Select(p => new PresetEntry(p.Name, coverage.Suggest(p) is { } guess ? "Maybe " + guess.Name : "")).ToArray();
        ShowRest(MorePresets, presets.Length - MostPresets);
    }

    // Returns true when the user chooses to review the pack now.
    public static Task<bool> ReviewAsync(MainWindow shell, Pack pack, PackCoverage coverage) =>
        Dialog.OfferAsync(shell, pack.Name + " is ready", new ImportSummary(coverage), "Review " + Count(coverage.Attention, "item"), DialogWidth);

    private static string Count(int number, string noun) => number == 1 ? "1 " + noun : $"{number} {noun}s";

    private static void ShowRest(TextBlock label, int rest)
    {
        label.Visibility = rest > 0 ? Visibility.Visible : Visibility.Collapsed;
        label.Text = $"and {rest} more";
    }
}
