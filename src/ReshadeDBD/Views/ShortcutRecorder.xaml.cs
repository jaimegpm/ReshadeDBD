using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ReshadeDBD.Controls;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

public partial class ShortcutRecorder : UserControl
{
    private bool recording;
    private HwndSource? recordWindow;
    public bool AllowMouse { get; set; } = true;
    public bool AllowWheel { get; set; } = true;
    public string Subject { get; set; } = "shortcut";
    public bool IsRecording => recording;
    public event Action? RecordingStarted;
    public event Action? RecordingCanceled;
    public event Action<SelectorShortcut>? Recorded;

    public ShortcutRecorder()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            AutomationProperties.SetName(Record, "Record the " + Subject);
            AutomationProperties.SetName(ClearButton, "Remove the " + Subject);
            Record.ToolTip = AllowMouse ? "Click, then press a key or mouse button with any modifiers" : "Click, then press a key combination";
            ClearButton.ToolTip = "Remove the " + Subject;
        };
        Unloaded += (_, _) => Cancel();
        IsEnabledChanged += (_, _) => { if (!IsEnabled) Cancel(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Cancel(); };
    }

    public void Show(SelectorShortcut shortcut)
    {
        if (recording) return;
        Record.Content = Keys(shortcut);
        ClearButton.Visibility = shortcut.VirtualKey == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private UIElement Keys(SelectorShortcut shortcut)
    {
        if (shortcut.VirtualKey == 0) return new TextBlock { Text = "Record a shortcut", Foreground = (Brush)FindResource("Muted") };
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        var parts = shortcut.Label.Split(" + ");
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) keys.Children.Add(new TextBlock { Text = "+", Foreground = (Brush)FindResource("Subtle"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (shortcut.IsMouse && i == parts.Length - 1)
                label.Children.Add(new Icon { Data = (Geometry)FindResource("IconMouse"), Size = 13, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = parts[i], FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            keys.Children.Add(new Border { Style = (Style)FindResource("KeyCap"), Child = label });
        }
        return keys;
    }

    private void Start(object sender, RoutedEventArgs e)
    {
        if (recording) return;
        recording = true;
        recordWindow = PresentationSource.FromVisual(this) as HwndSource;
        recordWindow?.AddHook(HorizontalWheel);
        InputManager.Current.PreProcessInput += ListenToMouse;
        Record.Content = new TextBlock { Text = "Press a shortcut", Foreground = (Brush)FindResource("AccentText"), FontWeight = FontWeights.SemiBold };
        Record.BorderBrush = (Brush)FindResource("Accent");
        RecordingStarted?.Invoke();
        Record.Focus();
    }

    private void Finish(SelectorShortcut? shortcut)
    {
        if (!recording) return;
        recording = false;
        InputManager.Current.PreProcessInput -= ListenToMouse;
        recordWindow?.RemoveHook(HorizontalWheel);
        recordWindow = null;
        Record.ClearValue(BorderBrushProperty);
        if (shortcut == null) RecordingCanceled?.Invoke();
        else Recorded?.Invoke(shortcut);
    }

    private void Cancel() => Finish(null);
    private void FocusLost(object sender, KeyboardFocusChangedEventArgs e) => Cancel();
    private void Clear(object sender, RoutedEventArgs e) => Recorded?.Invoke(new SelectorShortcut(0));

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (!recording) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { Cancel(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        Finish(new SelectorShortcut(KeyInterop.VirtualKeyFromKey(key), Keyboard.Modifiers));
    }

    private void ListenToMouse(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseButtonEventArgs button && button.RoutedEvent == Mouse.PreviewMouseDownEvent)
            MousePressed(this, button);
        else if (e.StagingItem.Input is MouseWheelEventArgs wheel && wheel.RoutedEvent == Mouse.PreviewMouseWheelEvent)
            WheelMoved(this, wheel);
    }

    private nint HorizontalWheel(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x020E && recording && AllowMouse && AllowWheel)
        {
            handled = true;
            Finish(new SelectorShortcut((short)((long)wParam >> 16) > 0 ? SelectorShortcut.WheelRight : SelectorShortcut.WheelLeft, Keyboard.Modifiers));
        }
        return 0;
    }

    private void MousePressed(object sender, MouseButtonEventArgs e)
    {
        if (!recording || !AllowMouse) return;
        e.Handled = true;
        var key = e.ChangedButton switch
        {
            MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 4,
            MouseButton.XButton1 => 5, MouseButton.XButton2 => 6, _ => 0
        };
        if (key != 0) Finish(new SelectorShortcut(key, Keyboard.Modifiers));
    }

    private void WheelMoved(object sender, MouseWheelEventArgs e)
    {
        if (!recording || !AllowMouse || !AllowWheel) return;
        e.Handled = true;
        Finish(new SelectorShortcut(e.Delta > 0 ? SelectorShortcut.WheelUp : SelectorShortcut.WheelDown, Keyboard.Modifiers));
    }
}
