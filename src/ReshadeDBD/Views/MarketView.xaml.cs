using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReshadeDBD.Controls;
using ReshadeDBD.Market;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class MarketView : UserControl
{
    internal MainWindow Shell { get; }
    internal MarketFeed Feed { get; }
    internal SubmissionStore Receipts { get; }
    internal SubmissionClient Intake { get; }
    internal MarketInstaller Installer { get; }
    internal MarketSearch Directory { get; }
    internal CatalogSnapshot? Snapshot { get; private set; }
    internal UIElement InitialFocus => browse.SearchField;
    internal string? Target { get; }
    private readonly MarketBrowse browse;
    private readonly MarketSubmit submit;
    private readonly MarketHistory history;
    private CancellationTokenSource? activity;
    private bool switching;
    private bool started;

    internal MarketView(MainWindow shell, string? target, MarketFeed? feed = null, HttpClient? intake = null)
    {
        Shell = shell;
        Target = target;
        var root = Path.Combine(shell.Settings.Root, "Market");
        Directory = new(MapDirectory.Open(shell.Library.Maps, []));
        Feed = feed ?? new(root, MarketFeed.Http, new(MarketTrust.CatalogOrigin), MarketTrust.Verify);
        Receipts = new(Path.Combine(root, "Submissions"));
        Intake = new(intake ?? MarketFeed.Http, Receipts);
        Installer = new(shell.Settings, shell.Library, Directory);
        InitializeComponent();
        browse = new(this);
        submit = new(this);
        history = new(this);
        switch (target)
        {
            case null: Packs.IsChecked = true; break;
            default: Maps.IsChecked = true; break;
        }
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                Cancel();
                history.Stop();
                return;
            }
            if (!started || Page.Content == browse) RefreshMarket();
            if (Page.Content == history) history.Enter();
            started = true;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (Page.Content is MarketInstallView) { OpenBrowse(); e.Handled = true; }
            else if (Page.Content != browse) { OpenBrowse(); e.Handled = true; }
        };
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (switching || browse == null) return;
        OpenBrowse();
    }

    private void Switch(UIElement page)
    {
        Cancel();
        history?.Stop();
        Message.Close();
        Page.Content = page;
        if (page == browse) return;
        switching = true;
        Packs.IsChecked = Maps.IsChecked = false;
        switching = false;
    }

    internal void OpenBrowse(bool? byMap = null, string? pack = null)
    {
        var maps = byMap ?? (Page.Content == browse ? Maps.IsChecked == true : browse.ByMap);
        if (byMap == null && (Packs.IsChecked == true || Maps.IsChecked == true)) maps = Maps.IsChecked == true;
        Switch(browse);
        switching = true;
        Packs.IsChecked = !maps;
        Maps.IsChecked = maps;
        switching = false;
        browse.ShowMode(maps, pack);
        if (Snapshot == null && started && IsVisible) RefreshMarket();
        else if (Snapshot?.Notice is { } warning) Notify(warning);
    }

    private void RefreshMarket()
    {
        _ = Run(async token =>
        {
            var recovered = await Task.Run(() => MarketInstaller.Recover(Shell.Settings, Shell.Library), token);
            var result = await Feed.RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            Snapshot = result;
            if (Page.Content == browse) browse.Update();
            if (Page.Content == submit) submit.UpdateAvailability();
            if (result.Notice != null) Notify(result.Notice + " Last checked " + result.CheckedAt.ToLocalTime().ToString("g") + ".");
            else if (!recovered) Notify("An unfinished install needs another try. Refresh after closing any open preset files.");
            await Task.Run(Feed.TrimCache, token);
        }, "Checking Market...");
    }

    private void RefreshClick(object sender, RoutedEventArgs e)
    {
        if (Page.Content == history) history.Enter();
        else RefreshMarket();
    }
    private void AddClick(object sender, RoutedEventArgs e) => OpenSubmission();
    internal void OpenSubmission(SubmissionReceipt? previous = null)
    {
        Switch(submit);
        if (previous != null) submit.Revise(previous);
        submit.UpdateAvailability();
        if (Snapshot == null) RefreshMarket();
        submit.FocusFirst();
    }
    private void HistoryClick(object sender, RoutedEventArgs e) => OpenHistory();
    internal void OpenHistory(string? id = null)
    {
        Switch(history);
        history.Enter(id);
    }
    internal void ChooseDestination(MarketResult result) => Switch(new MarketInstallView(this, result));

    internal void SendDraft(SubmissionReceipt receipt)
    {
        Switch(history);
        history.Send(receipt);
    }

    internal async Task<string?> IntakeOrigin(CancellationToken token)
    {
        if (Snapshot?.Catalog.IntakeOrigin is { } known) return known;
        Snapshot = await Feed.RefreshAsync(token);
        return Snapshot.Catalog.IntakeOrigin;
    }

    internal async void OpenPublished(string id, string? revision)
    {
        await Run(async token =>
        {
            var snapshot = await Feed.RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            Snapshot = snapshot;
            var pack = snapshot.Catalog.Packs.FirstOrDefault(p => p.Id == id);
            if (pack == null) { Notify("This pack is no longer listed in the verified catalog.", Severity.Info); return; }
            OpenBrowse(false, id);
            if (revision != null && pack.RevisionId != revision) Notify("A newer edition of this pack is available.", Severity.Info);
        }, "Finding published pack...");
    }

    internal void Notify(string message, Severity severity = Severity.Warning) => Message.Show(severity, message);

    internal async Task Run(Func<CancellationToken, Task> work, string caption)
    {
        Cancel();
        var operation = new CancellationTokenSource();
        activity = operation;
        Message.Close();
        ReportProgress(caption);
        try { await work(operation.Token); }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!operation.IsCancellationRequested)
                Notify(ex is HttpRequestException or TaskCanceledException ? "A connection could not be made. Try again when you are online." : ex.Message);
        }
        finally
        {
            if (activity == operation)
            {
                activity = null;
                ReportProgress("");
            }
            operation.Dispose();
        }
    }

    internal void ReportProgress(string text)
    {
        Progress.Text = text;
        Progress.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    internal void Cancel()
    {
        activity?.Cancel();
        activity = null;
        ReportProgress("");
    }

    internal async Task Installed(string id)
    {
        await Shell.CheckGameAsync();
        if (!IsVisible) return;
        OpenBrowse();
        browse.MarkInstalled(id);
    }
}
