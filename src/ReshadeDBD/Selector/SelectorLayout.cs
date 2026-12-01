using System.Drawing;

namespace ReshadeDBD.Selector;

public sealed record SelectorLayout(Rectangle Work, Rectangle Input, bool Above, int MaximumResults, int Row, int Insets)
{
    public static SelectorLayout Place(Rectangle work, double x, double y, double scale)
    {
        int Pixels(double value) => Math.Max(1, (int)Math.Round(value * scale));
        var width = Math.Min(Pixels(460), work.Width);
        var height = Math.Min(Pixels(52), work.Height);
        var left = work.Left + (int)Math.Round(Math.Clamp(x, 0, 1) * (work.Width - width));
        var top = work.Top + (int)Math.Round(Math.Clamp(y, 0, 1) * (work.Height - height));
        var input = new Rectangle(left, top, width, height);
        // Each result row is 50 pixels; the gap, edges and key hints around them add another 50.
        var row = Pixels(50);
        var insets = Pixels(50);
        var below = work.Bottom - input.Bottom;
        var above = input.Top - work.Top;
        var up = below < 5 * row + insets && above > below;
        return new(work, input, up, Math.Min(5 * row + insets, up ? above : below), row, insets);
    }

    public Rectangle Bounds(int count)
    {
        var resultHeight = count == 0 ? 0 : Math.Min(MaximumResults, Math.Min(count, 5) * Row + Insets);
        return new(Input.X, Above ? Input.Y - resultHeight : Input.Y, Input.Width, Input.Height + resultHeight);
    }

    public static (double X, double Y) Fraction(Rectangle work, Rectangle input) =>
        (Math.Clamp((input.Left - work.Left) / (double)Math.Max(1, work.Width - input.Width), 0, 1),
         Math.Clamp((input.Top - work.Top) / (double)Math.Max(1, work.Height - input.Height), 0, 1));
}
