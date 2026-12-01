using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ReshadeDBD.Integration;
using ReshadeDBD.Integration.Effects;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class EffectDetailsWindow : Window
{
    private readonly MainWindow shell;
    private readonly Pack pack;
    private readonly Preset? preset;
    private CancellationTokenSource? operation;
    private EffectInstallResult? result;
    private bool closeRequested;
    private EffectReport Report => preset == null ? shell.Audit.ForPack(pack.Id) : shell.Audit.For(preset);

    public EffectDetailsWindow(MainWindow shell, Pack pack, Preset? preset)
    {
        this.shell = shell;
        this.pack = pack;
        this.preset = preset;
        Owner = shell;
        InitializeComponent();
        var zoom = shell.Settings.Current.Zoom / 100d;
        Layout.LayoutTransform = new ScaleTransform(zoom, zoom);
        var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(shell).Handle);
        var dpi = WindowPlacement.Scale(screen);
        Width = Math.Min(Width * zoom, screen.WorkingArea.Width / dpi);
        Height = Math.Min(Height * zoom, screen.WorkingArea.Height / dpi);
        SourceInitialized += (_, _) => WindowPlacement.Style(this);
        shell.AuditUpdated += Refresh;
        Closed += (_, _) => shell.AuditUpdated -= Refresh;
        Scope.Text = preset?.Name ?? pack.Name;
        Refresh();
        if (CanInstall) Loaded += async (_, _) => await InstallAsync();
    }

    private bool CanInstall => Report.Missing.Length > 0 && shell.Game?.Configured == true;

    private void Refresh()
    {
        var report = Report;
        Summary.Text = (preset == null ? "Pack" : "Preset") + "   /   " + report.Summary;
        var missing = report.Missing;
        Missing.Visibility = MissingTitle.Visibility = missing.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Missing.Text = string.Join(Environment.NewLine, missing);
        var outside = result != null && missing.Length > 0 && missing.All(n => result.Unlisted.Contains(n, StringComparer.OrdinalIgnoreCase));
        MissingTitle.Text = outside ? "Outside the ReShade catalog" : "Missing effect files";
        var notes = new List<string>();
        if (result != null)
        {
            if (!outside && result.Unlisted.Length > 0) notes.Add("Outside the catalog: " + string.Join(", ", result.Unlisted));
            if (result.Ambiguous.Length > 0) notes.Add("Several packages use this filename. Check the preset author's package: " + string.Join(", ", result.Ambiguous));
            if (result.Unavailable.Length > 0) notes.Add("The publisher's current package did not provide: " + string.Join(", ", result.Unavailable));
            if (result.Installed > 0) notes.Add("If the game was already open, use Reload in the ReShade menu to pick up the new files.");
        }
        if (report.Unqualified.Length > 0) notes.Add("ReShade resolves these techniques by name: " + string.Join(", ", report.Unqualified));
        if (report.Unreadable.Length > 0) notes.Add("Could not read: " + string.Join(", ", report.Unreadable));
        Notes.Text = string.Join(Environment.NewLine, notes);
        Guidance.Text = outside ? "You can keep using the installed effects. For these exact files, check with the preset author."
            : missing.Length > 0 ? "Presets can use the installed effects immediately."
            : report.Checked ? "ReShade compiles these files when you apply or preview a preset." : "Choose the game and check ReShade under Installation.";
        Recheck.Content = outside ? "Check catalog again" : CanInstall ? "Install missing effects" : "Check again";
    }

    private async Task InstallAsync()
    {
        if (operation != null || shell.Game is not { Configured: true } game) return;
        var missing = Report.Missing;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        Recheck.IsEnabled = false;
        CloseButton.Content = "Cancel";
        result = null;
        Status.Text = "Checking effect files...";
        var progress = new Progress<string>(text => { if (operation == cancellation) Status.Text = text; });
        try
        {
            result = await Task.Run(() => EffectInstaller.Official.InstallAsync(game, shell.Settings.Root, missing, progress, cancellation.Token));
            await shell.CheckGameAsync();
            Status.Text = result.Installed > 0
                ? $"{result.Installed} missing effect {(result.Installed == 1 ? "file" : "files")} installed."
                : result.Unlisted.Length + result.Ambiguous.Length + result.Unavailable.Length > 0
                    ? "No matching files were available to install." : "The effect files are already installed.";
        }
        catch (OperationCanceledException) { Status.Text = cancellation.IsCancellationRequested ? "Installation canceled." : "The download timed out. Try again."; }
        catch (HttpRequestException ex) { Status.Text = "Could not download from ReShade or the package publisher. " + ex.Message; }
        catch (UnauthorizedAccessException) { Status.Text = "Windows denied access. Check write access to the ReShade configuration and your app data, then try again."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            operation = null;
            CloseButton.Content = "Close";
            Recheck.IsEnabled = true;
            Refresh();
            if (closeRequested) Close();
        }
    }

    private async void Check(object sender, RoutedEventArgs e)
    {
        if (CanInstall) await InstallAsync();
        else await shell.CheckGameAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (operation != null)
        {
            e.Cancel = true;
            closeRequested = true;
            operation.Cancel();
        }
        base.OnClosing(e);
    }
}
