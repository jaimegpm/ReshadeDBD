using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using ReshadeDBD.Controls;

namespace ReshadeDBD.Windows;

// The notification area icon and its themed menu. Windows owns the icon, so it costs nothing while idle.
internal sealed class TrayIcon : IDisposable
{
    private readonly TaskbarIcon icon;
    private readonly MenuItem selectorItem;

    public TrayIcon(Action show, Action selector, Func<string> shortcut, Action exit)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Open app", "IconWindow", show));
        selectorItem = Item("Quick selector", "IconSearch", selector);
        menu.Items.Add(selectorItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Exit", "IconExit", exit));
        menu.Opened += (_, _) => selectorItem.InputGestureText = shortcut();
        icon = new TaskbarIcon
        {
            ToolTipText = "ReshadeDBD",
            IconSource = new BitmapImage(new Uri("pack://application:,,,/ReshadeDBD;component/Theme/Brand/ReshadeDBD.ico")),
            ContextMenu = menu,
            MenuActivation = PopupActivationMode.RightClick,
            NoLeftClickDelay = true
        };
        icon.TrayLeftMouseUp += (_, _) => show();
        // Efficiency mode would slow the selector that opens over the game, so it stays off.
        icon.ForceCreate(enablesEfficiencyMode: false);
    }

    public void Notify(string message) => icon.ShowNotification("ReshadeDBD", message, NotificationIcon.Info);

    private static MenuItem Item(string header, string glyph, Action action)
    {
        var item = new MenuItem { Header = header };
        Ui.SetIcon(item, (Geometry)Application.Current.FindResource(glyph));
        item.Click += (_, _) => action();
        return item;
    }

    public void Dispose() => icon.Dispose();
}
