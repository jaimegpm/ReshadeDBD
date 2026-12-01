using System.Windows.Media.Imaging;

namespace ReshadeDBD.Library;

internal static class MapThumbnail
{
    public static BitmapImage Load(string path)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 160;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static string Import(string path, string folder)
    {
        var image = Load(path);
        var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid().ToString("N");
        using var output = File.Create(Path.Combine(folder, id + ".jpg"));
        encoder.Save(output);
        return id;
    }
}
