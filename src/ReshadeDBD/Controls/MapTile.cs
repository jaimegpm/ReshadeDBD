using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReshadeDBD.Controls;

// A map photo with its name and a caption, dimmed and outlined in the warning colour while the map waits for a preset.
public sealed class MapTile : Control
{
    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(nameof(Photo), typeof(ImageSource), typeof(MapTile));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(MapTile), new PropertyMetadata(""));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(MapTile), new PropertyMetadata(""));
    public static readonly DependencyProperty IsWaitingProperty = DependencyProperty.Register(nameof(IsWaiting), typeof(bool), typeof(MapTile), new PropertyMetadata(false));

    public ImageSource? Photo { get => (ImageSource?)GetValue(PhotoProperty); set => SetValue(PhotoProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public bool IsWaiting { get => (bool)GetValue(IsWaitingProperty); set => SetValue(IsWaitingProperty, value); }
}
