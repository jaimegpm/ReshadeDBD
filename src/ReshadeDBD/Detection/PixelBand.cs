using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ReshadeDBD.Detection;

internal sealed class PixelBand(int width, int height, byte[] gray)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Gray { get; } = gray;

    public static PixelBand Read(Bitmap source, Rectangle area)
    {
        var bits = source.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var gray = new byte[area.Width * area.Height];
            var row = new byte[area.Width * 4];
            for (var y = 0; y < area.Height; y++)
            {
                Marshal.Copy(bits.Scan0 + y * bits.Stride, row, 0, row.Length);
                var index = y * area.Width;
                for (int x = 0, b = 0; x < area.Width; x++, b += 4)
                    gray[index + x] = (byte)((row[b + 2] * 54 + row[b + 1] * 183 + row[b] * 19) >> 8);
            }
            return new(area.Width, area.Height, gray);
        }
        finally { source.UnlockBits(bits); }
    }

    public int RuleEnd(int y, int scale)
    {
        var dy = Math.Max(2, scale / 365);
        if (y < dy || y >= Height - dy) return 0;
        int last = -1, gap = Math.Max(12, scale / 50);
        for (int x = 0; x < Width; x++)
        {
            var i = y * Width + x;
            if (Gray[i] - Math.Max(Gray[i - dy * Width], Gray[i + dy * Width]) >= 7) last = x;
            if (last > scale / 13 && x - last > gap) break;
        }
        return Math.Clamp(last + gap / 2, 1, Width);
    }

    public int TextEnd(int top, int bottom, int scale)
    {
        var offset = Math.Max(2, scale / 320);
        var gap = Math.Max(10, (bottom - top) / 2);
        int last = 0, count = 0;
        for (int x = offset; x < Width - offset; x++)
        {
            int hits = 0;
            for (int y = top; y < bottom; y++)
            {
                var i = y * Width + x;
                if (Gray[i] > 94 && Gray[i] - Math.Min(Gray[i - offset], Gray[i + offset]) > 35) hits++;
            }
            if (hits >= Math.Max(2, scale / 580)) { last = x; count++; }
            if (count > 5 && x - last > gap) break;
        }
        return Math.Clamp(last + gap / 2, 1, Width);
    }

    public TesseractOCR.Pix.Image LineImage(int top, int bottom, int end, bool contrast)
    {
        const int border = 8;
        var w = end + 2 * border;
        var h = bottom - top + 2 * border;
        var image = TesseractOCR.Pix.Image.Create(w, h, 8);
        var pixels = image.GetData();
        var stride = pixels.WordsPerLine * 4;
        var data = new byte[stride * h];
        Array.Fill(data, (byte)255);
        Span<int> histogram = stackalloc int[256];
        for (int y = top; y < bottom; y++)
            for (int x = 0; x < end; x++) histogram[Gray[y * Width + x]]++;
        int threshold = Otsu(histogram, end * (bottom - top));
        for (int y = top; y < bottom; y++)
        {
            var line = (y - top + border) * stride + border;
            for (int x = 0; x < end; x++)
            {
                var v = Gray[y * Width + x];
                data[line + x] = contrast ? (byte)(v > threshold ? 0 : 255) : (byte)(255 - v);
            }
        }
        Marshal.Copy(data, 0, pixels.PixData, data.Length);
        pixels.EndianByteSwap();
        return image;
    }

    private static int Otsu(ReadOnlySpan<int> histogram, int total)
    {
        double sum = 0, lowerSum = 0, best = -1;
        int lower = 0, threshold = 0;
        for (int v = 0; v < 256; v++) sum += histogram[v] * v;
        for (int v = 0; v < 255; v++)
        {
            lower += histogram[v];
            lowerSum += histogram[v] * v;
            if (lower == 0 || lower == total) continue;
            var difference = lowerSum / lower - (sum - lowerSum) / (total - lower);
            var variance = (double)lower * (total - lower) * difference * difference;
            if (variance > best) { best = variance; threshold = v; }
        }
        return threshold;
    }
}
