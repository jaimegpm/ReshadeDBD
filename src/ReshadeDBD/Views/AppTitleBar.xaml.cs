using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class AppTitleBar : UserControl
{
    private CaptionHitTest? hitTest;

    public AppTitleBar() => InitializeComponent();

    private void Attach(object sender, RoutedEventArgs e)
    {
        if (hitTest != null || Window.GetWindow(this) is not { } window || PresentationSource.FromVisual(window) is not HwndSource source) return;
        hitTest = new CaptionHitTest(source, window, [Minimize, Maximize, Close]);
        // A maximized window moves its content inside the work area, so the draggable strip is measured again.
        window.StateChanged += (_, _) => Dispatcher.InvokeAsync(FitCaption, DispatcherPriority.Loaded);
        FitCaption();
    }

    private void FitCaption(object sender, SizeChangedEventArgs e) => FitCaption();

    private void FitCaption()
    {
        if (!IsLoaded || Window.GetWindow(this) is not { } window || WindowChrome.GetWindowChrome(window) is not { } chrome) return;
        chrome.CaptionHeight = Math.Max(0, TranslatePoint(new Point(0, ActualHeight), window).Y - chrome.ResizeBorderThickness.Top);
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(Window.GetWindow(this));

    private void SearchClick(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.OpenSelector();

    private void SearchTip(object sender, ToolTipEventArgs e)
    {
        var shortcut = (Window.GetWindow(this) as MainWindow)?.Settings.Current.Selector.Shortcut.ShortLabel;
        Search.ToolTip = string.IsNullOrEmpty(shortcut) ? "Open quick selector" : $"Open quick selector ({shortcut})";
    }

    private void MaximizeClick(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
        else SystemCommands.MaximizeWindow(window);
    }

    private void CloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(Window.GetWindow(this));

    private void OpenSystemMenu(object sender, RoutedEventArgs e)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var location = PointToScreen(new Point(0, ActualHeight));
        SystemCommands.ShowSystemMenu(Window.GetWindow(this), target.TransformFromDevice.Transform(location));
    }
}
