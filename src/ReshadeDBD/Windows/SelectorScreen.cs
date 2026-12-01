using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Windows;

internal static class SelectorScreen
{
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);

    public static Forms.Screen Choose(nint previous, SelectorPosition? saved) =>
        Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == saved?.Monitor) ??
        (previous == 0 ? Forms.Screen.FromPoint(Forms.Cursor.Position) : Forms.Screen.FromHandle(previous));

    public static Rectangle Bounds(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var r);
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    public static void Move(Window window, Rectangle bounds) =>
        SetWindowPos(new WindowInteropHelper(window).EnsureHandle(), 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x14);
}
