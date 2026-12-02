using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReshadeDBD.Library;

namespace ReshadeDBD.Controls;

// Shows the photos of a map one at a time with room for one control in its corner, and holds the large image only while it is on screen.
public sealed class PhotoStage : ContentControl
{
    public static readonly DependencyProperty PhotosProperty = DependencyProperty.Register(nameof(Photos), typeof(IReadOnlyList<string>), typeof(PhotoStage),
        new PropertyMetadata(Array.Empty<string>(), (sender, _) => ((PhotoStage)sender).Show(0)));
    private Border? scene;
    private FrameworkElement? label;
    private FrameworkElement? browse;
    private TextBlock? count;
    private string? shown;
    private int index;

    public IReadOnlyList<string> Photos { get => (IReadOnlyList<string>)GetValue(PhotosProperty); set => SetValue(PhotosProperty, value); }

    public PhotoStage()
    {
        IsVisibleChanged += (_, _) => Show(index);
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) Height = Math.Round(e.NewSize.Width * 9 / 16);
        };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        scene = GetTemplateChild("PART_Scene") as Border;
        label = GetTemplateChild("PART_Label") as FrameworkElement;
        browse = GetTemplateChild("PART_Browse") as FrameworkElement;
        count = GetTemplateChild("PART_Count") as TextBlock;
        if (GetTemplateChild("PART_Previous") is Button previous) previous.Click += (_, _) => Show(index - 1);
        if (GetTemplateChild("PART_Next") is Button next) next.Click += (_, _) => Show(index + 1);
        shown = null;
        Show(index);
    }

    private void Show(int next)
    {
        var photos = Photos;
        index = photos.Count == 0 ? 0 : (next + photos.Count) % photos.Count;
        if (scene == null) return;
        label!.Visibility = photos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        browse!.Visibility = photos.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        count!.Text = $"{index + 1} / {photos.Count}";
        var photo = IsVisible && photos.Count > 0 ? photos[index] : null;
        if (photo == shown) return;
        shown = photo;
        scene.Background = photo == null ? null : Load(photo);
    }

    private static ImageBrush? Load(string photo)
    {
        try { return new(MapThumbnail.Load(photo, MapThumbnail.SceneWidth)) { Stretch = Stretch.UniformToFill }; }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or FormatException) { return null; }
    }
}
