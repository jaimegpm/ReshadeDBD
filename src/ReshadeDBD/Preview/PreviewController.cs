using System.Diagnostics;
using System.Globalization;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Preview;

internal sealed class PreviewController(string root)
{
    private Process? current;
    private EventWaitHandle? closeRequest;
    private Task finished = Task.CompletedTask;
    private bool starting;

    public async Task OpenAsync(GameInstallation game, Pack pack, Preset preset, Realm map, Func<bool> canOpen)
    {
        if (starting)
            return;
        starting = true;
        try
        {
            await CloseAsync();
            if (!canOpen())
                return;
            var signal = @"Local\ReshadeDBD.Preview." + Guid.NewGuid().ToString("N");
            var close = new EventWaitHandle(false, EventResetMode.ManualReset, signal);
            var arguments = new[] { "--preview", pack.Id, preset.RelativePath, map.Name, game.Root, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), signal };
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);

            try
            {
                current = Process.Start(start) ?? throw new IOException("Windows could not start the preview.");
            }
            catch
            {
                close.Dispose();
                throw;
            }
            closeRequest = close;
            finished = ObserveAsync(current, close);
        }
        finally
        {
            starting = false;
        }
    }

    public Task CloseAsync()
    {
        closeRequest?.Set();
        return finished;
    }

    private async Task ObserveAsync(Process process, EventWaitHandle close)
    {
        try
        {
            await process.WaitForExitAsync();
            PreviewSessions.Clean(root, process.Id);
        }
        finally
        {
            if (current == process)
            {
                current = null;
                closeRequest = null;
            }
            close.Dispose();
            process.Dispose();
        }
    }
}

internal static class PreviewSessions
{
    public static string Folder(string root, int processId) => Path.Combine(root, "Preview", "session-" + processId);

    public static void CleanInactive(string root)
    {
        var preview = Path.Combine(root, "Preview");
        if (!Directory.Exists(preview))
            return;
        foreach (var directory in Directory.GetDirectories(preview, "session-*"))
        {
            var name = Path.GetFileName(directory);
            if (!int.TryParse(name.AsSpan("session-".Length), out var id) || id <= 0)
                continue;
            try
            {
                using var process = Process.GetProcessById(id);
                if (!process.HasExited)
                    continue;
            }
            catch (ArgumentException) { }
            Clean(root, id);
        }
    }

    public static void Clean(string root, int id)
    {
        var session = new DirectoryInfo(Folder(root, id));
        try
        {
            if (!session.Exists || session.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return;
            var log = Path.Combine(session.FullName, "ReShade.log");
            if (File.Exists(log))
                File.Copy(log, Path.Combine(session.Parent!.FullName, "last-session.log"), true);
            session.Delete(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
