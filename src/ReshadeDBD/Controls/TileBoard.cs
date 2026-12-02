using System.Windows;
using System.Windows.Controls;

namespace ReshadeDBD.Controls;

// Lays tiles out in equal columns, as large as the board allows while every tile still fits in view.
public sealed class TileBoard : Panel
{
    public static readonly DependencyProperty ViewportHeightProperty = DependencyProperty.Register(nameof(ViewportHeight), typeof(double), typeof(TileBoard),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    private const double Narrowest = 140, Widest = 320, Gap = 12;
    private int columns = 1;
    private Size cell;

    // The height the tiles may fill before the board scrolls.
    public double ViewportHeight { get => (double)GetValue(ViewportHeightProperty); set => SetValue(ViewportHeightProperty, value); }
    // The room a tile takes below its 16:9 photo.
    public double Footer { get; set; }

    protected override Size MeasureOverride(Size available)
    {
        var count = InternalChildren.Count;
        if (count == 0 || double.IsInfinity(available.Width)) return default;
        Fit(available.Width, count);
        foreach (UIElement child in InternalChildren) child.Measure(cell);
        var rows = Rows(count, columns);
        return new(available.Width, rows * (cell.Height + Gap) - Gap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new(new Point(i % columns * (cell.Width + Gap), i / columns * (cell.Height + Gap)), cell));
        return final;
    }

    // Takes the fewest columns whose tiles all fit the height, and the narrowest tiles once nothing fits.
    private void Fit(double width, int count)
    {
        var most = Math.Max(1, (int)((width + Gap) / (Narrowest + Gap)));
        for (columns = 1; ; columns++)
        {
            var side = Math.Floor((width - Gap * (columns - 1)) / columns);
            cell = new(side, Math.Round(side * 9 / 16) + Footer);
            if (columns >= most || side <= Widest && Rows(count, columns) * (cell.Height + Gap) - Gap <= ViewportHeight) return;
        }
    }

    private static int Rows(int count, int columns) => (count + columns - 1) / columns;
}
