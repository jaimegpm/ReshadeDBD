using System.Windows.Input;

namespace ReshadeDBD.Selector;

public enum SearchMode { Map, Preset }

public sealed record SelectorPosition(string Monitor, double X, double Y);

public sealed record SelectorShortcut(int VirtualKey = 4, ModifierKeys Modifiers = ModifierKeys.Control)
{
    public bool IsMouse => VirtualKey == 4;
    public string Label
    {
        get
        {
            if (VirtualKey == 0) return "Tray only";
            var parts = new List<string>();
            if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(IsMouse ? "Middle click" : KeyInterop.KeyFromVirtualKey(VirtualKey).ToString());
            return string.Join(" + ", parts);
        }
    }
}

public sealed record SelectorOptions
{
    public SearchMode Mode { get; init; } = SearchMode.Map;
    public bool Thumbnails { get; init; } = true;
    public SelectorShortcut Shortcut { get; init; } = new();
    public SelectorPosition? Position { get; init; }
}
