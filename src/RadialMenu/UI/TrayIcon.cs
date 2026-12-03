using RadialMenu.Interop;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace RadialMenu.UI;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ToolStripMenuItem pauseItem;
    private readonly Forms.ToolStripMenuItem autostartItem;
    private readonly Drawing.Icon normalIcon;
    private readonly Drawing.Icon pausedIcon;

    public TrayIcon(Action openSettings, Action togglePause, Action toggleAutostart, Action exit)
    {
        normalIcon = CreateIcon(Drawing.Color.FromArgb(58, 134, 255));
        pausedIcon = CreateIcon(Drawing.Color.FromArgb(140, 140, 140));

        var menu = new Forms.ContextMenuStrip();
        var settingsItem = new Forms.ToolStripMenuItem("Настройки", null, (_, _) => openSettings());
        settingsItem.Font = new Drawing.Font(settingsItem.Font, Drawing.FontStyle.Bold);
        pauseItem = new Forms.ToolStripMenuItem("Пауза", null, (_, _) => togglePause());
        autostartItem = new Forms.ToolStripMenuItem("Автозапуск", null, (_, _) => toggleAutostart());
        menu.Items.Add(settingsItem);
        menu.Items.Add(pauseItem);
        menu.Items.Add(autostartItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Выход", null, (_, _) => exit()));

        icon = new Forms.NotifyIcon
        {
            Icon = normalIcon,
            Text = "RadialMenu",
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.DoubleClick += (_, _) => openSettings();
    }

    public void SetPaused(bool paused)
    {
        pauseItem.Checked = paused;
        icon.Icon = paused ? pausedIcon : normalIcon;
        icon.Text = paused ? "RadialMenu — пауза" : "RadialMenu";
    }

    public void SetAutostart(bool enabled) => autostartItem.Checked = enabled;

    public void ShowError(string message) => icon.ShowBalloonTip(5000, "RadialMenu", Trim(message), Forms.ToolTipIcon.Error);

    public void ShowInfo(string message) => icon.ShowBalloonTip(5000, "RadialMenu", Trim(message), Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        normalIcon.Dispose();
        pausedIcon.Dispose();
    }

    // Текст балуна ограничен ~255 символами
    private static string Trim(string s) => s.Length > 250 ? s[..247] + "..." : s;

    private static Drawing.Icon CreateIcon(Drawing.Color color)
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            using var pen = new Drawing.Pen(color, 5);
            g.DrawEllipse(pen, 4, 4, 24, 24);
            using var gap = new Drawing.Pen(Drawing.Color.Transparent, 2.5f);
            g.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawLine(gap, 16, 0, 16, 10);
            g.DrawLine(gap, 16, 22, 16, 32);
            g.DrawLine(gap, 0, 16, 10, 16);
            g.DrawLine(gap, 22, 16, 32, 16);
            g.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceOver;
            using var brush = new Drawing.SolidBrush(color);
            g.FillEllipse(brush, 13, 13, 6, 6);
        }
        var h = bmp.GetHicon();
        try
        {
            using var tmp = Drawing.Icon.FromHandle(h);
            return (Drawing.Icon)tmp.Clone();
        }
        finally
        {
            Native.DestroyIcon(h);
        }
    }
}
