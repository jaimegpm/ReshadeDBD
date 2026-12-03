using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market.Publisher;

internal static class Processes
{
    public static async Task<string> Run(string command, IEnumerable<string> args, string? directory = null,
        string? input = null, bool renderer = false, int seconds = 90)
    {
        var info = new ProcessStartInfo(command)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, WorkingDirectory = directory ?? Environment.CurrentDirectory, StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        if (renderer)
        {
            info.Environment.Clear();
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            info.Environment["SystemRoot"] = windows;
            info.Environment["WINDIR"] = windows;
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            info.Environment["ProgramFiles"] = programs;
            info.Environment["ProgramW6432"] = programs;
            info.Environment["DOTNET_ROOT"] = Path.Combine(programs,"dotnet");
            info.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
            info.Environment["PATH"] = Path.Combine(windows, "System32");
            info.Environment["TMP"] = info.Environment["TEMP"] = directory!;
        }
        using var process = Process.Start(info) ?? throw new IOException("Could not start " + Path.GetFileName(command) + ".");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var stdout = Read(process.StandardOutput,4*1024*1024,timeout.Token);
        var stderr = Read(process.StandardError,64*1024,timeout.Token);
        try
        {
            if (input != null) await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var output = await stdout;
            string error = (await stderr).Trim();
            if (process.ExitCode != 0) throw new IOException(Path.GetFileName(command) + " failed. " + error[..Math.Min(error.Length, 800)]);
            return output;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            throw new TimeoutException(Path.GetFileName(command) + " timed out.");
        }
    }

    private static async Task<string> Read(StreamReader reader, int limit, CancellationToken token)
    {
        var result = new StringBuilder();
        char[] buffer = new char[4096];
        int count;
        bool oversized = false;
        while ((count = await reader.ReadAsync(buffer,token)) > 0)
        {
            if (count > limit-result.Length) oversized = true;
            else if (!oversized) result.Append(buffer,0,count);
        }
        if (oversized) throw new InvalidDataException("A provider returned too much output.");
        return result.ToString();
    }

    public static async Task<JsonElement> Gh(string endpoint, object? body = null, string? method = null)
    {
        var args = new List<string> { "api", endpoint };
        string? input = null;
        if (body != null)
        {
            args.AddRange(["--method", method ?? "POST", "--input", "-"]);
            input = JsonSerializer.Serialize(body, MarketJson.Options);
        }
        var output = await Run("gh", args, input: input);
        return string.IsNullOrWhiteSpace(output) ? default : JsonSerializer.Deserialize<JsonElement>(output);
    }
}

internal sealed class Job : IDisposable
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ReshadeDBD.Market"));
    public string Folder { get; } = Path.Combine(Root, Guid.NewGuid().ToString("N"));
    public Job()
    {
        Directory.CreateDirectory(Root);
        if ((File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0) throw new IOException("The temporary workspace must be local.");
        Directory.CreateDirectory(Folder);
    }
    public void Dispose()
    {
        string path = Path.GetFullPath(Folder);
        if (Path.GetDirectoryName(path) != Root || !Directory.Exists(path) ||
            (File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;

        // Git marks object files read-only on Windows.
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            if (file.IsReadOnly) file.IsReadOnly = false;
        }
        Directory.Delete(path, true);
    }
}
