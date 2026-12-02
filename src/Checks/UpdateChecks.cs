using ReshadeDBD.Windows;
using Velopack;
using Velopack.Locators;
using Velopack.NuGet;

internal static class UpdateChecks
{
    internal static async Task Run(string root, Action<bool, string> check)
    {
        var next = new VelopackAsset { PackageId = "ReshadeDBD.Desktop", Version = SemanticVersion.Parse("1.2.0"), Type = VelopackAssetType.Full };
        var manager = new ReleaseFeed(root) { Next = new(next, false) };
        using var updates = new ReleaseUpdates(manager);
        check(ReleaseUpdates.Interval == TimeSpan.FromMinutes(30), "the release check interval is thirty minutes");

        manager.Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = updates.CheckAsync();
        await updates.CheckAsync();
        check(manager.Checks == 1 && updates.State.IsBusy && manager.Downloads == 0, "overlapping release checks share one request and never start a download");
        manager.Wait.SetResult();
        await first;
        check(updates.State.HasDownload && updates.State.Action == "Download ReshadeDBD 1.2.0", "a newer release exposes a named download action");

        manager.Offline = true;
        await updates.CheckAsync();
        check(updates.State.Phase == UpdatePhase.Available, "a failed recheck preserves a known release");
        await updates.DownloadAsync();
        check(updates.State.Phase == UpdatePhase.Available && manager.Downloads == 1, "an interrupted download stays retryable");

        manager.Offline = false;
        await updates.DownloadAsync();
        check(updates.State.Phase == UpdatePhase.Ready && updates.State.Action == "Install ReshadeDBD 1.2.0", "a verified download waits for the install decision");
        using var reopened = new ReleaseUpdates(manager);
        manager.Offline = true;
        await reopened.CheckAsync();
        check(reopened.State.Phase == UpdatePhase.Ready && manager.Downloads == 2, "an offline restart offers the staged release without downloading it again");

        manager.Offline = false;
        manager.Next = new(next with { Version = SemanticVersion.Parse("1.3.0") }, false);
        await reopened.CheckAsync();
        check(reopened.State.Phase == UpdatePhase.Available && reopened.State.Version == "1.3.0", "a newer release supersedes a previously staged update");
        manager.Pending = null;
        manager.Next = null;
        await reopened.CheckAsync();
        check(!reopened.State.HasDownload && reopened.State.Action == "Check for updates", "a current installation returns to the manual check action");
        var before = manager.Checks;
        var feedback = reopened.CheckManuallyAsync();
        await reopened.CheckManuallyAsync();
        await reopened.CheckAsync();
        check(manager.Checks == before + 1 && !reopened.CanInvoke && reopened.ManualFeedback == "Up to date",
            "a manual check gives compact feedback and suppresses repeat requests across both buttons");
        await feedback;
        check(ReleaseUpdates.ManualFeedbackDuration == TimeSpan.FromSeconds(3) && reopened.CanInvoke && reopened.ManualFeedback == null,
            "the manual action and its original hover text return after three seconds");
        manager.Next = new(next, false);
        await reopened.CheckManuallyAsync();
        check(reopened.CanInvoke && reopened.State.Phase == UpdatePhase.Available && reopened.ManualFeedback == null,
            "a newly discovered release is immediately available to download");
        reopened.Dispose();
        var count = manager.Checks;
        await reopened.CheckAsync();
        check(manager.Checks == count, "closing the app prevents further update work");
    }
}

// A release feed the checks script: what is published, what is staged and whether the network answers.
internal sealed class ReleaseFeed(string folder) : UpdateManager(folder, locator: new TestVelopackLocator("ReshadeDBD.Desktop", "1.0.0", folder))
{
    internal TaskCompletionSource? Wait { get; set; }
    internal UpdateInfo? Next { get; set; }
    internal VelopackAsset? Pending { get; set; }
    internal bool Offline { get; set; }
    internal int Checks { get; private set; }
    internal int Downloads { get; private set; }
    public override bool IsInstalled => true;
    public override VelopackAsset? UpdatePendingRestart => Pending;

    public override async Task<UpdateInfo?> CheckForUpdatesAsync()
    {
        Checks++;
        if (Wait != null) await Wait.Task;
        if (Offline) throw new IOException("Offline");
        return Next;
    }

    public override Task DownloadUpdatesAsync(UpdateInfo updates, Action<int>? progress = null, CancellationToken cancelToken = default)
    {
        Downloads++;
        if (Offline) throw new IOException("Offline");
        Pending = updates.TargetFullRelease;
        return Task.CompletedTask;
    }
}
