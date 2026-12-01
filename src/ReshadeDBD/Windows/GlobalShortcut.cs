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
    private bool keyboardRaw, mouseRaw, middlePressed;
    private ModifierKeys mouseModifiers;
    private readonly DispatcherTimer activationTimeout = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly List<int> activationIds = [];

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

    public GlobalShortcut(HwndSource source, int hotkeyId, Action open)
    {
        this.source = source;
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
        keyboardRaw = value.Modifiers != ModifierKeys.None && DeviceRegistration(6, true);
        if (value.Modifiers != ModifierKeys.None && !keyboardRaw) return false;
        mouseModifiers = Modifiers();
        return ListenForMouse(value.Modifiers == ModifierKeys.None || mouseModifiers == value.Modifiers);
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
        middlePressed = false;
        if (current.VirtualKey != 0 && !current.IsMouse) UnregisterHotKey(source.Handle, hotkeyId);
        if (mouseRaw) ListenForMouse(false);
        if (keyboardRaw) { DeviceRegistration(6, false); keyboardRaw = false; }
    }

    private nint Receive(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && ((int)wParam == hotkeyId || activationIds.Contains((int)wParam)))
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
                mouseModifiers = down;
                ListenForMouse(middlePressed || down == current.Modifiers);
            }
            else if (packet.Type == 0)
            {
                if ((packet.MouseButtons & 0x10) != 0)
                    middlePressed = (keyboardRaw ? mouseModifiers : Modifiers()) == current.Modifiers;
                if ((packet.MouseButtons & 0x20) != 0 && middlePressed)
                {
                    // Open on release so the original click cannot take focus back from the search box.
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
