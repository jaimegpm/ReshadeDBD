using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ReshadeDBD.Controls;
using ReshadeDBD.Market;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class MarketBrowse : UserControl
{
    private readonly MarketView market;
    private bool syncing, original;
    private string? localPack, preferredPack;
    private string packsQuery = "", mapsQuery = "";
    private int detailVersion;
    internal bool ByMap { get; private set; }
    internal UIElement SearchField => Query;
    private MarketResult? Result => Results.SelectedItem as MarketResult;
    private CatalogFile? CurrentFile => ByMap ? Result?.File : Result?.Pack.Files.ElementAtOrDefault(Files.SelectedIndex);
    private PreviewPair? Pair => ByMap ? Result?.Preview : CurrentFile?.Preview;

    internal MarketBrowse(MarketView market)
    {
        this.market = market;
        InitializeComponent();
    }

    internal void ShowMode(bool byMap, string? pack)
    {
        syncing = true;
        if (ByMap) mapsQuery = Query.Text; else packsQuery = Query.Text;
        ByMap = byMap;
        preferredPack = pack ?? Result?.Pack.Id;
        if (pack != null) packsQuery = "";
        Query.Text = byMap ? mapsQuery : packsQuery;
        var hint = byMap ? "Search maps or locations" : "Search packs or creators";
        Ui.SetPlaceholder(Query, hint);
        AutomationProperties.SetName(Query, hint);
        MapList.Visibility = byMap ? Visibility.Visible : Visibility.Collapsed;
        syncing = false;
        Update();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) { if (!syncing && MapList != null) Update(); }
    private void MapChanged(object sender, SelectionChangedEventArgs e) { if (!syncing) ListResults(); }

    internal void Update()
    {
        if (ByMap)
        {
            syncing = true;
            var old = MapList.SelectedItem as SearchMap;
            var maps = market.Directory.FindMaps(Query.Text);
            MapList.ItemsSource = maps;
            MapList.SelectedItem = Query.Text.Length == 0 && old != null && maps.Contains(old) ? old : maps.FirstOrDefault();
            syncing = false;
        }
        ListResults();
    }

    private void ListResults()
    {
        var catalog = market.Snapshot?.Catalog;
        var map = MapList.SelectedItem as SearchMap;
        MarketResult[] rows = catalog == null ? [] : !ByMap ? market.Directory.Packs(catalog, Query.Text) : map == null ? [] : market.Directory.Matches(catalog, map);
        var local = market.Shell.Library.Packs;
        var whole = local.Where(p => p.MarketPackId != null).Select(p => p.MarketPackId).ToHashSet();
        var singles = local.SelectMany(p => p.MarketFiles).Select(f => (f.PackId, f.FileId)).ToHashSet();
        for (var i = 0; i < rows.Length; i++)
            rows[i] = rows[i] with { PreviouslyDownloaded = ByMap ? singles.Contains((rows[i].Pack.Id, rows[i].File.Id)) : whole.Contains(rows[i].Pack.Id) };
        var selected = preferredPack ?? Result?.Pack.Id;
        syncing = true;
        Results.ItemsSource = rows;
        Results.SelectedItem = rows.FirstOrDefault(r => r.Pack.Id == selected) ?? rows.FirstOrDefault();
        syncing = false;
        if (rows.Length > 0) preferredPack = null;
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = catalog == null ? "Market catalog unavailable" : catalog.Packs.Length == 0 ? "No published packs yet" :
            !ByMap ? "No matching packs" : map == null ? "No matching maps" : "No presets for " + map.Name;
        EmptyDetail.Text = catalog == null ? "Refresh to check for available packs." : catalog.Packs.Length == 0 ?
            "Use Add to Market to submit a pack for review." : "Try another search or browse all packs.";
        Details();
    }

    private void Selected(object sender, SelectionChangedEventArgs e) { if (!syncing) Details(); }
    private void Details()
    {
        var result = Result;
        detailVersion++;
        Inspector.Visibility = result == null ? Visibility.Collapsed : Visibility.Visible;
        if (result == null) { Scene.Photo = null; return; }
        TitleText.Text = result.Title;
        var hasSource = result.Pack.SourceUrl != null;
        SourceLink.Visibility = hasSource ? Visibility.Visible : Visibility.Collapsed;
        Creator.Visibility = hasSource ? Visibility.Collapsed : Visibility.Visible;
        if (hasSource)
        {
            SourceLink.Content = result.Pack.CreatorName;
            SourceLink.ToolTip = new Uri(result.Pack.SourceUrl!).Host;
            Ui.SetIcon(SourceLink, (System.Windows.Media.Geometry)FindResource("IconExternal"));
        }
        Creator.Text = result.Pack.CreatorName;
        var unknown = result.Pack.Assignments.Count(a => !market.Directory.ById.ContainsKey(a.MapId));
        Summary.Text = ByMap ? result.Pack.Title + "  /  " + result.Detail : Count(result.Pack.Files.Length, "preset") + ", " + Count(result.Pack.Assignments.Length, "map assignment") +
            (unknown == 0 ? "" : $" ({unknown} from a newer map directory)");
        Files.Visibility = ByMap ? Visibility.Collapsed : Visibility.Visible;
        ViewPack.Visibility = ByMap ? Visibility.Visible : Visibility.Collapsed;
        syncing = true;
        var previous = Files.SelectedItem as string;
        Files.ItemsSource = result.Pack.Files.Select(f => f.RelativePath);
        Files.SelectedItem = result.Pack.Files.FirstOrDefault(f => f.RelativePath == previous)?.RelativePath ?? result.File.RelativePath;
        syncing = false;
        DisplayPhoto();
        CheckLocal();
    }

    private void FileChanged(object sender, SelectionChangedEventArgs e) { if (!syncing) DisplayPhoto(); }
    private static string Count(int count, string noun) => count + " " + noun + (count == 1 ? "" : "s");
    private void DisplayPhoto()
    {
        if (Pair is not { } pair || CurrentFile is not { } file) return;
        original = false;
        Scene.Photo = pair.Thumbnail;
        Original.Content = "Show original";
        SceneName.Text = "Preview on " + pair.Scene;
        Dependencies.Text = file.Effects.Length == 0 ? "" : "Effects: " + string.Join(", ", file.Effects);
    }

    private async void CheckLocal()
    {
        var result = Result;
        if (result == null) return;
        var generation = ++detailVersion;
        localPack = null;
        Local.Text = "";
        OpenPack.Visibility = Visibility.Collapsed;
        Install.Content = ByMap ? "Add preset" : "Install pack";
        var single = ByMap ? result.File : null;
        try
        {
            var copy = await Task.Run(() => market.Installer.Locate(result.Pack, single));
            if (generation != detailVersion || Result != result) return;
            MarkInstalled(copy.PackId, copy.Label);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (generation == detailVersion) Local.Text = "Local files unavailable."; }
    }

    internal void MarkInstalled(string? id, string? label = null)
    {
        localPack = id;
        var pack = market.Shell.Library.Packs.FirstOrDefault(p => p.Id == id);
        Local.Text = label ?? (pack == null ? "" : "Installed in " + pack.Name);
        OpenPack.Visibility = pack == null ? Visibility.Collapsed : Visibility.Visible;
        if (!ByMap && pack != null) Install.Content = "Install another copy";
    }

    private void Compare(object sender, RoutedEventArgs e)
    {
        if (Pair is not { } pair) return;
        original = !original;
        Scene.Photo = original ? pair.Original : pair.Filtered;
        Original.Content = original ? "Show preset" : "Show original";
    }
    private void OpenSource(object sender, RoutedEventArgs e)
    {
        if (Result?.Pack.SourceUrl is { } url && MarketPolicy.IsSource(url))
            market.Shell.Guard(() => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
    }
    private void ViewFullPack(object sender, RoutedEventArgs e) { if (Result is { } r) market.OpenBrowse(false, r.Pack.Id); }
    private void OpenLocal(object sender, RoutedEventArgs e) { if (localPack != null) market.Shell.OpenMarketPack(localPack); }

    private async void InstallClick(object sender, RoutedEventArgs e)
    {
        if (Result is not { } result || !Install.IsEnabled) return;
        if (ByMap) { market.ChooseDestination(result); return; }
        Install.IsEnabled = false;
        try
        {
            await market.Run(async token =>
            {
                var pack = await market.Installer.InstallAsync(result.Pack, null, new(null, result.Pack.Title, null, false, null), market.Feed.PresetAsync, token);
                await market.Installed(pack.Id);
            }, "Installing " + result.Pack.Title + "...");
        }
        finally { Install.IsEnabled = true; }
    }

    private void LayoutChanged(object sender, SizeChangedEventArgs e)
    {
        if (Inspector == null) return;
        var narrow = e.NewSize.Width < 590;
        ListWidth.Width = new GridLength(6, GridUnitType.Star);
        DetailWidth.Width = narrow ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
        ListHeight.Height = new GridLength(narrow ? 2 : 1, GridUnitType.Star);
        DetailHeight.Height = narrow ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(Inspector, narrow ? 1 : 0);
        Grid.SetColumn(Inspector, narrow ? 0 : 1);
        Inspector.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(12, 0, 0, 0);
    }
}
