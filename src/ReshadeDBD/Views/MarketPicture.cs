using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Views;

public sealed class MarketPicture : Image
{
    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(nameof(Photo), typeof(ImageObject), typeof(MarketPicture),
        new PropertyMetadata(null, (obj, _) => ((MarketPicture)obj).LoadPhoto()));
    public ImageObject? Photo { get => (ImageObject?)GetValue(PhotoProperty); set => SetValue(PhotoProperty, value); }
    public int DecodeWidth { get; set; } = 160;
    private CancellationTokenSource? pending;

    public MarketPicture()
    {
        IsVisibleChanged += (_, _) => LoadPhoto();
        Unloaded += (_, _) => { pending?.Cancel(); Source = null; };
    }

    private async void LoadPhoto()
    {
        pending?.Cancel();
        Source = null;
        ToolTip = null;
        if (!IsVisible || Photo is not { } photo) return;
        DependencyObject? parent = this;
        while (parent != null && parent is not MarketView) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not MarketView market) return;
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            var image = await market.Feed.PhotoAsync(photo, DecodeWidth, request.Token);
            if (!request.IsCancellationRequested) Source = image;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!request.IsCancellationRequested) ToolTip = "Preview unavailable. Refresh Market to try again.";
        }
        finally { if (pending == request) pending = null; }
    }
}
