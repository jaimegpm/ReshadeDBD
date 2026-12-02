using System.ComponentModel;
using System.Reflection;
using Velopack;

namespace ReshadeDBD.Windows;

public enum UpdatePhase { Idle, Checking, Available, Downloading, Ready }

public sealed record UpdateState(UpdatePhase Phase, string Description, string? Version = null, int Percent = 0)
{
    public bool IsBusy => Phase is UpdatePhase.Checking or UpdatePhase.Downloading;
    public bool HasDownload => Phase is UpdatePhase.Available or UpdatePhase.Ready;
    public string Action => Phase switch
    {
        UpdatePhase.Available => $"Download ReshadeDBD {Version}",
        UpdatePhase.Ready => $"Install ReshadeDBD {Version}",
        UpdatePhase.Checking or UpdatePhase.Downloading => Description,
        _ => "Check for updates"
    };
}

public sealed class ReleaseUpdates : INotifyPropertyChanged, IDisposable
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);
    private readonly UpdateManager manager;
    private readonly CancellationTokenSource lifetime = new();
    private UpdateInfo? candidate;
    private VelopackAsset? downloaded;
    private bool closed;
    public UpdateState State { get; private set; } = new(UpdatePhase.Idle, "Checks at startup and every 30 minutes.");
    public event PropertyChangedEventHandler? PropertyChanged;

    internal ReleaseUpdates(UpdateManager manager) => this.manager = manager;

    internal static ReleaseUpdates ForInstallation()
    {
        var url = typeof(ReleaseUpdates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "UpdateRepository").Value!;
        return new(new UpdateManager(new StableReleaseSource(url)));
    }

    internal async Task CheckAsync()
    {
        if (closed || State.IsBusy) return;
        Set(new(UpdatePhase.Checking, "Checking for updates..."));
        try
        {
            if (!manager.IsInstalled)
            {
                Set(new(UpdatePhase.Idle, "Updates are available in installed builds."));
                return;
            }
            downloaded = manager.UpdatePendingRestart;
            candidate = await manager.CheckForUpdatesAsync();
            if (downloaded != null && (candidate == null || downloaded.Version >= candidate.TargetFullRelease.Version))
                Ready(downloaded);
            else if (candidate == null)
                Set(new(UpdatePhase.Idle, "You have the latest version."));
            else
                Available($"ReshadeDBD {candidate.TargetFullRelease.Version} is available.");
        }
        catch (Exception)
        {
            if (downloaded != null && (candidate == null || downloaded.Version >= candidate.TargetFullRelease.Version))
                Ready(downloaded);
            else if (candidate == null)
                Set(new(UpdatePhase.Idle, "Could not check for updates. Try again when you are online."));
            else
                Available("Could not refresh the release information. You can retry the download.");
        }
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
            Available("Download interrupted. Select the download button to try again.");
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
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
