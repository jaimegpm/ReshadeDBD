using System.Diagnostics;
using System.Windows.Input;
using ReshadeDBD.Library;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Integration;

internal static class LivePresetSwitch
{
    public static async Task ApplyAsync(GameInstallation game, Preset preset, PresetSlot[] slots, nint window, ModifierKeys opener)
    {
        if (slots.Length != 2) throw new InvalidOperationException("Connect ReShade in Quick selector settings before playing.");
        var integration = new ReShadeInstallation(game);
        var inactive = string.Equals(integration.ActivePath, slots[0].Path, StringComparison.OrdinalIgnoreCase) ? slots[1] : slots[0];
        await Task.Run(() => LiveBindings.Stage(preset, inactive.Path));
        var elapsed = Stopwatch.StartNew();
        while (elapsed.ElapsedMilliseconds < 1200 && (ForegroundWindow.GetForegroundWindow() != window || ModifiersDown()))
            await Task.Delay(20);
        if (!ForegroundWindow.IsGame(ForegroundWindow.GetForegroundWindow(), game) || ForegroundWindow.GetForegroundWindow() != window)
            throw new InvalidOperationException("Focus Dead by Daylight, then open the selector and try again.");
        if (ModifiersDown()) throw new InvalidOperationException("Release the shortcut keys before applying the preset.");
        // The game can miss the opener's key-up while the selector owns the keyboard.
        ForegroundWindow.ReleaseOpenerModifiers(opener);
        ForegroundWindow.Key(inactive.Key, false);
        try { await Task.Delay(120); }
        finally { ForegroundWindow.Key(inactive.Key, true); }

        // ReShade writes the selected path after its render loop has accepted the shortcut.
        elapsed.Restart();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(5))
        {
            try
            {
                if (string.Equals(integration.ReadActivePath(), inactive.Path, StringComparison.OrdinalIgnoreCase)) return;
            }
            catch (IOException) { }
            await Task.Delay(100);
        }
        throw new InvalidOperationException("ReShade did not confirm the change. Close its overlay, check the connection and try again.");
    }

    private static bool ModifiersDown() => GlobalShortcut.Modifiers() != ModifierKeys.None;
}
