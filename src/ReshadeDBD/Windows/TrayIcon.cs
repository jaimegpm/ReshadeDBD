using System.Drawing;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace ReshadeDBD.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.ContextMenuStrip menu;
    private readonly Forms.NotifyIcon icon;

    public TrayIcon(Action show, Action selector, Action settings, Action exit)
    {
        menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Renderer = new Forms.ToolStripProfessionalRenderer(new Palette()) { RoundedEdges = false },
            BackColor = ColorOf("Pane"),
            ForeColor = ColorOf("Ink"),
            Padding = new Forms.Padding(4),
            Font = new Font("Segoe UI", 10)
        };
        Add("Open library", show);
        Add("Quick selector", selector);
        Add("Settings", settings);
        Add("Exit", exit);
        icon = new Forms.NotifyIcon { Icon = SystemIcons.Application, Text = "ReshadeDBD", ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) show(); };
    }

    public void Notify(string message) => icon.ShowBalloonTip(4500, "ReshadeDBD", message, Forms.ToolTipIcon.Info);

    private void Add(string name, Action action)
    {
        var item = new Forms.ToolStripMenuItem(name) { Padding = new Forms.Padding(10, 6, 14, 6), ForeColor = ColorOf("Ink"), BackColor = ColorOf("Pane") };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }
    private static System.Drawing.Color ColorOf(string token)
    {
        var c = ((SolidColorBrush)System.Windows.Application.Current.FindResource(token)).Color;
        return System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
    }
    private sealed class Palette : Forms.ProfessionalColorTable
    {
        public override System.Drawing.Color ToolStripDropDownBackground => ColorOf("Pane");
        public override System.Drawing.Color MenuItemSelected => ColorOf("Raised");
        public override System.Drawing.Color MenuItemBorder => ColorOf("Raised");
        public override System.Drawing.Color MenuBorder => ColorOf("Raised");
    }
    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Font.Dispose();
        menu.Dispose();
    }
}
