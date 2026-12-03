using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ReshadeDBD.Market;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Views;

internal static class MarketShellChecks
{
    internal static void Run(MainWindow shell, Action<Func<bool>> wait, Action<string> screenshot)
    {
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        var active = shell.Library.Active.Id;
        Press(shell.LibraryPage.ImportButton);
        var sourceMenu = shell.LibraryPage.ImportButton.ContextMenu;
        Expect(sourceMenu.IsOpen && sourceMenu.Items.OfType<MenuItem>().Select(m => m.Header).SequenceEqual(new[] { "Browse Market", "Import from computer" }), "The pack plus must offer Market and the local folder picker.");
        sourceMenu.IsOpen = false;
        var context = shell.LibraryPage.PackList.ContextMenu;
        context.PlacementTarget = shell.LibraryPage.PackList;
        context.IsOpen = true;
        var add = context.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Add presets"));
        add.IsSubmenuOpen = true;
        wait(() => add.Items.OfType<MenuItem>().First().IsVisible);
        Expect(add.Items.OfType<MenuItem>().Last().Header.Equals("Import from computer"), "The themed pack context menu must expose both preset sources.");
        add.IsSubmenuOpen = false;
        context.IsOpen = false;
        Press(shell.LibraryPage.MarketNav);
        wait(() => shell.Modal.IsOpen && shell.Modal.Body.Content is MarketView);
        var actual = (MarketView)shell.Modal.Body.Content;
        Expect(shell.Modal.Heading.Text == "Market" && actual.Packs.IsChecked == true && actual.Add.IsVisible && actual.History.IsVisible, "Tools must open the Market card in Packs.");
        Press(actual.Add);
        wait(() => actual.Page.Content is MarketSubmit);
        screenshot("market-submit");
        Press(actual.History);
        wait(() => actual.Page.Content is MarketHistory);
        Press(shell.Modal.Shut);
        wait(() => !shell.Modal.IsOpen);
        shell.OpenMarket(active);
        wait(() => shell.Modal.Body.Content is MarketView { IsVisible: true } view && view.Maps.IsChecked == true && view.Target == active);
        Press(shell.Modal.Shut);
        wait(() => !shell.Modal.IsOpen);

        var photo = shell.Library.Maps.First(m => m.Name == "Autohaven Wreckers").Images[0];
        var bytes = File.ReadAllBytes(photo);
        using var stream = File.OpenRead(photo);
        var frame = BitmapFrame.Create(stream);
        var image = new ImageObject("jpg", MarketPolicy.Digest(bytes), bytes.Length, frame.PixelWidth, frame.PixelHeight);
        var pair = new PreviewPair("Autohaven Wreckers", image, image, image);
        var preset = "Techniques=\n"u8.ToArray();
        var hash = MarketPolicy.Digest(preset);
        var file = new CatalogFile(Guid.NewGuid().ToString(), "Autohaven.ini", preset.Length, hash, [], pair);
        var pack = new CatalogPack(Guid.NewGuid().ToString(), hash, "Map collection", "Test creator", null, file.Id, [file], [new("autohavenwreckers", file.Id, pair)], hash);
        var catalog = new MarketCatalog(1, DateTimeOffset.UtcNow, "1", [pack]);
        var network = new PictureFeed(bytes, preset);
        using var http = new HttpClient(network);
        var cache = new MarketFeed(Path.Combine(shell.Settings.Root, "Test cache"), http, new("https://market.example.org/"), _ => catalog);
        var market = new MarketView(shell, active, cache, http);
        _ = shell.Modal.ShowAsync(new("Market", market) { Width = 960, Height = 680 });
        wait(() => market.Snapshot != null);
        var browse = (MarketBrowse)market.Page.Content;
        browse.Query.Text = "Auto";
        wait(() => browse.Results.Items.Count == 1 && browse.Scene.Source != null);
        screenshot("market-maps");
        Press(browse.Original);
        Expect(browse.Original.Content as string == "Show preset", "Comparison must switch between the published stills.");
        Press(browse.Install);
        var destination = (MarketInstallView)market.Page.Content;
        Expect(destination.Existing.IsChecked == true && Equals(destination.Destination.SelectedItem, shell.Library.Active), "Map installs must preselect the invoking pack.");
        destination.New.IsChecked = true;
        destination.NewName.Text = "Visual check";
        Press(destination.Confirm);
        wait(() => market.Page.Content == browse && shell.Library.Packs.Any(p => p.Name == "Visual check") && !browse.Local.Text.Equals(""));
        Expect(shell.Library.Active.Id == active, "Installing a single result must preserve the active pack.");
        market.Packs.IsChecked = true;
        wait(() => browse.Results.Items.Count == 1);
        screenshot("market-packs");
        shell.Zoom(75);
        wait(() => market.ActualWidth < 590 && browse.Install.ActualHeight > 0);
        screenshot("market-large-text");
        shell.Zoom(-100);
        wait(() => market.ActualWidth >= 590 && browse.Results.IsVisible);
        shell.Zoom(0);
        browse.Query.Text = "no matching creator";
        Expect(browse.Empty.IsVisible && !browse.Inspector.IsVisible, "A query with no results must show the empty state.");
        Press(shell.Modal.Shut);
        wait(() => !shell.Modal.IsOpen);
        Console.WriteLine("PASS  Market routes, search, preview, install target, empty state and visibility work through the native card");
    }

    private sealed class PictureFeed(byte[] picture, byte[] preset) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(path.EndsWith(".ini") ? preset : path.EndsWith(".jpg") ? picture : [1])
            });
        }
    }
}
