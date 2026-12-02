using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using ReshadeDBD.Controls;

namespace ReshadeDBD.Windows;

// Reports the drawn caption buttons to Windows as the native ones, which is what opens snap layouts over maximize.
internal sealed class CaptionHitTest
{
    private const int NcHitTest = 0x84, NcMouseMove = 0xA0, NcLeftDown = 0xA1, NcLeftUp = 0xA2, NcLeftDouble = 0xA3, NcMouseLeave = 0x2A2;
    private const uint TrackLeave = 0x2, TrackNonClient = 0x10;
    private readonly Window window;
    private readonly CaptionButton[] buttons;
    private CaptionButton? down;

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTracking
    {
        public int Size;
        public uint Flags;
        public nint Window;
        public uint HoverTime;
    }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref MouseTracking tracking);

    public CaptionHitTest(HwndSource source, Window window, CaptionButton[] buttons)
    {
        this.window = window;
        this.buttons = buttons;
        source.AddHook(Hook);
    }

    private nint Hook(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case NcHitTest when At(lParam) is { } button:
                handled = true;
                return button.HitCode;
            case NcMouseMove:
                Highlight(Coded(wParam));
                // Windows only reports the pointer leaving the frame to a window that asked for it.
                var tracking = new MouseTracking { Size = Marshal.SizeOf<MouseTracking>(), Flags = TrackLeave | TrackNonClient, Window = handle };
                TrackMouseEvent(ref tracking);
                break;
            case NcMouseLeave:
                Highlight(null);
                Hold(null);
                break;
            case NcLeftDown or NcLeftDouble when Coded(wParam) is { } button:
                Hold(button);
                handled = true;
                break;
            case NcLeftUp:
                var released = Coded(wParam);
                var pressed = down;
                Hold(null);
                if (released == null) break;
                handled = true;
                if (released == pressed) released.Press();
                break;
        }
        return 0;
    }

    private CaptionButton? Coded(nint code) => buttons.FirstOrDefault(b => b.HitCode == code);

    private CaptionButton? At(nint position)
    {
        if (PresentationSource.FromVisual(window) == null) return null;
        var point = new Point((short)(position & 0xFFFF), (short)((position >> 16) & 0xFFFF));
        // The outer edge of a resizable window stays a resize handle, as it does over the native buttons.
        if (window.WindowState == WindowState.Normal && WindowChrome.GetWindowChrome(window) is { } chrome)
        {
            var inside = window.PointFromScreen(point);
            if (inside.Y < chrome.ResizeBorderThickness.Top || inside.X >= window.ActualWidth - chrome.ResizeBorderThickness.Right) return null;
        }
        return buttons.FirstOrDefault(b => b.IsVisible && new Rect(b.RenderSize).Contains(b.PointFromScreen(point)));
    }

    private void Highlight(CaptionButton? hot)
    {
        foreach (var button in buttons) button.IsHot = button == hot;
    }

    private void Hold(CaptionButton? held)
    {
        down = held;
        foreach (var button in buttons) button.IsDown = button == held;
    }
}
