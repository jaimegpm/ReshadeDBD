using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Windows;

// Windows permits one raw input registration per device class in a process.
internal sealed class RawShortcuts : IDisposable
{
    private sealed class Binding(SelectorShortcut shortcut, bool hold, Action<bool> changed)
    {
        public readonly SelectorShortcut Key = shortcut;
        public readonly bool Hold = hold;
        public readonly Action<bool> Changed = changed;
        public bool Pressed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public nint Window; }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct Packet
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(24)] public ushort ScanCode;
        [FieldOffset(26)] public ushort KeyFlags;
        [FieldOffset(28)] public ushort Buttons;
        [FieldOffset(30)] public ushort Key;
        [FieldOffset(30)] public short Wheel;
    }

    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(nint raw, uint command, out Packet packet, ref uint size, uint header);

    private readonly HwndSource source;
    private readonly Dictionary<object, Binding> bindings = [];
    private Binding[] active = [];
    private bool keyboard, mouse;
    private ModifierKeys modifiers;

    public RawShortcuts(HwndSource source)
    {
        this.source = source;
        source.AddHook(Receive);
    }

    public bool Set(object owner, SelectorShortcut key, bool hold, Action<bool> changed)
    {
        Remove(owner);
        if (key.VirtualKey == 0) return true;
        bindings[owner] = new(key, hold, changed);
        active = [.. bindings.Values];
        modifiers = GlobalShortcut.Modifiers();
        if (Refresh()) return true;
        Remove(owner);
        return false;
    }

    public void Remove(object owner)
    {
        if (!bindings.Remove(owner, out var old)) return;
        active = [.. bindings.Values];
        if (old.Hold && old.Pressed) old.Changed(false);
        Refresh();
    }

    private bool DeviceState(ushort usage, bool needed, ref bool current)
    {
        if (needed == current) return true;
        var device = new Device { Page = 1, Usage = usage, Flags = needed ? 0x100u : 1u, Window = needed ? source.Handle : 0 };
        if (!RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<Device>())) return false;
        current = needed;
        return true;
    }

    private bool Refresh() =>
        DeviceState(6, active.Any(b => !b.Key.IsMouse || b.Key.Modifiers != ModifierKeys.None), ref keyboard) &&
        DeviceState(2, active.Any(b => b.Key.IsMouse && (b.Pressed || b.Key.Modifiers == ModifierKeys.None || b.Key.Modifiers == modifiers)), ref mouse);

    private nint Receive(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x00ff) return 0;
        uint size = 48;
        if (GetRawInputData(lParam, 0x10000003, out var p, ref size, 24) == uint.MaxValue) return 0;
        if (p.Type == 1)
        {
            bool pressed = (p.KeyFlags & 1) == 0;
            var modifier = Modifier(p.Key);
            if (modifier != ModifierKeys.None)
            {
                modifiers = GlobalShortcut.Modifiers();
                if (pressed || OtherSideDown(p, modifier)) modifiers |= modifier;
                else modifiers &= ~modifier;
                foreach (var b in active)
                    if (b.Hold) Change(b, b.Key.Modifiers == modifiers && ForegroundWindow.GetAsyncKeyState(b.Key.VirtualKey) < 0);
                Refresh();
            }
            else Dispatch(p.Key, pressed);
        }
        else if (p.Type == 0 && p.Buttons != 0) MouseInput(p.Buttons, p.Wheel);
        return 0;
    }

    internal void MouseInput(ushort flags, short delta)
    {
        Buttons(flags, 1, 1);
        Buttons(flags, 4, 2);
        Buttons(flags, 16, 4);
        Buttons(flags, 64, 5);
        Buttons(flags, 256, 6);
        if ((flags & (1024 | 2048)) == 0) return;
        var wheel = (flags & 1024) != 0
            ? (delta > 0 ? SelectorShortcut.WheelUp : SelectorShortcut.WheelDown)
            : (delta > 0 ? SelectorShortcut.WheelRight : SelectorShortcut.WheelLeft);
        Dispatch(wheel, true);
        Dispatch(wheel, false);
    }

    private void Buttons(int buttons, int flag, int key)
    {
        if ((buttons & flag) != 0) Dispatch(key, true);
        if ((buttons & (flag << 1)) != 0) Dispatch(key, false);
    }

    private void Dispatch(int key, bool down)
    {
        var refresh = false;
        foreach (var b in active)
        {
            if (b.Key.VirtualKey != key || (down && b.Key.Modifiers != (keyboard ? modifiers : GlobalShortcut.Modifiers()))) continue;
            Change(b, down);
            refresh |= !down && b.Key.IsMouse;
        }
        if (refresh) Refresh();
    }

    private static void Change(Binding b, bool down)
    {
        if (b.Pressed == down) return;
        b.Pressed = down;
        b.Changed(down);
    }

    private static ModifierKeys Modifier(int key) => key switch
    {
        0x10 or 0xA0 or 0xA1 => ModifierKeys.Shift,
        0x11 or 0xA2 or 0xA3 => ModifierKeys.Control,
        0x12 or 0xA4 or 0xA5 => ModifierKeys.Alt,
        0x5B or 0x5C => ModifierKeys.Windows,
        _ => ModifierKeys.None
    };

    private static bool OtherSideDown(Packet p, ModifierKeys modifier)
    {
        var other = modifier switch
        {
            ModifierKeys.Shift => p.ScanCode == 0x36 ? 0xA0 : 0xA1,
            ModifierKeys.Control => (p.KeyFlags & 2) != 0 ? 0xA2 : 0xA3,
            ModifierKeys.Alt => (p.KeyFlags & 2) != 0 ? 0xA4 : 0xA5,
            _ => p.Key == 0x5C ? 0x5B : 0x5C
        };
        return ForegroundWindow.GetAsyncKeyState(other) < 0;
    }

    public void Dispose()
    {
        bindings.Clear();
        active = [];
        Refresh();
        source.RemoveHook(Receive);
    }
}
