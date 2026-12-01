using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

internal static class InputDialog
{
    public static string? Ask(Window owner, string title, string label, string initial, string action = "Rename", int maxLength = 100)
    {
        var scale = owner is MainWindow main ? main.Settings.Current.Zoom / 100d : 1;
        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            Width = 370 * scale,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SourceInitialized += (_, _) => WindowPlacement.Style(dialog);
        var panel = new StackPanel { Margin = new Thickness(20), LayoutTransform = new ScaleTransform(scale, scale) };
        var field = new TextBox { Text = initial, MaxLength = maxLength, Margin = new Thickness(0, 8, 0, 16) };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(field);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var apply = new Button { Content = action, IsDefault = true, Style = (Style)owner.FindResource("Primary") };
        apply.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(cancel);
        actions.Children.Add(apply);
        panel.Children.Add(actions);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
        return dialog.ShowDialog() == true ? field.Text : null;
    }
}
