using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace ReshadeDBD.Installer;

internal static class InstallFolder
{
    private const string PackageId = "ReshadeDBD.Desktop";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + PackageId;
    private static readonly string[] InstalledFiles = { "current", "packages", "Update.exe", "ReshadeDBD.exe" };

    internal static void Validate(string path)
    {
        if (!Path.IsPathRooted(path)) throw new IOException("Choose a folder on a local drive.");
        var folder = new DirectoryInfo(path);
        if (folder.Parent == null || folder.FullName.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Choose a dedicated folder on a local drive.");
        if (File.Exists(folder.FullName) || (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0))
            throw new IOException("Choose a folder instead of a file or directory link.");
        var installed = RegisteredLocation();
        if (installed != null)
        {
            if (Same(installed, folder.FullName) && IsInstallation(folder.FullName) && HasOnlyAppFiles(folder)) return;
            if (Within(folder.FullName, installed) || Within(installed, folder.FullName))
                throw new IOException("Choose a separate folder outside the current installation.");
            for (var parent = folder.Parent; parent != null; parent = parent.Parent)
                if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("To move this installation, select the destination directly instead of through a directory link.");
        }
        if (folder.Exists && folder.EnumerateFileSystemInfos().Any())
            throw new IOException("Choose an empty folder for ReshadeDBD. This folder contains other files.");
    }

    internal static void Install(string path, string setup)
    {
        using var guard = new Mutex(false, @"Local\ReshadeDBD.Install");
        try { if (!guard.WaitOne(0)) throw new IOException("Another installation is running. Please wait for it to finish."); }
        catch (AbandonedMutexException) { }
        try
        {
            Validate(path);
            var target = Path.GetFullPath(path).TrimEnd('\\');
            var previous = RegisteredLocation();
            CloseRunningApp();
            using var installer = Process.Start(new ProcessStartInfo(setup, $"--silent --installto \"{target}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            installer.BeginOutputReadLine();
            installer.BeginErrorReadLine();
            installer.WaitForExit();
            if (installer.ExitCode != 0 || !Same(target, RegisteredLocation()) || !IsInstallation(target))
                throw new IOException("Windows could not install ReshadeDBD. Check free space and write access to the selected folder and try again.");
            if (previous != null && !Same(previous, target)) RetirePrevious(previous, target);
        }
        finally { guard.ReleaseMutex(); }
    }

    private static void CloseRunningApp()
    {
        if (!EventWaitHandle.TryOpenExisting(@"Local\ReshadeDBD.Exit", out var signal)) return;
        using (signal) signal.Set();
        using var running = new Mutex(false, @"Local\ReshadeDBD.Library");
        try { if (!running.WaitOne(TimeSpan.FromSeconds(25))) throw new IOException("Close ReshadeDBD and try again."); }
        catch (AbandonedMutexException) { }
        running.ReleaseMutex();
    }

    private static void RetirePrevious(string previous, string target)
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (run?.GetValue("ReshadeDBD") is string command && command.Equals($"\"{previous}\\ReshadeDBD.exe\" --tray", StringComparison.OrdinalIgnoreCase))
                run.SetValue("ReshadeDBD", $"\"{target}\\ReshadeDBD.exe\" --tray");

            var old = new DirectoryInfo(previous);
            if (!old.Exists) return;
            if (old.Parent != null && (old.Attributes & FileAttributes.ReparsePoint) == 0 && IsInstallation(previous) && HasOnlyAppFiles(old))
            {
                FileSystem.DeleteDirectory(previous, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        Console.WriteLine($"ReshadeDBD is installed in {target}. The previous folder was kept at {previous}.");
    }

    private static string? RegisteredLocation()
    {
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var entry = user.OpenSubKey(UninstallKey);
        return entry?.GetValue("InstallLocation") is string folder && Directory.Exists(folder) ? Path.GetFullPath(folder).TrimEnd('\\') : null;
    }

    private static bool IsInstallation(string path)
    {
        var manifest = Path.Combine(path, "current", "sq.version");
        return File.Exists(Path.Combine(path, "ReshadeDBD.exe")) && File.Exists(Path.Combine(path, "Update.exe")) &&
            File.Exists(manifest) && XDocument.Load(manifest).Descendants().Any(x => x.Name.LocalName == "id" && x.Value == PackageId);
    }

    private static bool HasOnlyAppFiles(DirectoryInfo folder) =>
        folder.EnumerateFileSystemInfos().All(x => InstalledFiles.Contains(x.Name, StringComparer.OrdinalIgnoreCase) && (x.Attributes & FileAttributes.ReparsePoint) == 0);

    private static bool Same(string left, string? right) => string.Equals(left.TrimEnd('\\'), right?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static bool Within(string path, string parent) => path.TrimEnd('\\').StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
