using System.Drawing;

namespace ReshadeDBD.Detection;

internal sealed record MapFrame(DetectedMap? Map = null, PixelBand? Preview = null, Size ClientSize = default)
{
    internal static MapFrame Read(Rectangle client, bool constrained, Func<Rectangle, Size, PixelBand?> capture,
        Func<TitleReader> reader, bool preview, CancellationToken token)
    {
        if (client.IsEmpty) return new();
        var ratio = Math.Min(1d, 1440d / client.Height);
        var scaled = new Rectangle(0, 0, (int)Math.Round(client.Width * ratio), (int)Math.Round(client.Height * ratio));
        PixelBand? Capture(Rectangle box)
        {
            var area = Rectangle.FromLTRB(client.Left + (int)Math.Round(box.Left / ratio), client.Top + (int)Math.Round(box.Top / ratio),
                client.Left + (int)Math.Round(box.Right / ratio), client.Top + (int)Math.Round(box.Bottom / ratio));
            return capture(Rectangle.Intersect(area, client), box.Size);
        }
        PixelBand? sample = null;
        foreach (var layout in TitleLayout.For(scaled, constrained))
        {
            token.ThrowIfCancellationRequested();
            var probe = Capture(layout.Probe);
            if (probe == null) continue;
            var mark = layout.Locate(probe);
            if (mark == null)
            {
                if (preview && sample == null) sample = probe;
                continue;
            }
            var box = layout.Band(mark.Value);
            var band = Capture(box);
            if (band == null) continue;
            if (preview) sample = band;
            token.ThrowIfCancellationRequested();
            var map = reader().Recognize(band, mark.Value.Row - box.Top, layout.View.Height, mark.Value.HasRule, token);
            if (map != null) return new(map, sample, client.Size);
        }
        return new(null, sample, client.Size);
    }
}
