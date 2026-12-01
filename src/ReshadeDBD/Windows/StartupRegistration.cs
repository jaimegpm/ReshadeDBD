using Microsoft.Win32;

namespace ReshadeDBD.Windows;

// Starts the app in the notification area when the user signs in to Windows.
internal static class StartupRegistration
{
    public const string TrayArgument = "--tray";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ReshadeDBD";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{Launcher}\" {TrayArgument}");
        else key.DeleteValue(ValueName, false);
    }

    // Velopack keeps a stable launcher beside the versioned app folder, so the entry survives every update.
    private static string Launcher
    {
        get
        {
            var executable = Environment.ProcessPath!;
            var folder = Path.GetDirectoryName(executable)!;
            var launcher = Path.Combine(Path.GetDirectoryName(folder)!, Path.GetFileName(executable));
            return Path.GetFileName(folder).Equals("current", StringComparison.OrdinalIgnoreCase) && File.Exists(launcher) ? launcher : executable;
        }
    }
}
