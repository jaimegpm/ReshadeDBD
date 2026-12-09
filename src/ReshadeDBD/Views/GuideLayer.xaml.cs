using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

// The first run tour: a welcome card, then one lit part of the library at a time with a card that explains it.
public partial class GuideLayer : UserControl
{
    private sealed record Step(TourStop Stop, string Title, string Detail);

    public static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(nameof(Backdrop), typeof(UIElement), typeof(GuideLayer));
    // Room around a lit part, between it and its card, and between the card and the window edge.
    private const double Halo = 4, Reach = 28, Edge = 8;
    // How far below its top a card meets the line, and how close to a card corner the line may end.
    private const double Shoulder = 34, Corner = 16;
    private readonly RectangleGeometry page = new();
    private readonly RectangleGeometry hole = new() { RadiusX = 10, RadiusY = 10 };
    private readonly RectangleGeometry ring = new() { RadiusX = 10, RadiusY = 10 };
    private LibraryView library = null!;
    private IInputElement? origin;
    private Step[] steps = [];
    // The welcome card comes before the first step.
    private int index = -1;

    // The page that goes out of focus behind the welcome card.
    public UIElement? Backdrop { get => (UIElement?)GetValue(BackdropProperty); set => SetValue(BackdropProperty, value); }
    public event Action? Finished;

    public GuideLayer()
    {
        InitializeComponent();
        Shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, page, hole);
        Ring.Data = ring;
        // The page under the tour settles first, so every part is measured where it ends up after a resize or a return from the tray.
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(() => Place(false), DispatcherPriority.Loaded);
        IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(() => Place(false), DispatcherPriority.Loaded);
    }

    public void Start(LibraryView view, SelectorShortcut shortcut)
    {
        library = view;
        origin = Keyboard.FocusedElement;
        library.EnterTour();
        Visibility = Visibility.Visible;
        UpdateLayout();
        steps = Tour(shortcut).Where(step => library.TourTarget(step.Stop) != null).ToArray();
        index = -1;
        Place(false);
        if (SystemParameters.ClientAreaAnimation)
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, (Duration)FindResource("SlowDuration")));
        Begin.Focus();
    }

    private static Step[] Tour(SelectorShortcut shortcut) =>
    [
        new(TourStop.Selector, "Quick selector", "Set up your search here. " +
            (shortcut.VirtualKey == 0 ? "Open it from the tray or title bar" : $"Press {shortcut.Label} while you play") +
            ", type a map and press Enter to apply its preset."),
        new(TourStop.Detection, "Map detection", "Or let the app do it. It reads the map title on a small part of the screen and switches only when it is sure. Still in beta."),
        new(TourStop.Packs, "Packs", "Both work with the active pack. One comes with the app, and the plus imports a folder of your own without changing its files."),
        new(TourStop.TileName, "Every map has a tile", "The board always lists every map in the game, whatever the pack."),
        new(TourStop.TilePreset, "With its preset below", "This is the preset the pack uses on that map. An imported pack is matched by name for you."),
        new(TourStop.DefaultTile, "Dimmed maps", "A dimmed map has no preset of its own in this pack, so it uses the pack default."),
        new(TourStop.PresetChoice, "Change it in seconds", "Select a map and choose its preset here. It is saved at once, so a pack is set up only once."),
        new(TourStop.Preview, "Preview without the game", "See the preset on real photos of the map, drawn by ReShade itself."),
        new(TourStop.Views, "Maps or presets", "Switch the board to list every preset of the pack with the maps that use it."),
        new(TourStop.Settings, "Settings", "Your game installation, interface scale and how the app starts. You can take this tour again from About.")
    ];

    // Lights the part of the current step and seats its card beside it, or centres the welcome card over a page out of focus.
    private void Place(bool glide)
    {
        if (!IsVisible || ActualWidth < 1) return;
        glide &= SystemParameters.ClientAreaAnimation;
        page.Rect = new(0, 0, ActualWidth, ActualHeight);
        var target = index < 0 ? null : library.TourTarget(steps[index].Stop);
        // A part that left the screen since the tour began gives its turn to the next one.
        if (index >= 0 && target == null)
        {
            Go(1);
            return;
        }
        Intro.Visibility = index < 0 ? Visibility.Visible : Visibility.Collapsed;
        Card.Visibility = Ring.Visibility = Lead.Visibility = LeadStart.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Backdrop != null) Backdrop.Effect = index < 0 ? (Effect)FindResource("BackdropBlur") : null;
        if (target is not var (lit, part))
        {
            UpdateLayout();
            var centre = new Rect(ActualWidth / 2, ActualHeight / 2, 0, 0);
            Seat(Intro, new(centre.X - Intro.ActualWidth / 2, Math.Max(Edge, centre.Y - Intro.ActualHeight / 2)));
            Move(hole, centre, false);
            Move(ring, centre, false);
            return;
        }

        var step = steps[index];
        StepText.Text = $"STEP {index + 1} OF {steps.Length}";
        TitleText.Text = step.Title;
        Description.Text = step.Detail;
        Advance.Content = index == steps.Length - 1 ? "Done" : "Next";
        AutomationProperties.SetName(Card, step.Title);
        // The card takes the height of its new text, and a part scrolled away comes back, before either is measured.
        lit.BringIntoView();
        UpdateLayout();
        var box = Bounds(lit);
        var mark = part == lit ? box : Bounds(part);
        var (corner, from, to) = Beside(box, mark, new(Card.ActualWidth, Card.ActualHeight));
        Seat(Card, corner);
        Seat(LeadStart, new(from.X - LeadStart.Width / 2, from.Y - LeadStart.Height / 2));
        (Lead.X1, Lead.Y1, Lead.X2, Lead.Y2) = (from.X, from.Y, to.X, to.Y);
        Move(hole, box, glide);
        Move(ring, mark, glide);
        var travel = ((Duration)FindResource("MoveDuration")).TimeSpan;
        Reveal(Card, glide, TimeSpan.Zero);
        Reveal(Lead, glide, travel);
        Reveal(LeadStart, glide, travel);
    }

    private Rect Bounds(FrameworkElement element)
    {
        var bounds = new Rect(element.TranslatePoint(new Point(), this), new Size(element.ActualWidth, element.ActualHeight));
        bounds.Inflate(Halo, Halo);
        return bounds;
    }

    // Finds room for the card beside the lit area, then below or above it, and the line from the marked part to the card.
    private (Point Corner, Point From, Point To) Beside(Rect box, Rect mark, Size card)
    {
        double Fit(double value, double size, double room) => Math.Clamp(value, Edge, Math.Max(Edge, room - size - Edge));
        var middle = new Point(mark.Left + mark.Width / 2, mark.Top + mark.Height / 2);
        var right = box.Right + Reach + card.Width <= ActualWidth - Edge;
        if (right || box.Left - Reach - card.Width >= Edge)
        {
            var x = right ? box.Right + Reach : box.Left - Reach - card.Width;
            var y = Fit(middle.Y - Shoulder, card.Height, ActualHeight);
            var level = Math.Clamp(middle.Y, y + Corner, y + card.Height - Corner);
            return (new(x, y), new(right ? mark.Right : mark.Left, level), new(right ? x : x + card.Width, level));
        }
        var below = box.Bottom + Reach + card.Height <= ActualHeight - Edge;
        var top = Fit(below ? box.Bottom + Reach : box.Top - Reach - card.Height, card.Height, ActualHeight);
        var left = Fit(middle.X - card.Width / 2, card.Width, ActualWidth);
        var column = Math.Clamp(middle.X, left + Corner, left + card.Width - Corner);
        return (new(left, top), new(column, below ? mark.Bottom : mark.Top), new(column, below ? top : top + card.Height));
    }

    private static void Seat(UIElement element, Point corner)
    {
        Canvas.SetLeft(element, corner.X);
        Canvas.SetTop(element, corner.Y);
    }

    // The lit area and its ring travel to the next part instead of jumping there.
    private void Move(RectangleGeometry shape, Rect to, bool glide)
    {
        var from = shape.Rect;
        shape.BeginAnimation(RectangleGeometry.RectProperty, null);
        shape.Rect = to;
        if (glide)
            shape.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(from, to, (Duration)FindResource("MoveDuration"))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    // Fades a part in at its new place, after the wait the travelling ring needs.
    private void Reveal(UIElement element, bool glide, TimeSpan wait)
    {
        if (!glide)
        {
            element.BeginAnimation(OpacityProperty, null);
            return;
        }
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(wait)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(wait + ((Duration)FindResource("SlowDuration")).TimeSpan)));
        element.BeginAnimation(OpacityProperty, fade);
    }

    // Goes to the nearest step in that direction that still has something to point at, and ends after the last one.
    private void Go(int direction)
    {
        var next = index + direction;
        while (next >= 0 && next < steps.Length && library.TourTarget(steps[next].Stop) == null) next += direction;
        if (next >= steps.Length)
        {
            End();
            return;
        }
        index = Math.Max(next, -1);
        Place(true);
        (index < 0 ? Begin : Advance).Focus();
    }

    private void Next(object sender, RoutedEventArgs e) => Go(1);
    private void Back(object sender, RoutedEventArgs e) => Go(-1);
    private void Skip(object sender, RoutedEventArgs e) => End();

    // The arrow keys walk the tour, so a hand on the keyboard never has to find a button.
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Right) Go(1);
        else if (e.Key == Key.Left && index >= 0) Go(-1);
        else return;
        e.Handled = true;
    }

    public void End()
    {
        if (!IsVisible) return;
        Visibility = Visibility.Collapsed;
        if (Backdrop != null) Backdrop.Effect = null;
        library.LeaveTour();
        origin?.Focus();
        Finished?.Invoke();
    }
}
