using System.Windows;
using System.Windows.Controls;
using ReshadeDBD.Library;
using ReshadeDBD.Market;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public partial class MarketInstallView : UserControl
{
    private readonly MarketView market;
    private readonly MarketResult result;
    private string? previous;
    private bool ready;
    internal MarketInstallView(MarketView market, MarketResult result)
    {
        this.market = market;
        this.result = result;
        InitializeComponent();
        TitleText.Text = "Add " + result.Title;
        Caption.Text = result.Pack.Title + "  /  " + result.Map!.Name;
        Destination.ItemsSource = market.Shell.Library.Packs;
        Destination.SelectedItem = market.Shell.Library.Packs.FirstOrDefault(p => p.Id == market.Target) ?? market.Shell.Library.Active;
        NewName.Text = result.Pack.Title;
        Existing.IsChecked = true;
        ready = true;
        Review();
    }

    private void Changed(object sender, RoutedEventArgs e) => Review();
    private void PackChanged(object sender, SelectionChangedEventArgs e) => Review();
    private void NameChanged(object sender, TextChangedEventArgs e) => Review();
    private void Review()
    {
        if (!ready) return;
        var create = New.IsChecked == true;
        Destination.Visibility = create ? Visibility.Collapsed : Visibility.Visible;
        NewName.Visibility = create ? Visibility.Visible : Visibility.Collapsed;
        Conflict.Visibility = Visibility.Collapsed;
        previous = null;
        Confirm.IsEnabled = false;
        if (create)
        {
            if (string.IsNullOrWhiteSpace(NewName.Text)) { Note.Text = "Enter a name for the new pack."; return; }
            var name = PresetLibrary.AvailableName(NewName.Text, market.Shell.Library.Packs);
            Note.Text = "Creates " + name + " with this preset as its default.";
        }
        else if (Destination.SelectedItem is Pack p)
        {
            var map = result.Map!.Name;
            previous = p.MapAssignments.GetValueOrDefault(map);
            var current = new SelectorIndex(market.Shell.Library, p).Assignment(map);
            if (previous != null)
            {
                Note.Text = previous.Length == 0 ? map + " currently uses the pack default." : map + " is assigned to " + previous + ".";
                Conflict.Visibility = Visibility.Visible;
                Assignment.SelectedIndex = 0;
            }
            else Note.Text = current?.IsFallback == false ? map + " currently uses " + current.Preset.Name + ". Adding this preset assigns it directly." :
                "This preset will be assigned to " + map + ".";
        }
        else return;
        Confirm.IsEnabled = true;
    }
    private void Back(object sender, RoutedEventArgs e) => market.OpenBrowse(true);
    private async void Install(object sender, RoutedEventArgs e)
    {
        if (!Confirm.IsEnabled) return;
        Confirm.IsEnabled = false;
        var create = New.IsChecked == true;
        var target = new InstallDestination(create ? null : ((Pack)Destination.SelectedItem).Id, create ? NewName.Text.Trim() : null,
            result.Map!.Name, Conflict.Visibility != Visibility.Visible || Assignment.SelectedIndex == 1, previous);
        try
        {
            await market.Run(async token =>
            {
                var pack = await market.Installer.InstallAsync(result.Pack, result.File, target, market.Feed.PresetAsync, token);
                await market.Installed(pack.Id);
            }, "Adding preset...");
        }
        finally { Confirm.IsEnabled = true; }
    }
}
