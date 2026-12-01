using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReshadeDBD.Integration;
using ReshadeDBD.Storage;
using ReshadeDBD.Views;
using ReshadeDBD.Windows;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace ReshadeDBD.Selector;

public partial class QuickSelectorWindow : Window
{
    public static readonly DependencyProperty ShowPicturesProperty = DependencyProperty.Register(nameof(ShowPictures), typeof(bool), typeof(QuickSelectorWindow), new PropertyMetadata(true));
    public bool ShowPictures { get => (bool)GetValue(ShowPicturesProperty); private set => SetValue(ShowPicturesProperty, value); }
    private readonly MainWindow shell;
    private SelectorIndex? index;
    private Pack? indexedPack;
    private SelectorLayout? placement;
    private nint previous;
    private ModifierKeys opener;
    private bool editing, applying, opening, dragging;
    private int rowCount;

    public QuickSelectorWindow(MainWindow shell)
    {
        this.shell = shell;
        InitializeComponent();
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (!opening && !dragging && IsVisible) Dismiss(false); };
    }

    public void Open(bool position, ModifierKeys modifiers)
    {
        if (applying) return;
        if (IsVisible) { Dismiss(true); return; }
        opening = true;
        try
        {
            previous = ForegroundWindow.GetForegroundWindow();
            opener = modifiers;
            editing = position;
            var options = shell.Settings.Current.Selector;
            var pack = shell.Library.Active;
            if (!ReferenceEquals(pack, indexedPack))
            {
                index = new SelectorIndex(shell.Library, pack);
                indexedPack = pack;
            }
            ShowPictures = options.Thumbnails;
            Query.Clear();
            Hint.Text = position ? "Drag this bar to position it" : options.Mode == SearchMode.Map ? "Search maps" : "Search presets";
            Hint.Visibility = Visibility.Visible;
            PackName.Text = pack.Name;
            PackName.Visibility = position ? Visibility.Collapsed : Visibility.Visible;
            Done.Visibility = position ? Visibility.Visible : Visibility.Collapsed;
            Query.Visibility = position ? Visibility.Collapsed : Visibility.Visible;
            Bar.Cursor = position ? Cursors.SizeAll : Cursors.Arrow;
            var screen = SelectorScreen.Choose(previous, options.Position);
            var (x, y) = (options.Position?.X ?? 0.5, options.Position?.Y ?? 0.22);
            SetPlacement(screen, x, y);
            SetResults([], position ? "Suggestions open on the side with room." : null);
            Opacity = 0;
            new WindowInteropHelper(this).EnsureHandle();
            UpdateBounds();
            Show();
            UpdateBounds();
            Opacity = 1;
            var handle = new WindowInteropHelper(this).Handle;
            ForegroundWindow.Activate(handle);
            Activate();
            if (!position)
            {
                Query.Focus();
                Keyboard.Focus(Query);
                Dispatcher.BeginInvoke(() => { if (IsActive && IsVisible) Keyboard.Focus(Query); }, DispatcherPriority.Input);
            }
        }
        finally { opening = false; }
    }

    private void SetPlacement(Forms.Screen screen, double x, double y)
    {
        var zoom = shell.Settings.Current.Zoom / 100d;
        Surface.LayoutTransform = new ScaleTransform(zoom, zoom);
        placement = SelectorLayout.Place(screen.WorkingArea, x, y, WindowPlacement.Scale(screen) * zoom);
        var up = placement.Above;
        Grid.SetRow(Bar, up ? 1 : 0);
        Grid.SetRow(Panel, up ? 0 : 1);
        FirstRow.Height = up ? new GridLength(1, GridUnitType.Star) : new GridLength(48);
        SecondRow.Height = up ? new GridLength(48) : new GridLength(1, GridUnitType.Star);
        Panel.Margin = up ? new Thickness(0,0,0,4) : new Thickness(0,4,0,0);
    }

    private void UpdateBounds()
    {
        if (placement != null) SelectorScreen.Move(this, placement.Bounds(rowCount));
    }

    private void SetResults(SelectorResult[] matches, string? notice)
    {
        rowCount = notice != null ? 1 : matches.Length;
        var up = placement?.Above == true;
        Results.ItemsSource = up ? matches.Reverse().ToArray() : matches;
        Panel.Visibility = rowCount == 0 ? Visibility.Collapsed : Visibility.Visible;
        Notice.Text = notice ?? "";
        Notice.Visibility = notice == null ? Visibility.Collapsed : Visibility.Visible;
        Results.Visibility = notice == null ? Visibility.Visible : Visibility.Collapsed;
        UpdateBounds();
        if (matches.Length > 0) Select(up ? matches.Length - 1 : 0);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsVisible || editing || opening || index == null) return;
        var text = Query.Text;
        Hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var matches = index.Search(shell.Settings.Current.Selector.Mode, text);
        SetResults(matches, matches.Length == 0 && text.Trim().Length != 0 ? "No matches in " + shell.Library.Active.Name : null);
    }

    private void Select(int selected)
    {
        if (Results.Items.Count == 0) return;
        Results.SelectedIndex = Math.Clamp(selected, 0, Results.Items.Count - 1);
        Results.ScrollIntoView(Results.SelectedItem);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Dismiss(true); e.Handled = true; return; }
        if (editing) { if (e.Key == Key.Enter) Dismiss(true); return; }
        switch (e.Key)
        {
            case Key.Up: Select(Results.SelectedIndex - 1); break;
            case Key.Down: Select(Results.SelectedIndex + 1); break;
            case Key.Enter: if (Results.SelectedItem is SelectorResult item) Apply(item); break;
            default: return;
        }
        e.Handled = true;
    }

    private void ResultClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Results, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: SelectorResult result }) Apply(result);
    }

    private async void Apply(SelectorResult result)
    {
        if (applying) return;
        try
        {
            var game = shell.Game ?? throw new InvalidOperationException("Choose your game in Settings, then open the selector again.");
            if (!game.Configured) throw new InvalidOperationException("Set up ReShade under Installation first.");
            var slots = new LiveBindings(game, shell.Settings.Root).Read();
            if (slots.Length == 0) throw new InvalidOperationException("Open Settings > Quick selector and choose Connect ReShade before playing.");
            var missing = shell.MissingEffects(result.Preset);
            if (missing.Length > 0) throw new InvalidOperationException("Missing effects: " + string.Join(", ", missing));
            var target = ForegroundWindow.FindGame(game, previous);
            if (target == 0) throw new InvalidOperationException("Start Dead by Daylight to apply this preset.");
            applying = true;
            if (!ForegroundWindow.Activate(target)) throw new InvalidOperationException("Focus the game and reopen the selector.");
            Dismiss(false);
            await LivePresetSwitch.ApplyAsync(game, result.Preset, slots, target, opener);
            shell.SetSelectorStatus("Applied " + result.Preset.Name);
        }
        catch (Exception ex)
        {
            if (IsVisible) SetResults([], ex.Message);
            else shell.SetSelectorStatus(ex.Message, true);
        }
        finally { applying = false; }
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        if (!editing || e.OriginalSource is DependencyObject child && (child == Done || Done.IsAncestorOf(child))) return;
        if (placement == null) return;
        dragging = true;
        try
        {
            DragMove();
            var bounds = SelectorScreen.Bounds(this);
            var input = new Drawing.Rectangle(bounds.Left, placement.Above ? bounds.Bottom - placement.Input.Height : bounds.Top,
                bounds.Width, placement.Input.Height);
            var screen = Forms.Screen.FromPoint(new Drawing.Point(input.Left + input.Width / 2, input.Top + input.Height / 2));
            var fraction = SelectorLayout.Fraction(screen.WorkingArea, input);
            shell.Settings.Change(s => s with { Selector = s.Selector with { Position = new(screen.DeviceName, fraction.X, fraction.Y) } });
            SetPlacement(screen, fraction.X, fraction.Y);
            UpdateBounds();
        }
        finally { dragging = false; }
    }

    private void FinishPosition(object sender, RoutedEventArgs e) => Dismiss(true);

    private void Dismiss(bool restore)
    {
        if (!IsVisible) return;
        if (restore) ForegroundWindow.Activate(previous);
        Hide();
        Results.ItemsSource = null;
    }
}
