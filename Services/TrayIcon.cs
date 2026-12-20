using System.Drawing;
using System.Windows.Forms;

namespace RegionLightOverlay.Services;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly MainWindow _window;

    public TrayIcon(MainWindow window)
    {
        _window = window;

        var menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("打开面板");
        openItem.Click += (_, _) => _window.ShowPanel();

        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => _window.ExitFromTray();

        menu.Items.Add(openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Region Light - 区域亮度调节",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _window.ShowPanel();
            }
        };
        _notifyIcon.DoubleClick += (_, _) => _window.ShowPanel();
    }

    private static Icon LoadIcon()    {
        var resource = System.Windows.Application.GetResourceStream(new Uri("Assets/tray.ico", UriKind.Relative));
        if (resource != null)
        {
            using var stream = resource.Stream;
            return new Icon(stream, SystemInformation.SmallIconSize);
        }

        return SystemIcons.Application;
    }

    public void ShowCloseHint()
    {
        _notifyIcon.BalloonTipTitle = "Region Light 仍在后台运行";
        _notifyIcon.BalloonTipText = "点托盘图标可随时打开面板，右键菜单可以退出。";
        _notifyIcon.ShowBalloonTip(3000);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
