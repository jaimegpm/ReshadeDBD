using System.Windows.Media.Imaging;

namespace ReshadeDBD.Library;

internal static class MapThumbnail
{
    // Decoded widths for a list row, a board tile and the photo beside the board.
    public const int ThumbnailWidth = 160, TileWidth = 400, SceneWidth = 960;

    public static BitmapImage Load(string path, int width = ThumbnailWidth)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static string Import(string path, string folder)
    {
        var image = Load(path, TileWidth);
        var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid().ToString("N");
        using var output = File.Create(Path.Combine(folder, id + ".jpg"));
        encoder.Save(output);
        return id;
    }
}
