using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace ReshadeDBD.Windows;

internal sealed class StableReleaseSource(string repository, IFileDownloader? downloader = null)
    : SimpleWebSource(repository + "/releases/latest/download/", downloader, timeout: 0.5)
{
    // Keep an offered package available even if a newer release is published before the user clicks.
    public override Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken)
    {
        if (Path.GetFileName(releaseEntry.FileName) != releaseEntry.FileName) throw new InvalidDataException("Invalid release asset name.");
        var tag = "v" + Uri.EscapeDataString(releaseEntry.Version.ToString());
        var source = new SimpleWebSource(repository + "/releases/download/" + tag + "/", Downloader);
        return source.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken);
    }
}
