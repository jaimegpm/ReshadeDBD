using System.Diagnostics;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ReshadeDBD.Integration;

namespace ReshadeDBD.Windows;

internal static class ForegroundWindow
{
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref int length);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct NativeInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    public static bool IsGame(nint window, GameInstallation game)
    {
        if (window == 0) return false;
        GetWindowThreadProcessId(window, out var id);
        using var process = OpenProcess(0x1000, false, id);
        if (process.IsInvalid) return false;
        var length = game.Binary.Length + 1;
        var path = new StringBuilder(length);
        return QueryFullProcessImageName(process, 0, path, ref length) &&
            string.Equals(path.ToString(), game.Binary, StringComparison.OrdinalIgnoreCase);
    }

    public static nint FindGame(GameInstallation game, nint preferred)
    {
        if (IsGame(preferred, game)) return preferred;
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(game.Binary));
        try
        {
            foreach (var process in processes)
            {
                var window = process.MainWindowHandle;
                if (IsGame(window, game)) return window;
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        return 0;
    }

    public static bool Activate(nint window)
    {
        if (window == 0 || !IsWindow(window)) return false;
        if (IsIconic(window)) ShowWindowAsync(window, 9);
        return GetForegroundWindow() == window || SetForegroundWindow(window);
    }

    public static void FinishGameActivation(nint target, GameInstallation game)
    {
        var current = GetForegroundWindow();
        if (current == target) return;
        GetWindowThreadProcessId(current, out var process);
        // Keep a deliberate switch to another application while ReShade confirms the preset.
        if ((current == 0 || process == Environment.ProcessId) && IsGame(target, game)) Activate(target);
    }

    public static bool Tap(int key)
    {
        NativeInput[] input = [new() { Type = 1, Key = (ushort)key }, new() { Type = 1, Key = (ushort)key, Flags = 2 }];
        return SendInput(2, input, Marshal.SizeOf<NativeInput>()) == 2;
    }

    public static void ReleaseOpenerModifiers(ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Control) && GetAsyncKeyState(0x11) >= 0) Key(0x11, true);
        if (modifiers.HasFlag(ModifierKeys.Shift) && GetAsyncKeyState(0x10) >= 0) Key(0x10, true);
        if (modifiers.HasFlag(ModifierKeys.Alt) && GetAsyncKeyState(0x12) >= 0) Key(0x12, true);
    }

    public static void Key(int key, bool release)
    {
        var input = new NativeInput { Type = 1, Key = (ushort)key, Flags = release ? 2u : 0 };
        if (SendInput(1, [input], Marshal.SizeOf<NativeInput>()) != 1)
            throw new InvalidOperationException("Windows could not deliver the ReShade shortcut. Run the game and ReshadeDBD at the same permission level.");
    }
}
