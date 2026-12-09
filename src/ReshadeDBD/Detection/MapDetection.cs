using System.Drawing;
using System.Windows.Threading;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Detection;

internal sealed class MapDetection(RawShortcuts raw, Dispatcher dispatcher,
    Func<DetectedMap, nint, CancellationToken, Task<Preset?>> apply, Action changed, string? configRoot = null) : IDisposable
{
    private readonly BannerGate gate = new();
    private GameInstallation? game;
    private DetectionOptions options = new();
    private GameText text = GameText.FromTag("", false);
    private GameWindowEvents? focus;
    private CancellationTokenSource? scanning, applying;
    private nint window;
    private bool connected, testing, held, disposed;
    private ReaderSession? session;
    public PixelBand? Preview { get; private set; }
    public string Status { get; private set; } = "";
    public string Language => text.Description;
    public bool Connected => connected;
    public bool Testing => testing;
    public bool CanTest => text.Model != null;

    // A canceled frame finishes on its worker before the native reader is released.
    private sealed class ReaderSession(string model) : IDisposable
    {
        private TitleReader? engine;
        private readonly object sync = new();
        private bool disposed;

        public MapFrame Read(nint window, GameInstallation game, bool constrained, bool preview, CancellationToken token)
        {
            lock (sync)
            {
                token.ThrowIfCancellationRequested();
                if (disposed || !ForegroundWindow.IsGame(window, game)) return new();
                var client = GameScreen.Client(window);
                return MapFrame.Read(client, constrained, (box, size) => GameScreen.Capture(window, box, client, size),
                    () => engine ??= new(model), preview, token);
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                disposed = true;
                engine?.Dispose();
                engine = null;
            }
        }
    }

    public void Configure(DetectionOptions choice, GameInstallation? installation, bool linked)
    {
        var next = choice.Enabled ? GameText.Read(installation, configRoot) : GameText.FromTag("", false);
        if (options == choice && game == installation && connected == linked && text == next) return;
        StopFocus();
        (options, game, connected, text) = (choice, installation, linked, next);
        Status = "";
        Preview = null;
        if (choice.Enabled && game != null)
        {
            try
            {
                focus = new GameWindowEvents(hwnd => dispatcher.BeginInvoke(() => FocusChanged(hwnd)));
                FocusChanged(ForegroundWindow.GetForegroundWindow());
            }
            catch (Exception ex) { Status = ex.Message; }
        }
        changed();
    }

    private void FocusChanged(nint hwnd)
    {
        if (disposed || focus == null || game == null) return;
        var current = ForegroundWindow.GetForegroundWindow();
        var target = hwnd == current && ForegroundWindow.IsGame(current, game) ? current : 0;
        if (window == target) return;
        StopScan();
        applying?.Cancel();
        window = target;
        raw.Remove(this);
        held = false;
        if (window == 0) return;
        gate.Resume(Environment.TickCount64);
        text = GameText.Read(game, configRoot);
        if (text.Model == null) { changed(); return; }
        session = new(text.Model);
        if (options.HoldOnly && connected && !raw.Set(this, options.Shortcut, true, HoldChanged))
            SetStatus("Windows could not listen for this shortcut. Choose another.");
        StartScan();
    }

    private void HoldChanged(bool down)
    {
        held = down;
        if (down) { gate.Resume(Environment.TickCount64); StartScan(); }
        else if (!testing) CancelScan();
    }

    public void ToggleTest()
    {
        if (!options.Enabled) return;
        testing = !testing;
        Preview = null;
        SetStatus(testing ? "Return to Dead by Daylight to sample its title area." : "");
        if (testing) StartScan();
        else if (options.HoldOnly && !held) CancelScan();
    }

    public void CancelPending()
    {
        gate.Interrupt();
        applying?.Cancel();
    }

    public void ManualOverride()
    {
        gate.Suppress(Environment.TickCount64);
        applying?.Cancel();
    }

    private void StartScan()
    {
        if (scanning != null || game == null || session == null || !options.ShouldRead(window != 0, connected, held, testing)) return;
        var source = new CancellationTokenSource();
        scanning = source;
        _ = ScanAsync(source, session, window, game);
    }

    private async Task ScanAsync(CancellationTokenSource source, ReaderSession reader, nint target, GameInstallation installation)
    {
        var token = source.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var preview = testing;
                if (preview || applying == null && !gate.IsQuiet(Environment.TickCount64))
                {
                    var constrained = text.ConstrainedHud;
                    var frame = await Task.Run(() => reader.Read(target, installation, constrained, preview, token), token);
                    token.ThrowIfCancellationRequested();
                    if (target != ForegroundWindow.GetForegroundWindow()) return;
                    if (preview)
                    {
                        if (testing)
                        {
                            testing = false;
                            Preview = frame.Preview;
                            var label = frame.Map?.Title ?? "No map title recognized";
                            SetStatus(frame.Preview == null ? "The title area was covered or unavailable. Try again." :
                                $"{label} ({frame.ClientSize.Width} x {frame.ClientSize.Height}).");
                        }
                        if (!options.ShouldRead(window != 0, connected, held, false)) return;
                    }
                    else if (applying == null && gate.Observe(frame.Map, Environment.TickCount64))
                        _ = ApplyAsync(frame.Map!, target);
                }
                await Task.Delay(gate.WaitingForConfirmation ? 175 : 950, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) SetStatus("Detection paused. " + ex.Message); }
        finally
        {
            if (scanning == source) scanning = null;
            source.Dispose();
        }
    }

    private async Task ApplyAsync(DetectedMap map, nint target)
    {
        var source = new CancellationTokenSource();
        applying = source;
        try
        {
            var preset = await apply(map, target, source.Token);
            if (source.IsCancellationRequested) return;
            if (preset == null)
            {
                gate.Skip(map);
                SetStatus("No single preset matches this title in the active pack.");
                return;
            }
            gate.Suppress(Environment.TickCount64);
            SetStatus($"{map.Title} applied {preset.Name}.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (source.IsCancellationRequested) return;
            gate.Failed(map);
            SetStatus(ex.Message);
        }
        finally
        {
            if (applying == source) applying = null;
            source.Dispose();
        }
    }

    private void SetStatus(string value) { Status = value; changed(); }

    private void CancelScan()
    {
        var current = scanning;
        scanning = null;
        current?.Cancel();
        gate.Interrupt();
    }

    private void StopScan()
    {
        CancelScan();
        var old = session;
        session = null;
        if (old != null) _ = Task.Run(old.Dispose);
    }

    private void StopFocus()
    {
        focus?.Dispose();
        focus = null;
        window = 0;
        testing = false;
        held = false;
        raw.Remove(this);
        StopScan();
        applying?.Cancel();
    }

    public void Dispose() { disposed = true; StopFocus(); }
}
