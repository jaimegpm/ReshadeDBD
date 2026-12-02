using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

// The cards the app asks with: a confirmation, a single text field and the update offers.
internal static class Dialog
{
    private const string Later = "Later";

    public static Task<bool> ConfirmAsync(MainWindow shell, string title, string message, string action) =>
        shell.Modal.ShowAsync(new(title, Text(shell, message), action));

    // Presents custom content with a main action and a way to leave it for later.
    public static Task<bool> OfferAsync(MainWindow shell, string title, UIElement content, string action, double width) =>
        shell.Modal.ShowAsync(new(title, content, action, Later) { Width = width });

    public static async Task<string?> AskAsync(MainWindow shell, string title, string label, string initial, string action = "Rename", int maxLength = 100)
    {
        var field = new TextBox { Text = initial, MaxLength = maxLength, Margin = new Thickness(0, 8, 0, 0) };
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = label, Style = (Style)shell.FindResource("Secondary"), Foreground = (Brush)shell.FindResource("Muted") });
        body.Children.Add(field);
        return await shell.Modal.ShowAsync(new(title, body, action) { Focus = field }) ? field.Text : null;
    }

    public static Task<bool> OfferUpdateAsync(MainWindow shell, string version) =>
        shell.Modal.ShowAsync(new("ReshadeDBD " + version, Text(shell, "A new version is ready to download. Your packs and settings stay as they are."), "Update", Later)
        {
            Eyebrow = "UPDATE AVAILABLE",
            Icon = (Geometry)shell.FindResource("IconDownload"),
            Unprompted = true,
            StillWanted = () => shell.Updates.State is { Phase: UpdatePhase.Available } state && state.Version == version
        });

    // Returns whether to open the app again after installing, or null when the user leaves it for later.
    public static async Task<bool?> FinishUpdateAsync(MainWindow shell, string version)
    {
        var reopen = new CheckBox { Content = "Open ReshadeDBD after updating", IsChecked = true, Style = (Style)shell.FindResource("Check"), Margin = new Thickness(0, 16, 0, 0) };
        var body = new StackPanel();
        body.Children.Add(Text(shell, "ReshadeDBD closes for a moment to install it. Your packs and settings stay as they are."));
        body.Children.Add(reopen);
        var card = new ModalCard("ReshadeDBD " + version, body, "Install", Later) { Eyebrow = "READY TO INSTALL", Unprompted = true };
        return await shell.Modal.ShowAsync(card) ? reopen.IsChecked : null;
    }

    private static TextBlock Text(MainWindow shell, string message) => new() { Text = message, Style = (Style)shell.FindResource("Body") };
}
