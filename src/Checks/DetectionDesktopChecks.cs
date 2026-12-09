using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReshadeDBD.Detection;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Windows;

internal static class DetectionDesktopChecks
{
    internal static void Run(string sample, string locale, bool measure)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var previous = ForegroundWindow.GetForegroundWindow();
            if (GameLocator.Discover(null) is { } installed && ForegroundWindow.IsGame(previous, installed))
            {
                failure = new InvalidOperationException("Leave the game before running the desktop fixture.");
                return;
            }
            var app = new Application();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ReshadeDBD;component/Theme/Premium.xaml", UriKind.Relative) });
            var view = new Window
            {
                Title = "ReshadeDBD capture check", Width = measure ? 1920 : 1080, Height = measure ? 1080 : 608, WindowStyle = WindowStyle.None,
                ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = new Image { Source = new BitmapImage(new Uri(sample)), Stretch = Stretch.Fill }
            };
            view.ContentRendered += async (_, _) =>
            {
                try { await Check(view, locale, measure); }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    if (ForegroundWindow.GetForegroundWindow() == new WindowInteropHelper(view).Handle)
                        ForegroundWindow.Activate(previous);
                    view.Close();
                }
            };
            app.Run(view);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("Desktop detection check failed.", failure);
    }

    private static async Task Check(Window view, string locale, bool measure)
    {
        var hwnd = new WindowInteropHelper(view).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        using var raw = new RawShortcuts(source);
        if (ForegroundWindow.GetForegroundWindow() != hwnd)
        {
            using var activation = new GlobalShortcut(source, raw, 0x643, () => view.Activate());
            var key = Enumerable.Range(0x80, 8).FirstOrDefault(k => activation.Bind(new SelectorShortcut(k, ModifierKeys.None)));
            if (key == 0 || !ForegroundWindow.Tap(key)) throw new InvalidOperationException("No fixture activation shortcut was available.");
            await Until(() => ForegroundWindow.GetForegroundWindow() == hwnd, "Windows to activate the fixture");
        }
        await Task.Delay(250);
        var root = Directory.CreateTempSubdirectory("ReshadeDBD-desktop-");
        try
        {
            var ini = Directory.CreateDirectory(Path.Combine(root.FullName, "WindowsClient"));
            File.WriteAllText(Path.Combine(ini.FullName, "GameUserSettings.ini"), "[Game]\nLanguage=" + locale);
            var game = new GameInstallation("Steam", root.FullName, Environment.ProcessPath!, null, null) { BaseFolder = root.FullName };
            if (measure)
            {
                using var monitor = new MapDetection(raw, Dispatcher.CurrentDispatcher, (_, _, _) => throw new InvalidOperationException("Use a frame without a map title."), () => { }, root.FullName);
                foreach (var enabled in new[] { true, false })
                {
                    monitor.Configure(new() { Enabled = enabled }, game, true);
                    await Task.Delay(1500);
                    using var process = Process.GetCurrentProcess();
                    var cpu = process.TotalProcessorTime;
                    var elapsed = Stopwatch.StartNew();
                    await Task.Delay(10000);
                    if (ForegroundWindow.GetForegroundWindow() != hwnd || monitor.Status.Length != 0) throw new InvalidOperationException("The measurement lost its test conditions.");
                    process.Refresh();
                    var usage = (process.TotalProcessorTime - cpu).TotalMilliseconds * 100 / elapsed.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
                    Console.WriteLine($"{GameScreen.Client(hwnd).Size} enabled={enabled} average CPU={usage:F3}% working set={process.WorkingSet64 / 1048576d:F1} MiB ({Environment.ProcessorCount} logical processors)");
                }
                return;
            }
            var sample = Path.Combine(root.FullName, "example.ini");
            File.WriteAllText(sample, "Techniques=Example");
            var slots = new[] { new PresetSlot(Path.Combine(root.FullName, "first.ini"), 0x7C), new PresetSlot(Path.Combine(root.FullName, "second.ini"), 0x7D) };
            int decisions = 0, acknowledgements = 0;
            nint Acknowledge(nint w, int message, nint key, nint data, ref bool handled)
            {
                if (message == 0x0100 && slots.FirstOrDefault(s => s.Key == (int)key) is { } slot)
                {
                    File.WriteAllText(game.Config, "[GENERAL]\nPresetPath=" + slot.Path);
                    acknowledgements++;
                }
                return 0;
            }
            source.AddHook(Acknowledge);
            try
            {
                using var monitor = new MapDetection(raw, Dispatcher.CurrentDispatcher, async (map, window, token) =>
                {
                    decisions++;
                    var preset = new Preset("example.ini", sample, null);
                    await LivePresetSwitch.ApplyAsync(game, preset, slots, window, ModifierKeys.None,
                        token, () => ForegroundWindow.GetForegroundWindow() == hwnd);
                    return preset;
                }, () => { }, root.FullName);
                var hold = new DetectionOptions { Enabled = true, HoldOnly = true, Shortcut = new(0x7F, ModifierKeys.Control) };
                monitor.Configure(hold, game, true);
                await Task.Delay(350);
                if (decisions != 0) throw new InvalidOperationException("Released hold mode applied a preset.");
                monitor.ToggleTest();
                await Until(() => !monitor.Testing, "the capture preview");
                if (monitor.Preview == null || decisions != 0)
                    throw new InvalidOperationException($"Capture preview failed for game client {GameScreen.Client(hwnd)}. {monitor.Status}");
                Console.WriteLine("PASS  foreground title capture: " + monitor.Status);
                if (ForegroundWindow.GetForegroundWindow() != hwnd) throw new InvalidOperationException("The fixture lost focus.");
                ForegroundWindow.Key(0x11, false);
                try
                {
                    ForegroundWindow.Key(0x7F, false);
                    try { await Until(() => decisions == 1, "two title readings while Ctrl and F16 are held"); }
                    finally { ForegroundWindow.Key(0x7F, true); }
                    if (acknowledgements != 0) throw new InvalidOperationException("ReShade received a key before the modifiers were released.");
                }
                finally { ForegroundWindow.Key(0x11, true); }
                await Until(() => monitor.Status.EndsWith(" applied example."), "the simulated ReShade acknowledgement");
                if (acknowledgements != 1 || File.ReadAllText(slots[0].Path) != File.ReadAllText(sample))
                    throw new InvalidOperationException("The confirmed preset did not reach the inactive slot exactly once.");
                monitor.Configure(hold with { Enabled = false }, game, true);
                Console.WriteLine("PASS  real Windows hold input, two-frame confirmation, staged preset and acknowledgement");

                foreach (var (key, flag) in new (int, ushort)[] { (1, 1), (2, 4), (4, 16), (5, 64), (6, 256) })
                {
                    var states = new List<bool>();
                    var owner = new object();
                    if (!raw.Set(owner, new(key, ModifierKeys.None), true, states.Add)) throw new InvalidOperationException("Mouse registration failed.");
                    raw.MouseInput(flag, 0);
                    raw.MouseInput((ushort)(flag << 1), 0);
                    raw.Remove(owner);
                    if (!states.SequenceEqual([true, false])) throw new InvalidOperationException("Incorrect down and up transitions for mouse button " + key);
                }
                Console.WriteLine("PASS  left, right, middle and both side buttons deliver distinct hold and release transitions");
                using var automatic = new MapDetection(raw, Dispatcher.CurrentDispatcher, (_, _, _) =>
                {
                    decisions++;
                    if (decisions == 2) throw new InvalidOperationException("ReShade did not confirm the change.");
                    return Task.FromResult<Preset?>(new("example.ini", sample, null));
                }, () => { }, root.FullName);
                var enabled = new DetectionOptions { Enabled = true };
                automatic.Configure(enabled, game with { Binary = Path.Combine(root.FullName, "another.exe") }, true);
                automatic.ToggleTest();
                await Task.Delay(1100);
                if (!automatic.Testing || automatic.Preview != null || decisions != 1) throw new InvalidOperationException("An unrelated foreground process was sampled.");
                automatic.Configure(enabled, game, true);
                await Until(() => decisions == 3 && automatic.Status.EndsWith(" applied example."), "a fresh retry after the first automatic switch failed");
                automatic.ManualOverride();
                await Task.Delay(1100);
                if (decisions != 3) throw new InvalidOperationException("The same intro applied twice.");
                Console.WriteLine("PASS  exact executable focus, continuous detection, manual override and one switch per intro");
            }
            finally { source.RemoveHook(Acknowledge); }
            await PresetConfirmationChecks.Desktop(view);
        }
        finally { root.Delete(true); }
    }

    private static async Task Until(Func<bool> done, string operation)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!done())
        {
            if (limit.IsCancellationRequested) throw new TimeoutException("Timed out waiting for " + operation + ".");
            await Task.Delay(30);
        }
    }
}
