using Velopack;

namespace ReshadeDBD.Windows;

internal static class ReleaseUpdates
{
    public static async Task<string> CheckAsync(string data)
    {
        var sourceFile=new[] { Path.Combine(data,"update-source.txt"), Path.Combine(AppContext.BaseDirectory,"update-source.txt") }.FirstOrDefault(File.Exists);
        if(sourceFile==null) return "No update channel configured.";
        var source=(await File.ReadAllTextAsync(sourceFile)).Trim();
        if(!(Uri.TryCreate(source,UriKind.Absolute,out var uri) && (uri.Scheme=="https" || uri.IsFile))) return "The update channel is invalid.";
        var manager=new UpdateManager(source);
        if(!manager.IsInstalled) return "Running a development build.";
        var update=await manager.CheckForUpdatesAsync();
        if(update==null) return "You are running the latest version on this channel.";
        await manager.DownloadUpdatesAsync(update);
        return "An update is ready for the next launch.";
    }
}
