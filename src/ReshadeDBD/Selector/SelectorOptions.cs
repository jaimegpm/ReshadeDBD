using System.Windows.Input;

namespace ReshadeDBD.Selector;

public enum SearchMode { Map, Preset }

// The two global shortcuts: one opens the quick selector, the other applies the pack default directly.
public enum ShortcutKind { Selector, Default }

public sealed record SelectorPosition(string Monitor, double X, double Y);

public sealed record SelectorShortcut(int VirtualKey = 4, ModifierKeys Modifiers = ModifierKeys.Control)
{
    public bool IsMouse => VirtualKey == 4;
    public string Label => Describe("Middle click");
    // Fits beside a navigation entry, where the mouse wheel button is known as M3.
    public string ShortLabel => VirtualKey == 0 ? "" : Describe("M3");

    private string Describe(string middle)
    {
        if (VirtualKey == 0) return "Tray only";
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(IsMouse ? middle : KeyInterop.KeyFromVirtualKey(VirtualKey).ToString());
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
