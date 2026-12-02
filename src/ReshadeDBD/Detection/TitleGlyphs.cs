using System.Drawing;

namespace ReshadeDBD.Detection;

internal sealed record TitleGlyphs(PixelBand Mask, int End, int Start)
{
    private sealed record Glyph(int Id, Rectangle Box);

    public static TitleGlyphs? Find(PixelBand band, int top, int bottom, int scale, bool bright = false)
    {
        int w = band.Width, h = bottom - top, n = w * h;
        if (h < 8 || w < 32) return null;
        var pixels = band.Gray;
        var labels = new int[n];
        var step = Math.Max(2, scale / 325);
        for (int y = 1; y < h - 1; y++)
        {
            var row = (y + top) * w;
            var above = Math.Max(0, top + y - step) * w;
            var below = Math.Min(band.Height - 1, top + y + step) * w;
            for (int x = step; x < w - step; x++)
            {
                var v = pixels[row + x];
                if (bright ? v >= 170 : v >= 103 && v - Math.Min(Math.Min(pixels[row + x - step], pixels[row + x + step]),
                    Math.Min(pixels[above + x], pixels[below + x])) >= 45) labels[y * w + x] = -1;
            }
        }

        var queue = new int[n];
        var glyphs = new List<Glyph>();
        int id = 0;
        for (int p = 0; p < n; p++)
        {
            if (labels[p] != -1) continue;
            int first = 0, last = 1, x0 = w, x1 = 0, y0 = h, y1 = 0;
            labels[p] = ++id;
            queue[0] = p;
            while (first < last)
            {
                var i = queue[first++];
                int y = i / w, x = i - y * w;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var next = i + dy * w + dx;
                        if (labels[next] != -1) continue;
                        labels[next] = id;
                        queue[last++] = next;
                    }
            }
            var box = Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
            if (box.Height >= scale * .014 && box.Height <= scale * .045 && box.Width <= scale * .062 && last >= scale * .019)
                glyphs.Add(new(id, box));
        }

        // Capital letters in the title share both a baseline and a height across the first words.
        var tolerance = Math.Max(2, scale / 400);
        var leading = glyphs.Where(g => g.Box.Left < scale * .43).ToArray();
        if (leading.Length < 4) return null;
        var reference = leading.Select(g => g.Box).OrderByDescending(box => leading.Count(g =>
            Math.Abs(g.Box.Bottom - box.Bottom) <= tolerance && Math.Abs(g.Box.Height - box.Height) <= tolerance)).First();
        var aligned = glyphs.Where(g => Math.Abs(g.Box.Bottom - reference.Bottom) <= tolerance * 2 &&
            Math.Abs(g.Box.Height - reference.Height) <= tolerance * 2).OrderBy(g => g.Box.Left).ToArray();
        if (aligned.Length < 4 || aligned[0].Box.Left > scale * .12) return null;
        var keep = new HashSet<int>();
        int end = aligned[0].Box.Right;
        foreach (var g in aligned)
        {
            if (g.Box.Left - end > reference.Height * 2.4) break;
            keep.Add(g.Id);
            end = Math.Max(end, g.Box.Right);
        }
        if (keep.Count < 4 || end - aligned[0].Box.Left < scale * .075) return null;
        end = Math.Min(w, end + tolerance * 2);
        var mask = new byte[end * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < end; x++)
                if (keep.Contains(labels[y * w + x])) mask[y * end + x] = 255;
        return new(new PixelBand(end, h, mask), end, aligned[0].Box.Left);
    }
}
