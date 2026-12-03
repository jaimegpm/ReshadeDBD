using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ReshadeDBD.Library;
using ReshadeDBD.Market;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class MarketSubmit : UserControl
{
    private readonly MarketView market;
    private readonly Dictionary<string, int> assignments = [];
    private SubmissionFolder? folder;
    private bool syncing;
    internal MarketSubmit(MarketView market)
    {
        this.market = market;
        InitializeComponent();
        Map.ItemsSource = market.Directory.Maps;
    }

    private void RelationshipChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourceTitle != null) SourceTitle.Text = Relation.SelectedIndex == 1 ? "Original creator link (required)" : "Creator link (optional)";
    }
    internal void FocusFirst() => Choose.Focus();
    internal void UpdateAvailability()
    {
        var paused = market.Snapshot is { Catalog.IntakeOrigin: null };
        Submit.Content = paused ? "Save draft" : "Submit for review";
        if (paused) Availability.Show(ReshadeDBD.Controls.Severity.Info, "Submissions are currently paused", "Save a draft on this PC and resume it from My submissions when the Market opens.");
        else Availability.Close();
    }
    internal void Revise(SubmissionReceipt receipt)
    {
        Clear();
        if (receipt.Draft is not { } draft) return;
        PackName.Text = draft.Title;
        Creator.Text = draft.CreatorName;
        SourceUrl.Text = draft.SourceUrl ?? "";
        Relation.SelectedIndex = draft.Relationship == "self" ? 0 : 1;
    }

    private async void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder of ReShade presets" };
        if (dialog.ShowDialog(market.Shell) != true) return;
        await market.Run(async token =>
        {
            var scan = await Task.Run(() => SubmissionFolder.Read(dialog.FolderName, token), token);
            token.ThrowIfCancellationRequested();
            Use(scan);
        }, "Checking preset files...");
    }

    private void Use(SubmissionFolder scan)
    {
        var suggestTitle = folder == null ? PackName.Text.Length == 0 : PackName.Text == Path.GetFileName(folder.Folder);
        folder = scan;
        FolderName.Text = Path.GetFileName(scan.Folder);
        FolderCount.Text = $"{scan.Files.Length} presets, {scan.Total / 1024d:0.#} KiB, {scan.Excluded} other files excluded";
        if (suggestTitle) PackName.Text = FolderName.Text;
        assignments.Clear();
        foreach (var a in scan.Suggest(market.Directory)) assignments[a.MapId] = a.FileOrdinal;
        syncing = true;
        Map.SelectedIndex = -1;
        DefaultFile.ItemsSource = new[] { "Choose automatically" }.Concat(scan.Files.Select(f => f.Name));
        DefaultFile.SelectedIndex = 0;
        MapFile.ItemsSource = new[] { "Unassigned" }.Concat(scan.Files.Select(f => f.Name));
        syncing = false;
        Map.SelectedIndex = 0;
        Mapping.Visibility = Visibility.Visible;
        Permission.IsChecked = false;
        UpdateMappingLabel();
    }

    private void MapChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || Map.SelectedItem is not SearchMap map) return;
        syncing = true;
        MapFile.SelectedIndex = assignments.GetValueOrDefault(MapCatalog.Normalize(map.Name), -1) + 1;
        syncing = false;
    }
    private void AssignmentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || Map.SelectedItem is not SearchMap map) return;
        var id = MapCatalog.Normalize(map.Name);
        if (MapFile.SelectedIndex <= 0) assignments.Remove(id);
        else assignments[id] = MapFile.SelectedIndex - 1;
        UpdateMappingLabel();
    }
    private void UpdateMappingLabel() => MappingDetails.Content = $"Review map assignments ({assignments.Count})";

    private void ToggleMappings(object sender, RoutedEventArgs e)
    {
        var show = MappingEditor.Visibility != Visibility.Visible;
        MappingEditor.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ReshadeDBD.Controls.Ui.SetIcon(MappingDetails, (System.Windows.Media.Geometry)FindResource(show ? "IconChevronUp" : "IconChevronDown"));
    }

    private async void Send(object sender, RoutedEventArgs e)
    {
        if (!Submit.IsEnabled) return;
        if (folder == null) { market.Notify("Choose a preset folder first."); return; }
        Submit.IsEnabled = false;
        var selected = folder;
        try
        {
            await market.Run(async token =>
            {
                var descriptor = new DraftDescriptor(1, PackName.Text.Trim(), Creator.Text.Trim(), Relation.SelectedIndex == 1 ? "thirdParty" : "self",
                    string.IsNullOrWhiteSpace(SourceUrl.Text) ? null : SourceUrl.Text.Trim(), Permission.IsChecked == true,
                    selected.Files.Select(f => f.Descriptor).ToArray(), assignments.Select(a => new ProposedAssignment(a.Key, a.Value)).ToArray(),
                    DefaultFile.SelectedIndex > 0 ? DefaultFile.SelectedIndex - 1 : null);
                MarketPolicy.ValidateDraft(descriptor);
                var actual = await Task.Run(() => SubmissionFolder.Read(selected.Folder, token), token);
                token.ThrowIfCancellationRequested();
                if (!actual.Files.Select(f => f.Descriptor).SequenceEqual(descriptor.Files))
                {
                    Use(actual);
                    throw new InvalidDataException("Files changed since you chose the folder. Review the updated selection and confirm again.");
                }
                var receipt = market.Receipts.Create(descriptor, actual, market.Snapshot?.Catalog.IntakeOrigin);
                Clear();
                market.SendDraft(receipt);
            }, "Preparing your draft...");
        }
        finally { Submit.IsEnabled = true; }
    }

    private void Clear()
    {
        folder = null;
        FolderName.Text = "Preset folder";
        FolderCount.Text = "A pack may contain one preset or several.";
        PackName.Clear();
        Creator.Clear();
        SourceUrl.Clear();
        Permission.IsChecked = false;
        Mapping.Visibility = Visibility.Collapsed;
        Relation.SelectedIndex = 0;
        assignments.Clear();
    }
}
