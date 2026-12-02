using System.Drawing;

namespace ReshadeDBD.Detection;

internal readonly record struct TitleMark(int Row, int Left, bool HasRule);
internal readonly record struct TitleLayout(Rectangle View)
{
    public Rectangle Probe => Bounds(.02, .735, .23, .94);

    private Rectangle Bounds(double l, double t, double r, double b) => Rectangle.FromLTRB(
        View.Left + (int)(View.Width * l), View.Top + (int)(View.Height * t),
        View.Left + (int)(View.Width * r), View.Top + (int)(View.Height * b));

    public Rectangle Band(TitleMark mark)
    {
        var h = View.Height;
        var left = Math.Max(View.Left, Math.Min(mark.Left, View.Left + (int)(View.Width * .039)) - Math.Max(8, h / 60));
        return Rectangle.Intersect(View, Rectangle.FromLTRB(left, mark.Row - h / 9,
            Math.Min(View.Right, left + (int)(h * 1.15)), mark.Row + Math.Max(14, h / 25)));
    }

    public static IEnumerable<TitleLayout> For(Rectangle client, bool constrained)
    {
        if (client.Height < 200 || client.Width < 320) yield break;
        var width = (int)Math.Round(client.Height * 16d / 9);
        Rectangle centered;
        if (client.Width > width * 1.05)
            centered = new(client.Left + (client.Width - width) / 2, client.Top, width, client.Height);
        else if (client.Width < width * .95)
        {
            var height = (int)Math.Round(client.Width * 9d / 16);
            centered = new(client.Left, client.Top + (client.Height - height) / 2, client.Width, height);
        }
        else { yield return new(client); yield break; }
        yield return new(constrained ? centered : client);
        yield return new(constrained ? client : centered);
    }

    public TitleMark? Locate(PixelBand probe)
    {
        var box = Probe;
        var w = probe.Width;
        var h = probe.Height;
        var pixels = probe.Gray;
        var dy = Math.Max(2, View.Height / 330);
        var gap = Math.Max(4, View.Height / 125);
        var min = Math.Max(26, View.Height / 14);
        var best = 0;
        TitleMark? marker = null;
        for (var y = dy; y < h - dy; y++)
        {
            int start = -1, last = 0, count = 0;
            var row = y * w;
            for (var x = 0; x < w; x += 2)
            {
                var i = row + x;
                var lit = pixels[i] - Math.Max(pixels[i - dy * w], pixels[i + dy * w]) >= 9;
                if (lit)
                {
                    if (start < 0) start = x;
                    last = x;
                    count++;
                }
                if (start < 0 || (x - last < gap && x < w - 2)) continue;
                if (start < w * .46 && last - start >= min && count * 2 > (last - start) * .63 && count > best)
                {
                    best = count;
                    marker = new(y + box.Top, start + box.Left, true);
                }
                start = -1;
                count = 0;
            }
        }
        if (marker != null) return marker;
        return LocateLetters(probe, box);
    }

    private TitleMark? LocateLetters(PixelBand probe, Rectangle box)
    {
        var w = probe.Width;
        var h = probe.Height;
        var g = probe.Gray;
        int first = -1, best = 0;
        TitleMark? result = null;
        var step = Math.Max(2, View.Height / 330);
        for (var y = 0; y < h; y++)
        {
            var edges = 0;
            var row = y * w;
            for (var x = step; x < w - step; x += 2)
            {
                var v = g[row + x];
                if (v > 115 && v - Math.Min(g[row + x - step], g[row + x + step]) > 50) edges++;
            }
            if (edges >= Math.Max(5, w / 75))
            {
                if (first < 0) first = y;
                continue;
            }
            if (first < 0) continue;
            int height = y - first;
            if (height >= View.Height / 75 && height < View.Height / 18 && height > best)
            {
                best = height;
                result = new(box.Top + y + View.Height / 95, box.Left + View.Width / 80, false);
            }
            first = -1;
        }
        return result;
    }
}
