using System.Diagnostics;
using System.Windows.Input;
using ReshadeDBD.Library;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Integration;

internal static class LivePresetSwitch
{
    public static async Task ApplyAsync(GameInstallation game, Preset preset, PresetSlot[] slots, nint window, ModifierKeys opener,
        CancellationToken token = default, Func<bool>? stillCurrent = null)
    {
        if (slots.Length != 2) throw new InvalidOperationException("Connect ReShade in Quick selector settings before playing.");
        void CheckTarget()
        {
            token.ThrowIfCancellationRequested();
            if (stillCurrent?.Invoke() == false) throw new OperationCanceledException("The selected pack or foreground window changed.");
        }
        CheckTarget();
        var integration = new ReShadeInstallation(game);
        var inactive = string.Equals(integration.ActivePath, slots[0].Path, StringComparison.OrdinalIgnoreCase) ? slots[1] : slots[0];
        await Task.Run(() => LiveBindings.Stage(preset, inactive.Path));
        var elapsed = Stopwatch.StartNew();
        var modifierTimeout = stillCurrent == null ? 1200 : 15000;
        while (elapsed.ElapsedMilliseconds < modifierTimeout && (ForegroundWindow.GetForegroundWindow() != window || ModifiersDown()))
        {
            CheckTarget();
            await Task.Delay(stillCurrent != null ? 65 : 20, token);
        }
        CheckTarget();
        if (!ForegroundWindow.IsGame(ForegroundWindow.GetForegroundWindow(), game) || ForegroundWindow.GetForegroundWindow() != window)
            throw new InvalidOperationException("Focus Dead by Daylight, then open the selector and try again.");
        if (ModifiersDown()) throw new InvalidOperationException("Release the shortcut keys before applying the preset.");
        // The game can miss the opener's key-up while the selector owns the keyboard.
        ForegroundWindow.ReleaseOpenerModifiers(opener);
        ForegroundWindow.Key(inactive.Key, false);
        try { await Task.Delay(120, token); }
        finally { ForegroundWindow.Key(inactive.Key, true); }

        // ReShade writes the selected path after its render loop has accepted the shortcut.
        elapsed.Restart();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(5))
        {
            CheckTarget();
            try
            {
                if (string.Equals(integration.ReadActivePath(), inactive.Path, StringComparison.OrdinalIgnoreCase)) return;
            }
            catch (IOException) { }
            await Task.Delay(100, token);
        }
        throw new InvalidOperationException("ReShade did not confirm the change. Close its overlay, check the connection and try again.");
    }

    private static bool ModifiersDown() => GlobalShortcut.Modifiers() != ModifierKeys.None;
}
