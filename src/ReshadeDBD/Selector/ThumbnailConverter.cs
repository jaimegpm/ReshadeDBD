using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using ReshadeDBD.Library;

namespace ReshadeDBD.Selector;

// Turns a photo path into a cached thumbnail of the given width, and its multi-value form also takes a switch that hides thumbnails.
public sealed class ThumbnailConverter : IMultiValueConverter, IValueConverter
{
    private readonly Dictionary<string, BitmapImage> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> order = new();
    public int Width { get; set; } = MapThumbnail.ThumbnailWidth;

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [string path, true] ? Load(path) : null;

    public object? Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
        value is string path ? Load(path) : null;

    private BitmapImage? Load(string path)
    {
        if (images.TryGetValue(path, out var cached)) return cached;
        try
        {
            var image = MapThumbnail.Load(path, Width);
            if (order.Count >= 64) images.Remove(order.Dequeue());
            images[path] = image;
            order.Enqueue(path);
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or FormatException) { return null; }
    }

    // Drops the decoded photos, so a hidden window holds none.
    public void Clear()
    {
        images.Clear();
        order.Clear();
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    public object ConvertBack(object? value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
