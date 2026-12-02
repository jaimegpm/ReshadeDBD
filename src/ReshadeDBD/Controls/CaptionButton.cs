using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReshadeDBD.Controls;

// A drawn minimize, maximize or close button that Windows hit tests as the native one.
public class CaptionButton : Button
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(Geometry), typeof(CaptionButton));
    public static readonly DependencyProperty HotBrushProperty = DependencyProperty.Register(nameof(HotBrush), typeof(Brush), typeof(CaptionButton));
    public static readonly DependencyProperty DownBrushProperty = DependencyProperty.Register(nameof(DownBrush), typeof(Brush), typeof(CaptionButton));
    public static readonly DependencyProperty IsHotProperty = DependencyProperty.Register(nameof(IsHot), typeof(bool), typeof(CaptionButton));
    public static readonly DependencyProperty IsDownProperty = DependencyProperty.Register(nameof(IsDown), typeof(bool), typeof(CaptionButton));

    public Geometry? Glyph { get => (Geometry?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public Brush? HotBrush { get => (Brush?)GetValue(HotBrushProperty); set => SetValue(HotBrushProperty, value); }
    public Brush? DownBrush { get => (Brush?)GetValue(DownBrushProperty); set => SetValue(DownBrushProperty, value); }
    public bool IsHot { get => (bool)GetValue(IsHotProperty); set => SetValue(IsHotProperty, value); }
    public bool IsDown { get => (bool)GetValue(IsDownProperty); set => SetValue(IsDownProperty, value); }

    // The hit test code Windows expects for this button: 8 minimize, 9 maximize or 20 close.
    public int HitCode { get; set; }

    internal void Press() => OnClick();
}
