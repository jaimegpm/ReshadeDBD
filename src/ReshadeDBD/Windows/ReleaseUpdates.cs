using ReshadeDBD.Storage;
using Velopack;

namespace ReshadeDBD.Windows;

internal static class ReleaseUpdates
{
    public static bool IsValid(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
            return false;
        return uri.IsFile || (uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo));
    }

    public static async Task<string> CheckAsync(SettingsStore settings)
    {
        var source = settings.Current.UpdateSource;
        if (string.IsNullOrWhiteSpace(source))
        {
            var files = new[] { Path.Combine(AppContext.BaseDirectory, "update-source.txt"), Path.Combine(settings.Root, "update-source.txt") };
            var file = files.FirstOrDefault(File.Exists);
            if (file == null)
                return "Choose an update location to receive new releases.";
            source = (await File.ReadAllTextAsync(file)).Trim();
        }
        if (!IsValid(source))
            return "The update location is invalid.";
        var uri = new Uri(source);
        var manager = new UpdateManager(uri.IsFile ? uri.LocalPath : uri.AbsoluteUri);
        if (!manager.IsInstalled)
            return "Running a development build.";
        var update = await manager.CheckForUpdatesAsync();
        if (update == null)
            return "You are running the latest version on this channel.";
        await manager.DownloadUpdatesAsync(update);
        return "An update is ready for the next launch.";
    }
}
