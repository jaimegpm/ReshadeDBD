using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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
        // The entry rests while a card waits for an answer.
        if (Window.GetWindow(this) is MainWindow { Modal.IsOpen: false } shell) await shell.HandleUpdateAsync();
    }
}
