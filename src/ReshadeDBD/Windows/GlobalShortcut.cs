using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Windows;

internal sealed class GlobalShortcut : IDisposable
{
    private const int HotkeyId = 0x52D;
    private readonly HwndSource source;
    private readonly Action open;
    private SelectorShortcut current = new(0);
    private bool keyboardRaw, mouseRaw, middlePressed;
    private readonly DispatcherTimer activationTimeout = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool activationPending;

    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public nint Window; }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct Packet
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(24)] public ushort ScanCode;
        [FieldOffset(26)] public ushort KeyFlags;
        [FieldOffset(28)] public ushort MouseButtons;
        [FieldOffset(30)] public ushort VirtualKey;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(nint raw, uint command, out Packet packet, ref uint size, uint header);

    public GlobalShortcut(HwndSource source, Action open)
    {
        this.source = source;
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
        if (!value.IsMouse) return RegisterHotKey(source.Handle, HotkeyId, (uint)value.Modifiers | 0x4000u, (uint)value.VirtualKey);
        keyboardRaw = value.Modifiers != ModifierKeys.None && DeviceRegistration(6, true);
        if (value.Modifiers != ModifierKeys.None && !keyboardRaw) return false;
        return ListenForMouse(value.Modifiers == ModifierKeys.None || Modifiers() == value.Modifiers);
    }

    private bool DeviceRegistration(ushort usage, bool enabled)
    {
        var device = new Device { Page = 1, Usage = usage, Flags = enabled ? 0x100u : 1u, Window = enabled ? source.Handle : 0 };
        return RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<Device>());
    }

    private bool ListenForMouse(bool enabled)
    {
        if (enabled == mouseRaw) return true;
        if (!DeviceRegistration(2, enabled)) return false;
        mouseRaw = enabled;
        return true;
    }

    private void BeginMouseActivation()
    {
        if (activationPending) return;
        var modifiers = Modifiers();
        // A registered Windows hotkey grants foreground activation to the search window.
        for (var key = 0x85; key >= 0x7C; key--)
        {
            if (!RegisterHotKey(source.Handle, HotkeyId + 1, (uint)modifiers | 0x4000u, (uint)key)) continue;
            activationPending = true;
            activationTimeout.Start();
            if (!ForegroundWindow.Tap(key)) EndMouseActivation();
            return;
        }
    }

    private void EndMouseActivation()
    {
        activationTimeout.Stop();
        if (activationPending) UnregisterHotKey(source.Handle, HotkeyId + 1);
        activationPending = false;
    }

    private void Unbind()
    {
        EndMouseActivation();
        middlePressed = false;
        if (current.VirtualKey != 0 && !current.IsMouse) UnregisterHotKey(source.Handle, HotkeyId);
        if (mouseRaw) ListenForMouse(false);
        if (keyboardRaw) { DeviceRegistration(6, false); keyboardRaw = false; }
    }

    private nint Receive(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && ((int)wParam == HotkeyId || ((int)wParam == HotkeyId + 1 && activationPending)))
        {
            handled = true;
            EndMouseActivation();
            open();
        }
        else if (message == 0x00FF && current.IsMouse)
        {
            uint size = 48;
            if (GetRawInputData(lParam, 0x10000003, out var packet, ref size, 24) == uint.MaxValue) return 0;
            if (packet.Type == 1 && ModifierOf(packet.VirtualKey) is var modifier && modifier != ModifierKeys.None)
            {
                var down = Modifiers();
                if ((packet.KeyFlags & 1) == 0) down |= modifier;
                else if (!OtherSideIsDown(packet, modifier)) down &= ~modifier;
                ListenForMouse(middlePressed || down == current.Modifiers);
            }
            else if (packet.Type == 0)
            {
                if ((packet.MouseButtons & 0x10) != 0) middlePressed = Modifiers() == current.Modifiers;
                if ((packet.MouseButtons & 0x20) != 0 && middlePressed)
                {
                    // Finish the click before the window under the pointer can reclaim focus.
                    middlePressed = false;
                    ListenForMouse(current.Modifiers == ModifierKeys.None || Modifiers() == current.Modifiers);
                    BeginMouseActivation();
                }
            }
        }
        return 0;
    }

    private static bool OtherSideIsDown(Packet packet, ModifierKeys modifier)
    {
        var other = modifier switch
        {
            ModifierKeys.Shift => packet.ScanCode == 0x36 ? 0xA0 : 0xA1,
            ModifierKeys.Control => (packet.KeyFlags & 2) != 0 ? 0xA2 : 0xA3,
            ModifierKeys.Alt => (packet.KeyFlags & 2) != 0 ? 0xA4 : 0xA5,
            ModifierKeys.Windows => packet.VirtualKey == 0x5C ? 0x5B : 0x5C,
            _ => 0
        };
        return ForegroundWindow.GetAsyncKeyState(other) < 0;
    }

    private static ModifierKeys ModifierOf(int key) => key switch
    {
        0x10 or 0xA0 or 0xA1 => ModifierKeys.Shift,
        0x11 or 0xA2 or 0xA3 => ModifierKeys.Control,
        0x12 or 0xA4 or 0xA5 => ModifierKeys.Alt,
        0x5B or 0x5C => ModifierKeys.Windows,
        _ => ModifierKeys.None
    };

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
