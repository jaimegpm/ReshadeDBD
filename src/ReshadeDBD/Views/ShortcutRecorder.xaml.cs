using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReshadeDBD.Controls;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Views;

// Shows a shortcut as keys. A click records a new one from the next key combination, or middle click when allowed.
public partial class ShortcutRecorder : UserControl
{
    private bool recording;
    public bool AllowMouse { get; set; } = true;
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
            Record.ToolTip = AllowMouse ? "Click, then press a key combination or middle click" : "Click, then press a key combination";
            ClearButton.ToolTip = "Remove the " + Subject;
        };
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
        Record.Content = new TextBlock { Text = "Press a shortcut", Foreground = (Brush)FindResource("AccentText"), FontWeight = FontWeights.SemiBold };
        Record.BorderBrush = (Brush)FindResource("Accent");
        RecordingStarted?.Invoke();
        Record.Focus();
    }

    private void Finish(SelectorShortcut? shortcut)
    {
        if (!recording) return;
        recording = false;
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

    private void MousePressed(object sender, MouseButtonEventArgs e)
    {
        if (!recording || !AllowMouse || e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        Finish(new SelectorShortcut(4, Keyboard.Modifiers));
    }
}
