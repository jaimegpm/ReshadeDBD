using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class AppTitleBar : UserControl
{
    public AppTitleBar()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is not { } window) return;
            window.StateChanged -= WindowStateChanged;
            window.StateChanged += WindowStateChanged;
        };
    }

    private void WindowStateChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(ArrangeCaption, DispatcherPriority.Loaded);

    private void RefreshInset(object sender, RoutedEventArgs e) => ArrangeCaption();

    // The bar is as tall as the native caption buttons, which Windows shortens when the window is maximized.
    private void ArrangeCaption()
    {
        if (!IsLoaded || Window.GetWindow(this) is not { } window || window.WindowState == WindowState.Minimized) return;
        var tallest = (double)FindResource("TitleBarHeight");
        var size = WindowPlacement.CaptionButtonsSize(this, window, tallest);
        Height = Math.Min(size.Height, tallest);
        CaptionButtons.Width = size.Width;
        if (WindowChrome.GetWindowChrome(window) is not { } chrome) return;
        var bottom = TranslatePoint(new Point(0, Height), window).Y;
        chrome.CaptionHeight = Math.Max(0, bottom - chrome.ResizeBorderThickness.Top);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.InvokeAsync(ArrangeCaption, DispatcherPriority.Loaded);
    }

    private void OpenSystemMenu(object sender, RoutedEventArgs e)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var location = PointToScreen(new Point(0, ActualHeight));
        SystemCommands.ShowSystemMenu(Window.GetWindow(this), target.TransformFromDevice.Transform(location));
    }
}
