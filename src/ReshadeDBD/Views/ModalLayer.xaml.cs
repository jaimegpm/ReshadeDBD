using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ReshadeDBD.Controls;

namespace ReshadeDBD.Views;

// A card asks with an action and a way out, or without an action shows a panel that only closes.
public sealed record ModalCard(string Title, UIElement Content, string? Action = null, string Dismiss = "Cancel")
{
    public string? Eyebrow { get; init; }
    public Geometry? Icon { get; init; }
    public double Width { get; init; } = 420;
    // A set height keeps a panel with sections the same size, and leaves the scrolling to its content.
    public double? Height { get; init; }
    public UIElement? Focus { get; init; }
    // An offer nobody asked for starts on its way out, so a key meant for the page never accepts it.
    public bool Unprompted { get; init; }
    // Asked when the card's turn comes, because it may have waited behind another one.
    public Func<bool>? StillWanted { get; init; }
}

// Shows one card at a time over a blurred page, and keeps it waiting while the window is hidden.
public partial class ModalLayer : UserControl
{
    public static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(nameof(Backdrop), typeof(UIElement), typeof(ModalLayer));
    private readonly SemaphoreSlim turn = new(1, 1);
    private TaskCompletionSource<bool>? answer;
    private ModalCard? card;

    public UIElement? Backdrop { get => (UIElement?)GetValue(BackdropProperty); set => SetValue(BackdropProperty, value); }
    public bool IsOpen => answer != null;

    public ModalLayer()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(TakeFocus, DispatcherPriority.Input);
    }

    public async Task<bool> ShowAsync(ModalCard request)
    {
        await turn.WaitAsync();
        if (request.StillWanted?.Invoke() == false)
        {
            turn.Release();
            return false;
        }
        var origin = Keyboard.FocusedElement;
        try
        {
            card = request;
            answer = new();
            Eyebrow.Text = request.Eyebrow;
            Eyebrow.Visibility = request.Eyebrow == null ? Visibility.Collapsed : Visibility.Visible;
            Heading.Text = request.Title;
            Body.Content = request.Content;
            Dismiss.Content = request.Dismiss;
            Accept.Content = request.Action;
            Ui.SetIcon(Accept, request.Icon);
            Actions.Visibility = request.Action == null ? Visibility.Collapsed : Visibility.Visible;
            Shut.Visibility = request.Action == null ? Visibility.Visible : Visibility.Collapsed;
            Card.MaxWidth = request.Width;
            Card.MaxHeight = request.Height ?? double.PositiveInfinity;
            Card.VerticalAlignment = request.Height == null ? VerticalAlignment.Center : VerticalAlignment.Stretch;
            Scroller.VerticalScrollBarVisibility = request.Height == null ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            AutomationProperties.SetName(Card, request.Title);
            if (Backdrop != null) Backdrop.Effect = (Effect)FindResource("BackdropBlur");
            Visibility = Visibility.Visible;
            if (SystemParameters.ClientAreaAnimation)
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, (Duration)FindResource("FastDuration")));
            return await answer.Task;
        }
        finally
        {
            answer = null;
            card = null;
            Visibility = Visibility.Collapsed;
            Body.Content = null;
            if (Backdrop != null) Backdrop.Effect = null;
            origin?.Focus();
            turn.Release();
        }
    }

    private void TakeFocus()
    {
        if (!IsVisible || card == null || IsKeyboardFocusWithin) return;
        var target = card.Focus ?? (card.Action == null ? Shut : card.Unprompted ? Dismiss : Accept);
        target.Focus();
        if (target is TextBox field) field.SelectAll();
    }

    // Keys arrive after the card's own controls pass on them, so a focused button or a shortcut being recorded keeps Escape and Enter.
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close(false);
        else if (e.Key == Key.Enter && card is { Action: not null, Unprompted: false }) Close(true);
        else return;
        e.Handled = true;
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => Close(true);
    private void DismissClick(object sender, RoutedEventArgs e) => Close(false);
    // A press on the blurred page around the card leaves it, as Escape does.
    private void BackdropPressed(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == sender) Close(false);
    }

    // Closes a panel so that another card can take its place, and leaves a question waiting for its answer.
    internal void ClosePanel()
    {
        if (card is { Action: null }) Close(false);
    }
    private void Close(bool accepted) => answer?.TrySetResult(accepted);
}
