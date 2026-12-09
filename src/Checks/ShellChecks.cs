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
using ReshadeDBD.Selector;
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
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ReshadeDBD;component/Theme/Premium.xaml", UriKind.Relative) });
                var store = new SettingsStore(temp.FullName);
                store.Change(s => s with { GuideSeen = true });
                var partial = Path.Combine(temp.FullName, "Market", "Transactions", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(partial);
                var packFolder = Directory.CreateDirectory(Path.Combine(temp.FullName, "Packs", store.Current.ActivePack));
                var unfinished = Path.Combine(packFolder.FullName, "Interrupted.ini");
                File.WriteAllText(unfinished, "Techniques=");
                File.WriteAllText(Path.Combine(partial, "journal.json"), System.Text.Json.JsonSerializer.Serialize(new
                {
                    PackId = store.Current.ActivePack,
                    Files = new[] { new { RelativePath = "Interrupted.ini", Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(unfinished))), Ordinal = 0 } }
                }));
                using var locked = File.OpenRead(unfinished);
                Placement(store);
                var release = new VelopackAsset { PackageId = "ReshadeDBD.Desktop", Version = SemanticVersion.Parse("1.2.0"), Type = VelopackAssetType.Full };
                var feed = new ReleaseFeed(temp.FullName) { Next = new(release, false) };
                var shell = new MainWindow(store, new PresetLibrary(store, Path.Combine(AppContext.BaseDirectory, "Assets")), new ReleaseUpdates(feed)) { ShowActivated = false };
                bool audited = false;
                shell.AuditUpdated += () => audited = true;
                var modal = shell.Modal;
                void Require(bool ok, string error) { if (!ok) throw new InvalidOperationException(error); }
                void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                Require(!shell.Library.Presets(shell.Library.Active).Any(p => p.FilePath == unfinished),
                    "The first library read must exclude a locked uncommitted preset.");
                shell.StartHidden();
                Wait(() => modal.IsOpen);
                Wait(() => audited);
                Require(Directory.Exists(partial) && !shell.Library.Presets(shell.Library.Active).Any(p => p.FilePath == unfinished),
                    "A blocked Market rollback must allow startup and its game audit to finish.");
                locked.Dispose();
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

                Press(shell.LibraryPage.SelectorNav);
                Wait(() => modal.IsOpen && modal.Body.Content is SelectorSettingsView);
                var selectorOptions = (SelectorSettingsView)modal.Body.Content;
                Require(modal.Heading.Text == "Quick selector" && selectorOptions.Confirmation.Toggle.IsChecked == true,
                    "The selector tool must open its settings with manual confirmations enabled.");
                selectorOptions.Confirmation.Toggle.IsChecked = false;
                selectorOptions.Confirmation.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var saved = new SettingsStore(temp.FullName).Current;
                Require(!saved.ShowManualConfirmation && saved.ShowAutomaticConfirmation && saved.Window == store.Current.Window,
                    "The manual confirmation switch must persist independently.");
                Capture(shell, screenshots, "quick-selector-settings");
                Press(modal.Shut);
                Wait(() => !modal.IsOpen);
                Press(shell.LibraryPage.DetectionNav);
                Wait(() => modal.IsOpen);
                Require(modal.Heading.Text == "Map detection" && modal.Shut.IsVisible && !modal.Actions.IsVisible && modal.Body.Content is DetectionSettingsView,
                    "Map detection must open as a card over the library that only closes.");
                Capture(shell, screenshots, "map-detection");
                var detectionOptions = (DetectionSettingsView)modal.Body.Content;
                detectionOptions.EnabledSwitch.IsChecked = true;
                detectionOptions.Confirmation.Toggle.IsChecked = false;
                detectionOptions.Confirmation.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                detectionOptions.EnabledSwitch.IsChecked = false;
                saved = new SettingsStore(temp.FullName).Current;
                Require(!saved.ShowManualConfirmation && !saved.ShowAutomaticConfirmation, "Automatic confirmation changes must also survive a restart.");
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

                var page = shell.LibraryPage;
                var coverage = new PackCoverage(shell.Library, shell.Library.Active);
                var presets = shell.Library.Presets(shell.Library.Active);
                LibraryView.Tile[] Listed() => page.Tiles.Items.OfType<LibraryView.Tile>().ToArray();
                LibraryView.Tile Chosen() => (LibraryView.Tile)page.Tiles.SelectedItem;
                Require(Listed().Length == coverage.Maps.Length && Listed().Count(t => t.Dimmed) == coverage.Maps.Length - coverage.Own && page.MapDetails.IsVisible,
                    "The board must list every map, dim the ones on the pack default and show the selected map beside them.");
                var waiting = Listed().First(t => t.Dimmed);
                page.Tiles.SelectedItem = waiting;
                var choice = (ComboBox)page.MapDetails.PresetChoice;
                var source = PresentationSource.FromVisual(shell)!;
                void Choose(int index)
                {
                    choice.IsDropDownOpen = true;
                    choice.SelectedIndex = index;
                    choice.IsDropDownOpen = false;
                }
                choice.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
                Require(choice.SelectedIndex == 0 && !choice.IsDropDownOpen, "The wheel over a closed preset box must leave its choice alone.");
                choice.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
                Require(choice.SelectedIndex == 0 && choice.IsDropDownOpen && Chosen().Dimmed, "An arrow key on a closed preset box must open its list instead of changing the preset.");
                choice.IsDropDownOpen = false;
                Choose(2);
                Wait(() => Chosen() is { Dimmed: false });
                Require(Chosen().Key == waiting.Key && Chosen().Caption == presets[0].Name &&
                    shell.Library.Active.MapAssignments.GetValueOrDefault(waiting.Key) == presets[0].RelativePath,
                    "A preset chosen beside a map must be saved for it and shown on its tile at once.");
                Capture(shell, screenshots, "board-assigned");
                Choose(0);
                Wait(() => Chosen() is { Dimmed: true });
                Require(!shell.Library.Active.MapAssignments.ContainsKey(waiting.Key), "Automatic must return a map to what the pack gives it.");
                page.PresetsTab.IsChecked = true;
                Require(Listed().Length == presets.Length && Listed().Count(t => t.Warning) == coverage.Unlinked.Length && page.PresetDetails.IsVisible && store.Current.PresetsView,
                    "The presets view must list every preset of the pack, mark the ones without a map and be remembered.");
                Capture(shell, screenshots, "board-presets");
                page.Search.Text = presets[^1].Name;
                Require(Listed().Any(t => t.Key == presets[^1].RelativePath) && Listed().Length < presets.Length, "A preset must be found by its name.");
                page.Search.Text = "no such preset";
                Require(Listed().Length == 0 && page.NoMatches.IsVisible && !page.Inspector.IsVisible, "A search without matches must leave the board empty and say so.");
                page.Search.Text = "";
                var left = Chosen().Key;
                Console.WriteLine("PASS  the board lists every map and every preset of the pack, and a preset chosen beside a map is saved at once");

                var guide = shell.Guide;
                var lit = ((CombinedGeometry)guide.Shade.Data).Geometry2;
                void Arrow(Key key) => guide.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
                store.Change(s => s with { GuideSeen = false });
                shell.ShowGuide();
                Require(guide.Intro.IsVisible && !guide.Card.IsVisible && page.Effect != null && page.MapsTab.IsChecked == true && Chosen().Key == coverage.Maps[0].Name,
                    "The tour must open on its welcome card over a page out of focus, with the board on its first map.");
                Capture(shell, screenshots, "tour-welcome");
                Press(guide.Begin);
                Arrow(Key.Left);
                Require(guide.Intro.IsVisible, "The left arrow on the first step must return to the welcome card.");
                Arrow(Key.Right);
                Capture(shell, screenshots, "tour-step");
                var steps = new List<string>();
                while (guide.IsVisible && steps.Count < 20)
                {
                    guide.UpdateLayout();
                    var part = (Rect)lit.GetAnimationBaseValue(RectangleGeometry.RectProperty);
                    var card = new Rect(Canvas.GetLeft(guide.Card), Canvas.GetTop(guide.Card), guide.Card.ActualWidth, guide.Card.ActualHeight);
                    var window = new Rect(0, 0, guide.ActualWidth, guide.ActualHeight);
                    Require(guide.Card.IsVisible && page.Effect == null && part is { Width: > 0, Height: > 0 } && window.Contains(Rect.Inflate(part, -8, -8)) &&
                        !card.IntersectsWith(part) && window.Contains(card),
                        $"The step \"{guide.TitleText.Text}\" must light its part and seat its card beside it inside the window.");
                    steps.Add(guide.TitleText.Text);
                    Press(guide.Advance);
                }
                Require(steps.Count == 10 && steps.Distinct().Count() == 10 && !guide.IsVisible && store.Current.GuideSeen,
                    "The tour must walk ten different steps and then count as seen.");
                Require(page.PresetsTab.IsChecked == true && store.Current.PresetsView && Chosen().Key == left, "The tour must return the view and the tile it found.");
                page.MapsTab.IsChecked = true;
                Require(Listed().Length == coverage.Maps.Length && !store.Current.PresetsView, "The maps view must come back with every map.");
                Console.WriteLine("PASS  the tour opens on a welcome card, lights ten parts of the board in turn and counts as seen once it ends");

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
                Require(Hit(bar.Search) == 1 && bar.Search.PointToScreen(new Point()).X < bar.Minimize.PointToScreen(new Point()).X,
                    "The selector button must be interactive in the title bar before Minimize.");
                Press(bar.Search);
                var quick = app.Windows.OfType<QuickSelectorWindow>().Single();
                Wait(() => quick.IsVisible && quick.Query.IsKeyboardFocused);
                shell.OpenSelector();
                Wait(() => !quick.IsVisible);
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

                MarketShellChecks.Run(shell, Wait, name => Capture(shell, screenshots, name));

                Click(Close);
                Wait(() => !shell.IsVisible);
                Require(page.Tiles.Items.Count == 0, "A window hidden in the tray must release its tiles.");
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
