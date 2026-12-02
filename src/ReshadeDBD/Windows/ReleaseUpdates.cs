using System.ComponentModel;
using System.Reflection;
using Velopack;

namespace ReshadeDBD.Windows;

public enum UpdatePhase { Idle, Checking, Available, Downloading, Ready }

public sealed record UpdateState(UpdatePhase Phase, string Description, string? Version = null, int Percent = 0)
{
    public bool IsBusy => Phase is UpdatePhase.Checking or UpdatePhase.Downloading;
    public bool HasDownload => Phase is UpdatePhase.Available or UpdatePhase.Ready;
    public bool HasRelease => Version != null;
    // The short text of the update entry, which names the next step.
    public string Label => Phase switch
    {
        UpdatePhase.Checking => "Checking...",
        UpdatePhase.Available => $"Update to {Version}",
        UpdatePhase.Downloading => $"Downloading {Percent}%",
        UpdatePhase.Ready => $"Install {Version}",
        _ => "Check for updates"
    };
}

public sealed class ReleaseUpdates : INotifyPropertyChanged, IDisposable
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan ManualFeedbackDuration = TimeSpan.FromSeconds(3);
    private readonly UpdateManager manager;
    private readonly CancellationTokenSource lifetime = new();
    private UpdateInfo? candidate;
    private VelopackAsset? downloaded;
    private bool closed;
    public UpdateState State { get; private set; } = new(UpdatePhase.Idle, "Checks at startup and every 30 minutes.");
    public string? ManualFeedback { get; private set; }
    public string Label => ManualFeedback ?? State.Label;
    public bool CanInvoke => !State.IsBusy && (ManualFeedback == null || State.HasDownload);
    public event PropertyChangedEventHandler? PropertyChanged;

    internal ReleaseUpdates(UpdateManager manager) => this.manager = manager;

    internal static ReleaseUpdates ForInstallation()
    {
        var url = typeof(ReleaseUpdates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "UpdateRepository").Value!;
        return new(new UpdateManager(new StableReleaseSource(url)));
    }

    internal async Task CheckAsync()
    {
        if (closed || State.IsBusy || ManualFeedback != null) return;
        Set(new(UpdatePhase.Checking, "Checking for updates..."));
        try
        {
            if (!manager.IsInstalled)
            {
                Set(new(UpdatePhase.Idle, "Updates require an installed build."));
                return;
            }
            downloaded = manager.UpdatePendingRestart;
            candidate = await manager.CheckForUpdatesAsync();
            if (downloaded != null && (candidate == null || downloaded.Version >= candidate.TargetFullRelease.Version))
                Ready(downloaded);
            else if (candidate == null)
                Set(new(UpdatePhase.Idle, "No updates available"));
            else
                Available($"ReshadeDBD {candidate.TargetFullRelease.Version} is available.");
        }
        catch (Exception)
        {
            if (downloaded != null && (candidate == null || downloaded.Version >= candidate.TargetFullRelease.Version))
                Ready(downloaded);
            else if (candidate == null)
                Set(new(UpdatePhase.Idle, "Update check failed"));
            else
                Available("Could not refresh the release information. You can retry the download.");
        }
    }

    internal async Task CheckManuallyAsync()
    {
        if (closed || !CanInvoke || State.Phase != UpdatePhase.Idle) return;
        await CheckAsync();
        if (closed || State.Phase != UpdatePhase.Idle) return;
        SetFeedback(State.Description);
        try { await Task.Delay(ManualFeedbackDuration, lifetime.Token); }
        catch (OperationCanceledException) when (closed) { return; }
        SetFeedback(null);
    }

    private void SetFeedback(string? message)
    {
        ManualFeedback = message;
        PropertyChanged?.Invoke(this, new(nameof(ManualFeedback)));
        PropertyChanged?.Invoke(this, new(nameof(Label)));
        PropertyChanged?.Invoke(this, new(nameof(CanInvoke)));
    }

    internal async Task DownloadAsync()
    {
        if (closed || State.Phase != UpdatePhase.Available || candidate == null) return;
        var update = candidate;
        var version = update.TargetFullRelease.Version.ToString();
        Set(new(UpdatePhase.Downloading, $"Downloading {version}...", version));
        var progress = new Progress<int>(value =>
        {
            if (!closed && State.Phase == UpdatePhase.Downloading)
                Set(new(UpdatePhase.Downloading, $"Downloading {version}: {value}%", version, value));
        });
        try
        {
            await manager.DownloadUpdatesAsync(update, ((IProgress<int>)progress).Report, lifetime.Token);
            Ready(update.TargetFullRelease);
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception)
        {
            Available("Download interrupted. Select the update to try again.");
        }
    }

    internal void Apply(bool reopen)
    {
        if (closed || downloaded == null) throw new InvalidOperationException("Download the update first.");
        manager.WaitExitThenApplyUpdates(downloaded, silent: false, restart: reopen);
    }

    private void Ready(VelopackAsset asset)
    {
        downloaded = asset;
        Set(new(UpdatePhase.Ready, $"ReshadeDBD {asset.Version} is ready to install.", asset.Version.ToString()));
    }

    private void Available(string detail) => Set(new(UpdatePhase.Available, detail, candidate!.TargetFullRelease.Version.ToString()));

    private void Set(UpdateState state)
    {
        if (closed || State == state) return;
        State = state;
        PropertyChanged?.Invoke(this, new(nameof(State)));
        PropertyChanged?.Invoke(this, new(nameof(Label)));
        PropertyChanged?.Invoke(this, new(nameof(CanInvoke)));
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
