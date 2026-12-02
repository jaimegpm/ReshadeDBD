using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class UpdateButton : Button
{
    public UpdateButton() => InitializeComponent();

    private async void UpdateClick(object sender, RoutedEventArgs e)
    {
        // A pointer click leaves no focus here, so the keyboard ring cannot come back when the window is activated again.
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice)
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(this), null);
            Keyboard.ClearFocus();
        }
        // The button rests while a card waits for an answer.
        if (Window.GetWindow(this) is MainWindow { Modal.IsOpen: false } shell) await shell.HandleUpdateAsync();
    }

    private void StateChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is UpdateState { HasDownload: true } && e.OldValue is not UpdateState { HasDownload: true }) Nudge();
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && Glyph?.DataContext is UpdateState { HasDownload: true }) Nudge();
    }

    private void Nudge()
    {
        if (!IsVisible || !SystemParameters.ClientAreaAnimation || Glyph?.RenderTransform is not TranslateTransform offset) return;
        var motion = new DoubleAnimation(0, 2, TimeSpan.FromMilliseconds(180)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2), FillBehavior = FillBehavior.Stop };
        offset.BeginAnimation(TranslateTransform.YProperty, motion);
    }
}
