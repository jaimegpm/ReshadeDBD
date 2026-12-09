using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ReshadeDBD.Library;
using ReshadeDBD.Views;
using ReshadeDBD.Windows;

internal static class PresetConfirmationChecks
{
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges edges);
    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }

    internal static void Geometry(Action<bool, string> check)
    {
        var clients = new Rectangle[] { new(-3440, -180, 3440, 1440), new(1920, 0, 3840, 2160), new(40, 100, 800, 600), new(-430, 80, 460, 240) };
        foreach (var client in clients)
        foreach (var scale in new[] { 1, 1.25, 1.5, 2 })
        {
            var area = PresetConfirmation.ContentArea(client, (int)Math.Ceiling(16 * scale));
            var bounds = PresetConfirmation.CenterAtTop(area, new System.Windows.Size(380, 50), scale);
            if (!client.Contains(bounds) || bounds.Top <= client.Top || Math.Abs((bounds.Left - client.Left) - (client.Right - bounds.Right)) > 1)
                throw new InvalidOperationException("The confirmation left the visible game area.");
        }
        check(PresetConfirmation.CenterAtTop(new(0, 0, 100, 8), new System.Windows.Size(80, 40), 1).IsEmpty,
            "confirmations fit scaled, ultrawide and offset displays and stay hidden when even one line will not fit");
    }

    internal static async Task Desktop(Window game)
    {
        var hwnd = new WindowInteropHelper(game).Handle;
        var notice = new PresetConfirmation();
        var selection = new PresetSelection(new("example.ini", "example.ini", null), "Ormond", true);
        nint Handle() => (PresentationSource.FromVisual(notice) as HwndSource)?.Handle ?? 0;
        Rectangle Bounds()
        {
            GetWindowRect(Handle(), out var r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
        async Task Until(Func<bool> condition)
        {
            using var timeout = new CancellationTokenSource(3000);
            while (!condition()) await Task.Delay(20, timeout.Token);
        }
        try
        {
            notice.ShowFor(hwnd, selection, 135);
            await Until(() => Handle() != 0 && notice.ActualHeight > 0);
            await Task.Delay(100);
            var stamp = Handle();
            var bounds = Bounds();
            var center = new System.Drawing.Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            const int passiveStyles = 0x08000000 | 0x80000 | 0x80 | 0x20;
            if (ForegroundWindow.GetForegroundWindow() != hwnd || (GetWindowLongW(stamp, -20) & passiveStyles) != passiveStyles ||
                GetAncestor(WindowFromPoint(center), 2) != hwnd || !GameScreen.Client(hwnd).Contains(bounds) || notice.Context.Text != "Pack default for Ormond")
                throw new InvalidOperationException("The confirmation took focus, intercepted input or missed the game bounds.");
            var previousLeft = game.Left;
            game.Left = previousLeft + 32;
            await Until(() => Bounds().X != bounds.X);
            notice.ShowFor(hwnd, new(new("next.ini", "next.ini", null)), 100);
            if (Handle() != stamp || notice.Context.IsVisible || notice.Title.Text != "next preset applied")
                throw new InvalidOperationException("A newer switch must replace the visible confirmation.");
            await Task.Delay(1000);
            if (Handle() == 0) throw new InvalidOperationException("The confirmation expired early.");
            await Until(() => Handle() == 0);
            if (ForegroundWindow.GetForegroundWindow() != hwnd) throw new InvalidOperationException("Dismissing the notice changed focus.");
            game.Left = previousLeft;
            notice.ShowFor(hwnd, selection, 100);
            var other = new Window { Width = 100, Height = 100, ShowInTaskbar = false };
            try
            {
                other.Show();
                other.Activate();
                await Until(() => Handle() == 0);
                notice.ShowFor(hwnd, selection, 100);
                if (Handle() != 0 || !other.IsActive) throw new InvalidOperationException("A confirmation appeared over another app.");
            }
            finally { other.Close(); }
            game.Activate();
            Console.WriteLine("PASS  the real Windows confirmation preserves game focus and click-through, follows the window, replaces old text and disappears on timeout or Alt+Tab");
        }
        finally { notice.Dismiss(); }
    }
}
