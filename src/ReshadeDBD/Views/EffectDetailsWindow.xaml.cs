using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class EffectDetailsWindow : Window
{
    private readonly MainWindow shell;
    private readonly Pack pack;
    private readonly Preset? preset;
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
        Refresh();
    }

    private void Refresh()
    {
        var report = Report;
        Scope.Text = preset?.Name ?? pack.Name;
        Summary.Text = (preset == null ? "Pack" : "Preset") + "   /   " + report.Summary;
        var show = report.Missing.Length > 0;
        Export.Visibility = Missing.Visibility = MissingTitle.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Missing.Text = string.Join(Environment.NewLine, report.Missing);
        var notes = new List<string>();
        if (report.Unqualified.Length > 0) notes.Add("Techniques without filenames are resolved by ReShade: " + string.Join(", ", report.Unqualified));
        if (report.Unreadable.Length > 0) notes.Add("Could not read: " + string.Join(", ", report.Unreadable));
        Notes.Text = string.Join(Environment.NewLine, notes);
        Guidance.Text = show
            ? "Choose Prepare for setup, then select the saved file on the effects page of the official installer. " +
              "Setup may make it the current preset. For files outside its catalog, check with the preset author."
            : report.Checked
                ? "File presence is checked against ReShade's search paths. ReShade compiles effects when it renders."
                : "Choose the game under Installation or open the official ReShade setup.";
    }

    private void Prepare(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Save effect list for ReShade setup", FileName = "Missing effects.ini", Filter = "ReShade setup preset|*.ini" };
        if (dialog.ShowDialog(this) != true) return;
        shell.Guard(() =>
        {
            EffectAudit.WriteSetupPreset(dialog.FileName, Report);
            Guidance.Text = "Browse to this file on the effects page of the official setup. " +
                "After installation, select your usual preset and choose Check again here.";
        });
    }

    private void OpenSetup(object sender, RoutedEventArgs e) => shell.Guard(() => Process.Start(new ProcessStartInfo(ReShadeCompatibility.SetupPage) { UseShellExecute = true }));

    private async void Check(object sender, RoutedEventArgs e)
    {
        Recheck.IsEnabled = false;
        try { await shell.CheckGameAsync(); }
        finally { Recheck.IsEnabled = true; }
    }
}
