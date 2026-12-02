using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReshadeDBD.Controls;

// A photo with a name over it and a caption below with room for marks, dimmed when it stands for the pack default.
public sealed class MapTile : ContentControl
{
    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(nameof(Photo), typeof(ImageSource), typeof(MapTile));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(MapTile), new PropertyMetadata(""));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(MapTile), new PropertyMetadata(""));
    public static readonly DependencyProperty IsDimmedProperty = DependencyProperty.Register(nameof(IsDimmed), typeof(bool), typeof(MapTile), new PropertyMetadata(false));
    public static readonly DependencyProperty IsWarningProperty = DependencyProperty.Register(nameof(IsWarning), typeof(bool), typeof(MapTile), new PropertyMetadata(false));

    public ImageSource? Photo { get => (ImageSource?)GetValue(PhotoProperty); set => SetValue(PhotoProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public bool IsDimmed { get => (bool)GetValue(IsDimmedProperty); set => SetValue(IsDimmedProperty, value); }
    public bool IsWarning { get => (bool)GetValue(IsWarningProperty); set => SetValue(IsWarningProperty, value); }

    // The two parts a tour points at: the name over the photo and the caption strip.
    public FrameworkElement? NamePart => GetTemplateChild("PART_Name") as FrameworkElement;
    public FrameworkElement? CaptionPart => GetTemplateChild("PART_Caption") as FrameworkElement;
}
