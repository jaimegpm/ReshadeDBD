using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;
using ReshadeDBD.Views;
using ReshadeDBD.Windows;
using Velopack;

internal static class ShellChecks
{
    private const int NcHitTest = 0x84, NcLeftDown = 0xA1, NcLeftUp = 0xA2, Minimize = 8, Maximize = 9, Close = 20;
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges edges);
    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }

    internal static void Run(string? screenshots = null)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var temp = Directory.CreateTempSubdirectory("ReshadeDBD-offer-");
            try
            {
                VelopackApp.Build().Run();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ReshadeDBD;component/Theme/Premium.xaml", UriKind.Relative) });
                var store = new SettingsStore(temp.FullName);
                store.Change(s => s with { GuideSeen = true });
                Placement(store);
                var release = new VelopackAsset { PackageId = "ReshadeDBD.Desktop", Version = SemanticVersion.Parse("1.2.0"), Type = VelopackAssetType.Full };
                var feed = new ReleaseFeed(temp.FullName) { Next = new(release, false) };
                var shell = new MainWindow(store, new PresetLibrary(store, Path.Combine(AppContext.BaseDirectory, "Assets")), new ReleaseUpdates(feed)) { ShowActivated = false };
                var modal = shell.Modal;
                void Require(bool ok, string error) { if (!ok) throw new InvalidOperationException(error); }
                void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                shell.StartHidden();
                Wait(() => modal.IsOpen);
                Require(!shell.IsVisible && modal.Visibility == Visibility.Visible && shell.Viewport.Effect != null && feed.Downloads == 0,
                    "A release found in the tray must leave its card waiting in the hidden window without downloading.");
                Require(modal.Eyebrow.Text == "UPDATE AVAILABLE" && modal.Heading.Text == "ReshadeDBD 1.2.0", "The card must name the release it offers.");

                shell.Show();
                Wait(() => shell.IsLoaded && modal.IsVisible);
                Capture(shell, screenshots, "update-available");
                Press(modal.Dismiss);
                Wait(() => !modal.IsOpen);
                Require(modal.Visibility == Visibility.Collapsed && shell.Viewport.Effect == null && feed.Downloads == 0, "Later must restore the page and leave the release for the update entry.");
                Require(shell.Updates.Label == "Update to 1.2.0" && shell.LibraryPage.UpdateEntry.IsEnabled && shell.LibraryPage.UpdateEntry.Background == shell.FindResource("SuccessTint"),
                    "A waiting release must turn the update entry green and name its version.");
                Capture(shell, screenshots, "library");

                Press(shell.LibraryPage.DetectionNav);
                Wait(() => modal.IsOpen);
                Require(modal.Heading.Text == "Map detection" && modal.Shut.IsVisible && !modal.Actions.IsVisible && modal.Body.Content is DetectionSettingsView,
                    "Map detection must open as a card over the library that only closes.");
                Capture(shell, screenshots, "map-detection");
                Press(modal.Shut);
                Wait(() => !modal.IsOpen);
                Press(shell.LibraryPage.SettingsButton);
                Wait(() => modal.IsOpen);
                Require(modal.Heading.Text == "Settings" && modal.Body.Content is SettingsView && shell.LibraryPage.IsVisible, "Settings must open as a card over the library.");
                Capture(shell, screenshots, "settings");
                modal.Card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                Require(modal.IsOpen, "A press on the card must keep it open.");
                ((UIElement)modal.Content).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                Wait(() => !modal.IsOpen);
                Console.WriteLine("PASS  map detection and settings open as cards over the library, and a press outside closes them");

                var bar = shell.Frame.Children.OfType<AppTitleBar>().Single();
                var handle = new WindowInteropHelper(shell).Handle;
                nint Hit(FrameworkElement part)
                {
                    var center = part.PointToScreen(new Point(part.ActualWidth / 2, part.ActualHeight / 2));
                    return SendMessage(handle, NcHitTest, 0, ((int)center.Y << 16) | ((int)center.X & 0xFFFF));
                }
                void Click(int code)
                {
                    SendMessage(handle, NcLeftDown, code, 0);
                    SendMessage(handle, NcLeftUp, code, 0);
                }
                Require(Hit(bar.Minimize) == Minimize && Hit(bar.Maximize) == Maximize && Hit(bar.Close) == Close,
                    "Windows must see the drawn caption buttons as its own.");
                Click(Maximize);
                Wait(() => shell.WindowState == WindowState.Maximized);
                Require(Hit(bar.Close) == Close, "The caption buttons must stay reachable in a maximized window.");
                Click(Maximize);
                Wait(() => shell.WindowState == WindowState.Normal);
                Console.WriteLine("PASS  drawn caption buttons hit test as the native ones, and maximize and restore the window");

                _ = shell.Updates.CheckAsync();
                Wait(() => !shell.Updates.State.IsBusy);
                Require(!modal.IsOpen && shell.Updates.State.Phase == UpdatePhase.Available, "A release the user postponed must not be offered again in the same run.");

                _ = shell.HandleUpdateAsync();
                Wait(() => modal.IsOpen);
                Require(feed.Downloads == 1 && modal.Eyebrow.Text == "READY TO INSTALL" && shell.Updates.State.Phase == UpdatePhase.Ready,
                    "The update entry must download the release and then ask before installing.");
                Capture(shell, screenshots, "ready-to-install");
                Press(modal.Dismiss);
                Wait(() => !modal.IsOpen);

                Click(Close);
                Wait(() => !shell.IsVisible);
                feed.Next = new(release with { Version = SemanticVersion.Parse("1.3.0") }, false);
                _ = shell.Updates.CheckAsync();
                Wait(() => modal.IsOpen);
                Require(!shell.IsVisible && modal.Heading.Text == "ReshadeDBD 1.3.0", "A newer release must get its own offer while the window is hidden.");
                Press(modal.Accept);
                Wait(() => modal.IsOpen && modal.Eyebrow.Text == "READY TO INSTALL");
                Require(feed.Downloads == 2 && !shell.IsVisible, "Accepting the offer must download it and keep the install card waiting.");
                Press(modal.Dismiss);
                Wait(() => !modal.IsOpen);
                shell.Exit();
                Console.WriteLine("PASS  update offers wait in the hidden window, appear once per release and ask before installing");
            }
            catch (Exception ex) { failure = ex; }
            finally { Directory.Delete(temp.FullName, true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("The shell check failed.", failure);
    }

    // A window shown directly, as a normal start does, must come back where it was left.
    private static void Placement(SettingsStore store)
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen!;
        var scale = WindowPlacement.Scale(screen);
        var saved = new Placement(screen.DeviceName, 120, 90, 700, 500, false);
        store.Change(s => s with { Window = saved });
        var probe = new Window { Width = 900, Height = 600, ShowActivated = false, ShowInTaskbar = false };
        WindowChrome.SetWindowChrome(probe, new WindowChrome { GlassFrameThickness = new Thickness(0, 1, 0, 0), UseAeroCaptionButtons = false });
        _ = new WindowPreferences(probe, store, false, _ => { });
        probe.Show();
        Wait(() => probe.IsLoaded);
        GetWindowRect(new WindowInteropHelper(probe).Handle, out var edges);
        var area = screen.WorkingArea;
        var restored = edges.Left == area.Left + (int)(saved.X * scale) && edges.Top == area.Top + (int)(saved.Y * scale) &&
            edges.Right - edges.Left == (int)(saved.Width * scale) && edges.Bottom - edges.Top == (int)(saved.Height * scale);
        probe.Close();
        if (!restored || store.Current.Window != saved) throw new InvalidOperationException("A window opened directly must restore its saved size and position and keep them saved.");
        Console.WriteLine("PASS  a window opened directly restores its saved size and position");
    }

    // Runs the dispatcher until the condition holds, so awaited work in the window can finish.
    private static void Wait(Func<bool> condition)
    {
        var frame = new DispatcherFrame();
        var limit = DateTime.UtcNow.AddSeconds(15);
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => frame.Continue = !condition() && DateTime.UtcNow < limit;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        if (!condition()) throw new TimeoutException("The window did not reach the expected state.");
    }

    private static void Capture(MainWindow shell, string? folder, string name)
    {
        if (folder == null) return;
        Wait(() => shell.Modal.Opacity >= 1);
        var frame = shell.Frame;
        frame.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Directory.CreateDirectory(folder).FullName, name + ".png"));
        encoder.Save(file);
    }
}
