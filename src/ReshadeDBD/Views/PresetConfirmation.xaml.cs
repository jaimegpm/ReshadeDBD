using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReshadeDBD.Library;
using ReshadeDBD.Windows;
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace ReshadeDBD.Views;

public partial class PresetConfirmation : UserControl
{
    private const int Popup = unchecked((int)0x80000000), NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;
    private const uint ShowWithoutActivation = 0x0040 | 0x0010;
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    private readonly DispatcherTimer lifetime = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private HwndSource? popup;
    private GameWindowEvents? events;
    private DispatcherOperation? layout;
    private nint target;

    public PresetConfirmation()
    {
        InitializeComponent();
        lifetime.Tick += (_, _) => Dismiss();
    }

    internal void ShowFor(nint game, PresetSelection selection, int zoom)
    {
        if (target != game) Dismiss();
        if (game == 0 || ForegroundWindow.GetForegroundWindow() != game) { Dismiss(); return; }
        target = game;
        Title.Text = $"{selection.Preset.Name} preset applied";
        var detail = selection.Detail;
        Context.Text = detail;
        Context.Visibility = detail == null ? Visibility.Collapsed : Visibility.Visible;
        Surface.LayoutTransform = zoom == 100 ? Transform.Identity : new ScaleTransform(zoom / 100d, zoom / 100d);
        lifetime.Stop();
        Position();
        if (popup != null) lifetime.Start();
    }

    private void WindowChanged(nint window)
    {
        if (layout?.Status == DispatcherOperationStatus.Pending) return;
        layout = Dispatcher.InvokeAsync(Position, DispatcherPriority.Input);
    }

    private void Position()
    {
        try
        {
            var client = GameScreen.Client(target);
            if (client.IsEmpty) { Dismiss(); return; }
            var screen = Screen.FromRectangle(client);
            var area = Rectangle.Intersect(client, screen.WorkingArea);
            var scale = WindowPlacement.Scale(screen);
            var inset = (int)Math.Ceiling((double)FindResource("ConfirmationInset") * scale);
            var available = ContentArea(area, inset);
            if (available.IsEmpty) { Dismiss(); return; }
            Measure(new Size(available.Width / scale, double.PositiveInfinity));
            var bounds = CenterAtTop(available, DesiredSize, scale);
            if (bounds.IsEmpty) { Dismiss(); return; }
            events ??= new GameWindowEvents(WindowChanged, target);
            if (popup == null)
            {
                // The input-transparent surface is created on the game monitor before its first visible frame.
                var options = new HwndSourceParameters("ReshadeDBD preset confirmation", bounds.Width, bounds.Height)
                {
                    WindowStyle = Popup, ExtendedWindowStyle = NoActivate | ToolWindow | Transparent,
                    UsesPerPixelOpacity = true, TreatAsInputRoot = false, PositionX = bounds.X, PositionY = bounds.Y
                };
                popup = new HwndSource(options) { SizeToContent = SizeToContent.Manual };
                popup.RootVisual = this;
            }
            if (ForegroundWindow.GetForegroundWindow() != target ||
                !SetWindowPos(popup.Handle, -1, bounds.X, bounds.Y, bounds.Width, bounds.Height, ShowWithoutActivation)) Dismiss();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException)
        {
            Trace.TraceWarning("Could not display the preset confirmation. " + ex.Message);
            Dismiss();
        }
    }

    internal static Rectangle ContentArea(Rectangle area, int inset)
    {
        if (area.Width <= 0 || area.Height <= 0) return Rectangle.Empty;
        var x = Math.Min(inset, area.Width / 8);
        var y = Math.Min(inset, area.Height / 8);
        return Rectangle.Inflate(area, -x, -y);
    }

    internal static Rectangle CenterAtTop(Rectangle available, Size desired, double scale)
    {
        var width = Math.Min(available.Width, (int)Math.Ceiling(desired.Width * scale));
        var height = (int)Math.Ceiling(desired.Height * scale);
        if (width <= 0 || height <= 0 || height > available.Height) return Rectangle.Empty;
        return new(available.Left + (available.Width - width) / 2, available.Top, width, height);
    }

    internal void Dismiss()
    {
        target = 0;
        lifetime.Stop();
        layout?.Abort();
        layout = null;
        events?.Dispose();
        events = null;
        popup?.Dispose();
        popup = null;
    }
}
