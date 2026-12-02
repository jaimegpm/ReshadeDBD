using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ReshadeDBD.Detection;
using ReshadeDBD.Integration;

namespace ReshadeDBD.Windows;

internal static class GameScreen
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Bounds => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int Cloaked(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int FrameBounds(nint hwnd, int attribute, out Rect rect, int size);

    public static Rectangle Client(nint window)
    {
        if (window == 0 || ForegroundWindow.GetForegroundWindow() != window || IsIconic(window) || !IsWindowVisible(window) ||
            !GetClientRect(window, out var rect)) return Rectangle.Empty;
        var origin = new Point();
        return ClientToScreen(window, ref origin) ? new(origin, rect.Bounds.Size) : Rectangle.Empty;
    }

    public static bool Clear(nint window, Rectangle box, Rectangle client)
    {
        if (box.IsEmpty || Client(window) != client || !client.Contains(box) ||
            !System.Windows.Forms.Screen.FromRectangle(box).Bounds.Contains(box)) return false;
        var inspected = 0;
        for (var above = GetWindow(window, 3); above != 0; above = GetWindow(above, 3))
        {
            if (++inspected > 1024) return false;
            if (!IsWindowVisible(above) || IsIconic(above)) continue;
            if (FrameBounds(above, 9, out var rect, 16) != 0 && !GetWindowRect(above, out rect)) return false;
            if (!rect.Bounds.IntersectsWith(box)) continue;
            if (Cloaked(above, 14, out var hidden, 4) == 0 && hidden != 0) continue;
            if (GetLayeredWindowAttributes(above, out _, out var alpha, out var flags) && (flags & 2) != 0 && alpha == 0) continue;
            return false;
        }
        return true;
    }

    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint dest, int x, int y, int w, int h, nint source, int sx, int sy, int sw, int sh, uint operation);

    public static PixelBand? Capture(nint window, Rectangle box, Rectangle client, Size size)
    {
        if (!Clear(window, box, client)) return null;
        try { return Copy(window, box, client, size); }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (ExternalException) { return null; }
    }

    private static PixelBand? Copy(nint window, Rectangle box, Rectangle client, Size size)
    {
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            if (size == box.Size) graphics.CopyFromScreen(box.Location, Point.Empty, size, CopyPixelOperation.SourceCopy);
            else
            {
                using var desktop = Graphics.FromHwnd(0);
                var source = desktop.GetHdc();
                var dest = graphics.GetHdc();
                try
                {
                    SetStretchBltMode(dest, 4);
                    if (!StretchBlt(dest, 0, 0, size.Width, size.Height, source, box.X, box.Y, box.Width, box.Height, 0x00CC0020)) return null;
                }
                finally { graphics.ReleaseHdc(dest); desktop.ReleaseHdc(source); }
            }
        }
        return Clear(window, box, client) ? PixelBand.Read(bitmap, new(Point.Empty, size)) : null;
    }
}

internal sealed class GameFocus : IDisposable
{
    private delegate void EventCallback(nint hook, uint type, nint hwnd, int id, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, EventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    private readonly EventCallback callback;
    private nint hook;

    public GameFocus(Action<nint> changed)
    {
        callback = (_, _, window, _, _, _, _) => changed(window);
        hook = SetWinEventHook(3, 3, 0, callback, 0, 0, 0);
        if (hook == 0) throw new InvalidOperationException("Windows could not monitor foreground changes.");
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWinEvent(hook);
        hook = 0;
        GC.KeepAlive(callback);
    }
}
