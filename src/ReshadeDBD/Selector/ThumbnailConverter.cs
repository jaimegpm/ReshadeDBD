using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using ReshadeDBD.Library;

namespace ReshadeDBD.Selector;

public sealed class ThumbnailConverter : IMultiValueConverter
{
    private readonly Dictionary<string, BitmapImage> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> order = new();

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [string path, true]) return null;
        if (images.TryGetValue(path, out var cached)) return cached;
        try
        {
            var image = MapThumbnail.Load(path);
            if (order.Count >= 48) images.Remove(order.Dequeue());
            images[path] = image;
            order.Enqueue(path);
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or FormatException) { return null; }
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
