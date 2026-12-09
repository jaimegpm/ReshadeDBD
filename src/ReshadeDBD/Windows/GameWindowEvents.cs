using System.Runtime.InteropServices;

namespace ReshadeDBD.Windows;

internal sealed class GameWindowEvents : IDisposable
{
    private const uint Foreground = 3, LocationChanged = 0x800B;
    private delegate void EventCallback(nint hook, uint type, nint hwnd, int id, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, EventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    private readonly EventCallback callback;
    private nint foreground, location;

    public GameWindowEvents(Action<nint> changed, nint trackBounds = 0)
    {
        callback = (_, type, window, id, child, _, _) =>
        {
            if (type == Foreground || window == trackBounds && id == 0 && child == 0) changed(window);
        };
        foreground = SetWinEventHook(Foreground, Foreground, 0, callback, 0, 0, 0);
        if (foreground == 0) throw new InvalidOperationException("Windows could not monitor foreground changes.");
        if (trackBounds == 0) return;
        var thread = GetWindowThreadProcessId(trackBounds, out var process);
        if (thread != 0) location = SetWinEventHook(LocationChanged, LocationChanged, 0, callback, process, thread, 0);
        if (location != 0) return;
        Dispose();
        throw new InvalidOperationException("Windows could not monitor the game window.");
    }

    public void Dispose()
    {
        if (foreground != 0) UnhookWinEvent(foreground);
        if (location != 0) UnhookWinEvent(location);
        foreground = location = 0;
        GC.KeepAlive(callback);
    }
}
