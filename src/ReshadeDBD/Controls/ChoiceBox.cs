using System.Windows.Controls;
using System.Windows.Input;

namespace ReshadeDBD.Controls;

// A drop-down whose choice changes only through its open list, so a wheel or a key over it never changes what was saved.
public class ChoiceBox : ComboBox
{
    private object? opened;
    // Raised once the list has closed on a different choice, when a handler is free to list the choices again.
    public event Action? Chosen;

    // A derived control takes the shared drop-down style by naming it.
    public ChoiceBox() => SetResourceReference(StyleProperty, typeof(ComboBox));

    protected override void OnDropDownOpened(EventArgs e)
    {
        opened = SelectedItem;
        base.OnDropDownOpened(e);
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        base.OnDropDownClosed(e);
        if (!Equals(SelectedItem, opened)) Chosen?.Invoke();
    }

    // The wheel scrolls the page under a closed box.
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (IsDropDownOpen) base.OnMouseWheel(e);
    }

    // A key that would step through the choices opens the list.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsDropDownOpen || e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown))
        {
            base.OnKeyDown(e);
            return;
        }
        IsDropDownOpen = true;
        e.Handled = true;
    }

    // Typing a name opens the list on it.
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        if (e.Text.Length > 0 && !char.IsControl(e.Text[0])) IsDropDownOpen = true;
        base.OnTextInput(e);
    }
}
