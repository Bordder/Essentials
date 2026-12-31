using System.Windows;
using Forms = System.Windows.Forms;

namespace Essentials.App;

public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action open, Action exit)
    {
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Essentials;component/Assets/essentials.ico")).Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Essentials", null, (_, _) => open());
        menu.Items.Add("Exit", null, (_, _) => exit());
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Essentials",
            ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    public bool Visible { get => _icon.Visible; set => _icon.Visible = value; }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
