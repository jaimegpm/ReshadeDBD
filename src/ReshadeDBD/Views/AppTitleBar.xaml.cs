using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class AppTitleBar : UserControl
{
    public AppTitleBar() => InitializeComponent();

    private void RefreshInset(object sender, RoutedEventArgs e) => ArrangeCaption();

    private void ArrangeCaption()
    {
        if (!IsLoaded || Window.GetWindow(this) is not { } window || window.WindowState == WindowState.Minimized) return;
        var size = WindowPlacement.CaptionButtonsSize(this, window);
        CaptionButtons.Width = size.Width;
        CaptionButtons.BorderThickness = new Thickness(0, 0, 0, ActualHeight - size.Height);
        TitleContent.Height = size.Height;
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
