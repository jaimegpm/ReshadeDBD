using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace ReshadeDBD.Selector;

public enum SearchMode { Map, Preset }

public enum ShortcutKind { Selector, Default, Detection }

public sealed record SelectorPosition(string Monitor, double X, double Y);

public sealed record SelectorShortcut(int VirtualKey = 4, ModifierKeys Modifiers = ModifierKeys.Control)
{
    internal const int WheelUp = 256, WheelDown = 257, WheelLeft = 258, WheelRight = 259;
    [JsonIgnore] public bool IsWheel => VirtualKey is >= WheelUp and <= WheelRight;
    [JsonIgnore] public bool IsMouse => VirtualKey is 1 or 2 or 4 or 5 or 6 || IsWheel;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint MapVirtualKeyW(uint code, uint kind);
    [JsonIgnore] public string Label => Describe("Middle click");
    // Fits beside a navigation entry, where the mouse wheel button is known as M3.
    [JsonIgnore] public string ShortLabel => VirtualKey == 0 ? "" : Describe("M3");

    private string Describe(string middle)
    {
        if (VirtualKey == 0) return "Tray only";
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        var key = VirtualKey switch
        {
            1 => "Left click", 2 => "Right click", 4 => middle, 5 => "Mouse 4", 6 => "Mouse 5",
            WheelUp => "Wheel up", WheelDown => "Wheel down", WheelLeft => "Wheel left", WheelRight => "Wheel right",
            >= 0xBA and <= 0xE2 when (char)MapVirtualKeyW((uint)VirtualKey, 2) is var symbol && !char.IsControl(symbol) => symbol.ToString(),
            _ => KeyInterop.KeyFromVirtualKey(VirtualKey).ToString()
        };
        parts.Add(key);
        return string.Join(" + ", parts);
    }
}

public sealed record SelectorOptions
{
    public SearchMode Mode { get; init; } = SearchMode.Map;
    public bool Thumbnails { get; init; } = true;
    public SelectorShortcut Shortcut { get; init; } = new();
    public SelectorShortcut DefaultShortcut { get; init; } = new(0);
    public SelectorPosition? Position { get; init; }
}
