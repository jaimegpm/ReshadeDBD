using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Windows;

internal static class WindowPlacement
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attr, out Rect value, int size);

    // The visible part of the native caption buttons in the bar's own units.
    public static Size CaptionButtonsSize(FrameworkElement bar, Window window, double fallbackHeight)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != 0 && GetWindowRect(handle, out var frame) &&
            DwmGetWindowAttribute(handle, 5, out var buttons, Marshal.SizeOf<Rect>()) == 0 && buttons.Right > buttons.Left)
        {
            var corner = bar.PointFromScreen(new Point(frame.Left + buttons.Left, frame.Top + buttons.Bottom));
            if (corner.X > 0 && corner.X < bar.ActualWidth && corner.Y > 0)
                return new Size(bar.ActualWidth - corner.X, corner.Y);
        }
        return new Size(3 * SystemParameters.WindowCaptionButtonWidth, fallbackHeight);
    }

    public static Thickness MaximizedInset(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (window.WindowState != WindowState.Maximized || !GetWindowRect(handle, out var frame)) return default;
        var work = Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        return new Thickness(Math.Max(0, work.Left - frame.Left) / dpi.DpiScaleX, Math.Max(0, work.Top - frame.Top) / dpi.DpiScaleY,
            Math.Max(0, frame.Right - work.Right) / dpi.DpiScaleX, Math.Max(0, frame.Bottom - work.Bottom) / dpi.DpiScaleY);
    }

    public static void Style(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        int dark = 1, caption = 0x181818;
        DwmSetWindowAttribute(handle, 20, ref dark, 4);
        DwmSetWindowAttribute(handle, 35, ref caption, 4);
    }

    internal static double Scale(Forms.Screen screen)
    {
        var rect = screen.WorkingArea;
        var monitor = MonitorFromPoint(new System.Drawing.Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2), 2);
        return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96d : 1;
    }

    public static Placement? Capture(Window window, Placement? last)
    {
        if (window.WindowState != WindowState.Normal)
            return last == null ? null : last with
            {
                Maximized = window.WindowState == WindowState.Maximized
            };
        var h = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(h, out var bounds))
            return last;
        var monitor = Forms.Screen.FromHandle(h);
        var work = monitor.WorkingArea;
        var scale = Scale(monitor);
        return new(monitor.DeviceName, (bounds.Left - work.Left) / scale, (bounds.Top - work.Top) / scale, (bounds.Right - bounds.Left) / scale, (bounds.Bottom - bounds.Top) / scale, false);
    }

    public static void Restore(Window window, Placement? saved)
    {
        Style(window);
        var screen = Forms.Screen.AllScreens.FirstOrDefault(m => m.DeviceName == saved?.Monitor) ?? Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        var area = screen.WorkingArea;
        var scale = Scale(screen);
        var width = Math.Clamp((int)((saved?.Width ?? window.Width) * scale), Math.Min(area.Width, 650), area.Width);
        var height = Math.Clamp((int)((saved?.Height ?? window.Height) * scale), Math.Min(area.Height, 460), area.Height);
        var x = saved == null ? (area.Width - width) / 2 : (int)(saved.X * scale);
        var y = saved == null ? (area.Height - height) / 2 : (int)(saved.Y * scale);
        SetWindowPos(new WindowInteropHelper(window).Handle, 0, area.Left + Math.Clamp(x, 0, area.Width - width), area.Top + Math.Clamp(y, 0, area.Height - height), width, height, 0x14);
        if (saved?.Maximized == true)
            window.WindowState = WindowState.Maximized;
    }
}
