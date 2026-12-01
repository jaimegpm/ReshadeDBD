using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReshadeDBD.Views;

public partial class GuideLayer : UserControl
{
    public event Action? Finished;
    private FrameworkElement[] targets = [];
    private int step;
    private static readonly (string Title, string Detail)[] Steps = [
        ("Choose a pack","This list selects the pack you are using. Its presets appear beside it."),
        ("Import your folder","Choose a folder to add its presets as a new pack. You can rename it at any time."),
        ("Preview a preset","Open a map with real ReShade effects. Switch photos, compare the original or use F11 for full screen."),
        ("Review your installation","Settings contains your game installation, ReShade status and interface scale.")];
    public GuideLayer()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Position();
    }
    public void Start(FrameworkElement[] controls)
    {
        targets = controls;
        step = 0;
        Visibility = Visibility.Visible;
        UpdateLayout();
        Position();
        Advance.Focus();
    }
    private void Position()
    {
        if (!IsVisible || targets.Length == 0 || ActualWidth < 1 || !targets[step].IsVisible)
            return;
        var target = targets[step];
        var p = target.TranslatePoint(new Point(), this);
        var box = new Rect(p.X - 3, p.Y - 3, target.ActualWidth + 6, target.ActualHeight + 6);
        if (step == 0)
            box.Height = Math.Min(box.Height, 98);
        Shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), new RectangleGeometry(box, 7, 7));
        System.Windows.Controls.Canvas.SetLeft(FocusRing, box.X);
        System.Windows.Controls.Canvas.SetTop(FocusRing, box.Y);
        FocusRing.Width = box.Width;
        FocusRing.Height = box.Height;
        TitleText.Text = Steps[step].Title;
        Description.Text = Steps[step].Detail;
        Advance.Content = step == Steps.Length - 1 ? "Done" : "Next";
        Card.Measure(new Size(270, double.PositiveInfinity));
        var height = Card.DesiredSize.Height;
        var x = box.Right + 10 + 270 < ActualWidth ? box.Right + 10 : box.Left;
        var y = x > box.Right ? box.Top : box.Bottom + 8;
        if (y + height > ActualHeight)
            y = box.Top - height - 9;
        System.Windows.Controls.Canvas.SetLeft(Card, Math.Clamp(x, 6, Math.Max(6, ActualWidth - 276)));
        System.Windows.Controls.Canvas.SetTop(Card, Math.Clamp(y, 6, Math.Max(6, ActualHeight - height - 6)));
    }
    private void Next(object sender, RoutedEventArgs e)
    {
        if (++step == Steps.Length)
        {
            step = 0;
            End();
        }
        else
            Position();
    }
    private void Skip(object sender, RoutedEventArgs e) => End();
    public void End()
    {
        Visibility = Visibility.Collapsed;
        Finished?.Invoke();
    }
}
