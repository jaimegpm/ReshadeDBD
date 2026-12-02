using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

// Small themed modal dialogs: a question to confirm and a single text field.
internal static class Dialog
{
    public static bool Confirm(Window owner, string title, string message, string action) =>
        Show(owner, title, new TextBlock { Text = message, Style = (Style)owner.FindResource("Body") }, action, null, true) == true;

    // Presents custom content with a main action and a way to leave it for later.
    public static bool Offer(Window owner, string title, UIElement content, string action, string later, double width) =>
        Show(owner, title, content, action, null, true, later, width) == true;

    public static void Alert(Window owner, string title, string message) =>
        Show(owner, title, new TextBlock { Text = message, Style = (Style)owner.FindResource("Body") }, "OK", null, false);

    public static bool? FinishUpdate(Window owner, string version)
    {
        var reopen = new CheckBox { Content = "Open ReshadeDBD after updating", IsChecked = true, Margin = new Thickness(0, 14, 0, 0) };
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = $"Close ReshadeDBD and install version {version}. Your packs and settings are saved.", Style = (Style)owner.FindResource("Body") });
        body.Children.Add(reopen);
        return Show(owner, "Install update", body, "Install", null, true) == true ? reopen.IsChecked : null;
    }

    public static string? Ask(Window owner, string title, string label, string initial, string action = "Rename", int maxLength = 100)
    {
        var field = new TextBox { Text = initial, MaxLength = maxLength, Margin = new Thickness(0, 8, 0, 0) };
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = label, Style = (Style)owner.FindResource("Secondary"), Foreground = (Brush)owner.FindResource("Muted") });
        body.Children.Add(field);
        return Show(owner, title, body, action, field, true) == true ? field.Text : null;
    }

    private static bool? Show(Window owner, string title, UIElement content, string action, TextBox? field, bool cancellable, string cancelLabel = "Cancel", double width = 420)
    {
        var scale = owner is MainWindow shell ? shell.Settings.Current.Zoom / 100d : 1;
        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            Width = width * scale,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SourceInitialized += (_, _) => WindowPlacement.Style(dialog);

        var heading = new TextBlock { Text = title, Style = (Style)owner.FindResource("Subtitle"), Margin = new Thickness(0, 0, 0, 12) };
        var main = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        main.Children.Add(heading);
        main.Children.Add(content);

        var cancel = new Button { Content = cancelLabel, IsCancel = true, Margin = new Thickness(0, 0, 8, 0), MinWidth = 96 };
        var accept = new Button { Content = action, IsDefault = true, Style = (Style)owner.FindResource("Primary"), MinWidth = 96 };
        accept.Click += (_, _) => dialog.DialogResult = true;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (cancellable) actions.Children.Add(cancel);
        else accept.IsCancel = true;
        actions.Children.Add(accept);
        var footer = new Border
        {
            Background = (Brush)owner.FindResource("Chrome"),
            BorderBrush = (Brush)owner.FindResource("Line"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 14, 24, 14),
            Child = actions
        };

        var layout = new DockPanel { LayoutTransform = new ScaleTransform(scale, scale) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(main);
        dialog.Content = layout;
        dialog.Loaded += (_, _) =>
        {
            if (field == null) { accept.Focus(); return; }
            field.Focus();
            field.SelectAll();
        };
        return dialog.ShowDialog();
    }
}
