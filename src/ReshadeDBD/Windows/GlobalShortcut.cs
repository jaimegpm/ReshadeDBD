using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Windows;

// One system-wide shortcut. Several can share a window as long as each has its own hotkey id range.
internal sealed class GlobalShortcut : IDisposable
{
    private readonly int hotkeyId;
    private readonly HwndSource source;
    private readonly Action open;
    private SelectorShortcut current = new(0);
    private readonly RawShortcuts raw;
    private readonly DispatcherTimer activationTimeout = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly List<int> activationIds = [];

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    public GlobalShortcut(HwndSource source, RawShortcuts raw, int hotkeyId, Action open)
    {
        this.source = source;
        this.raw = raw;
        this.hotkeyId = hotkeyId;
        this.open = open;
        source.AddHook(Receive);
        activationTimeout.Tick += (_, _) => EndMouseActivation();
    }

    public bool Bind(SelectorShortcut value)
    {
        var previous = current;
        Unbind();
        if (Register(value)) return true;
        Unbind();
        Register(previous);
        return false;
    }

    private bool Register(SelectorShortcut value)
    {
        current = value;
        if (value.VirtualKey == 0) return true;
        if (!value.IsMouse) return RegisterHotKey(source.Handle, hotkeyId, (uint)value.Modifiers | 0x4000u, (uint)value.VirtualKey);
        bool editing = false;
        return raw.Set(this, value, false, pressed =>
        {
            if (pressed)
                editing = value.VirtualKey is 1 or 2 && value.Modifiers == ModifierKeys.None &&
                    HwndSource.FromHwnd(ForegroundWindow.GetForegroundWindow()) != null;
            else if (!editing) BeginMouseActivation();
        });
    }

    private void BeginMouseActivation()
    {
        if (activationIds.Count != 0) return;
        if (ForegroundWindow.GetForegroundWindow() == source.Handle)
        {
            source.Dispatcher.BeginInvoke(open, DispatcherPriority.Background);
            return;
        }
        var modifiers = (int)Modifiers();
        // A registered Windows hotkey grants foreground activation to the search window.
        for (var key = 0x85; key >= 0x7C; key--)
        {
            if (!ReserveActivationKey(key, modifiers)) continue;
            activationTimeout.Start();
            if (!ForegroundWindow.Tap(key)) EndMouseActivation();
            return;
        }
    }

    private bool ReserveActivationKey(int key, int heldModifiers)
    {
        // The user can release any held modifiers before Windows receives the activation keystroke.
        for (var modifiers = 0; modifiers <= heldModifiers; modifiers++)
        {
            if ((heldModifiers & modifiers) != modifiers) continue;
            var id = hotkeyId + 1 + modifiers;
            if (!RegisterHotKey(source.Handle, id, (uint)modifiers | 0x4000u, (uint)key))
            {
                EndMouseActivation();
                return false;
            }
            activationIds.Add(id);
        }
        return true;
    }

    private void EndMouseActivation()
    {
        activationTimeout.Stop();
        foreach (var id in activationIds) UnregisterHotKey(source.Handle, id);
        activationIds.Clear();
    }

    private void Unbind()
    {
        EndMouseActivation();
        raw.Remove(this);
        if (current.VirtualKey != 0 && !current.IsMouse) UnregisterHotKey(source.Handle, hotkeyId);
    }

    private nint Receive(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && ((int)wParam == hotkeyId || activationIds.Contains((int)wParam)))
        {
            handled = true;
            EndMouseActivation();
            open();
        }
        return 0;
    }

    internal static ModifierKeys Modifiers()
    {
        var keys = ModifierKeys.None;
        if (ForegroundWindow.GetAsyncKeyState(0x10) < 0) keys |= ModifierKeys.Shift;
        if (ForegroundWindow.GetAsyncKeyState(0x11) < 0) keys |= ModifierKeys.Control;
        if (ForegroundWindow.GetAsyncKeyState(0x12) < 0) keys |= ModifierKeys.Alt;
        if (ForegroundWindow.GetAsyncKeyState(0x5B) < 0 || ForegroundWindow.GetAsyncKeyState(0x5C) < 0) keys |= ModifierKeys.Windows;
        return keys;
    }

    public void Dispose()
    {
        Unbind();
        source.RemoveHook(Receive);
    }
}
