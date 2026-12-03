using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ReshadeDBD.Controls;
using ReshadeDBD.Market;

namespace ReshadeDBD.Views;

public partial class MarketHistory : UserControl
{
    private readonly MarketView market;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private SubmissionReceipt? Current => Rows.SelectedItem as SubmissionReceipt;
    private bool sending;
    internal MarketHistory(MarketView market)
    {
        this.market = market;
        InitializeComponent();
        timer.Tick += (_, _) => Enter();
    }
    internal void Stop() => timer.Stop();

    private SubmissionReceipt[] Reload(string? id = null)
    {
        id ??= Current?.Id;
        var rows = market.Receipts.List();
        Rows.ItemsSource = rows;
        Rows.SelectedItem = rows.FirstOrDefault(r => r.Id == id) ?? rows.FirstOrDefault();
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        return rows;
    }

    internal void Enter(string? id = null)
    {
        if (sending) return;
        timer.Stop();
        _ = market.Run(async token =>
        {
            var rows = Reload(id);
            var stale = false;
            if (rows.Any(r => r.Contacted && r.CanRefresh)) timer.Start();
            foreach (var receipt in rows.Where(r => r.Contacted && r.CanRefresh))
            {
                token.ThrowIfCancellationRequested();
                try { await market.Intake.RefreshAsync(receipt, token); }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidDataException)
                {
                    stale = true;
                    continue;
                }
                if (!token.IsCancellationRequested) Reload(id);
            }
            if (stale) market.Notify("Some statuses could not be refreshed. The last confirmed status is shown.");
            else if (market.Receipts.Unreadable > 0) market.Notify("A saved tracking code could not be read on this PC. Use Track a submission to restore it.");
        }, "Checking submission status...");
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Current is not { } r) return;
        Checked.Text = r.CheckedAt is { } time ? "Last checked " + time.ToLocalTime().ToString("g") : "Saved on this PC";
        DetailText.Text = (r.Status.State switch
        {
            "draft" => "Your draft can be resumed on the PC that prepared it.",
            "pending" => "Your pack is waiting for review.",
            "finalizing" => "The service is preparing the review.",
            "approved" => "Approved. The previews and catalog entry are being prepared.",
            "published" => "Your pack is available in Market.",
            "changesRequested" => "The reviewer requested changes.",
            "rejected" => "The reviewer declined this submission.",
            "expired" => "This draft expired. You can submit the pack again.",
            _ => "This draft was withdrawn."
        }) + (string.IsNullOrWhiteSpace(r.Status.ReviewerMessage) ? "" : "\n" + r.Status.ReviewerMessage);
        Resume.Visibility = r.Status.State is "draft" or "finalizing" && r.Draft != null ? Visibility.Visible : Visibility.Collapsed;
        Discard.Visibility = r.Status.State == "draft" ? Visibility.Visible : Visibility.Collapsed;
        Revise.Visibility = r.Status.State is "changesRequested" or "rejected" or "expired" ? Visibility.Visible : Visibility.Collapsed;
        ViewPublished.Visibility = r.Status.State == "published" ? Visibility.Visible : Visibility.Collapsed;
        CopyCode.IsEnabled = r.Contacted;
        Forget.Visibility = r.Contacted ? Visibility.Visible : Visibility.Collapsed;
        Forget.Content = "Forget on this PC";
        Discard.Content = "Discard draft";
    }
    internal async void Send(SubmissionReceipt receipt)
    {
        if (sending) return;
        timer.Stop();
        sending = true;
        Reload(receipt.Id);
        Resume.IsEnabled = Discard.IsEnabled = false;
        try
        {
            await market.Run(async token =>
            {
                var progress = new Progress<string>(text => { if (!token.IsCancellationRequested) market.ReportProgress(text); });
                var origin = receipt.Origin ?? await market.IntakeOrigin(token);
                if (origin == null)
                {
                    market.Notify("Draft saved. Submissions are not open yet. Resume this upload when the Market opens.", Severity.Info);
                    return;
                }
                var next = await market.Intake.SendAsync(receipt, origin, progress, token);
                if (token.IsCancellationRequested) return;
                Reload(next.Id);
                if (next.Status.State == "pending") market.Notify("Submitted for review.", Severity.Success);
            }, "Preparing submission...");
        }
        finally
        {
            sending = false;
            Resume.IsEnabled = Discard.IsEnabled = true;
            if (IsVisible && Reload(receipt.Id).Any(r => r.Contacted && r.CanRefresh)) timer.Start();
        }
    }

    private void ResumeClick(object sender, RoutedEventArgs e) { if (Current is { } r) Send(r); }
    private void ReviseClick(object sender, RoutedEventArgs e) { if (Current is { } r) market.OpenSubmission(r); }
    private void PublishedClick(object sender, RoutedEventArgs e)
    {
        if (Current?.Status is { PublicPackId: { } id } status) market.OpenPublished(id, status.PublicRevisionId);
    }
    private void Copy(object sender, RoutedEventArgs e)
    {
        if (Current is not { } r) return;
        try { Clipboard.SetText(r.Code); market.Notify("Tracking code copied.", Severity.Success); }
        catch (System.Runtime.InteropServices.COMException) { market.Notify("The clipboard is busy. Try again."); }
    }
    private void ShowTrack(object sender, RoutedEventArgs e)
    {
        Tracking.Visibility = Tracking.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (Tracking.IsVisible) Code.Focus(); else Code.Clear();
    }
    private async void Track(object sender, RoutedEventArgs e)
    {
        var code = Code.Password;
        await market.Run(async token =>
        {
            var receipt = await market.Intake.TrackAsync(code, await market.IntakeOrigin(token), token);
            Code.Clear();
            Tracking.Visibility = Visibility.Collapsed;
            Reload(receipt.Id);
            if (receipt.CanRefresh) timer.Start();
        }, "Checking tracking code...");
    }
    private async void DiscardClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } r) return;
        if (Equals(Discard.Content, "Discard draft")) { Discard.Content = "Confirm discard"; return; }
        await market.Run(async token => { await market.Intake.WithdrawAsync(r, token); Reload(); }, "Discarding draft...");
    }
    private void ForgetClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } r) return;
        if (Equals(Forget.Content, "Forget on this PC")) { Forget.Content = "Confirm forget"; market.Notify("Keep a copy of the tracking code to recover this submission.", Severity.Info); return; }
        market.Receipts.Remove(r.Id);
        Reload();
    }
}
