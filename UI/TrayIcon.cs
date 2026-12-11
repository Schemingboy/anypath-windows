using System.Drawing;
using System.Windows.Forms;

namespace AnyPath.UI;

public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _icon;
    private DateTime _lastActivate = DateTime.MinValue;

    public TrayIcon(Action onActivate, Action? onPanel = null, Action? onSettings = null, Action? onQuit = null)
    {
        _icon = LoadIcon();
        _menu = new ContextMenuStrip();
        _menu.Items.Add("历史记录", null, (_, _) => onActivate());
        if (onPanel is not null) _menu.Items.Add("历史面板…", null, (_, _) => onPanel());
        if (onSettings is not null) _menu.Items.Add("设置…", null, (_, _) => onSettings());
        _menu.Items.Add(new ToolStripSeparator());
        if (onQuit is not null) _menu.Items.Add("退出 AnyPath", null, (_, _) => onQuit());

        _notifyIcon = new NotifyIcon { Icon = _icon, Text = "AnyPath", Visible = true, ContextMenuStrip = _menu };
        _notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || (DateTime.UtcNow - _lastActivate).TotalMilliseconds < 280) return;
            _lastActivate = DateTime.UtcNow;
            onActivate();
        };
    }

    public void UpdateTooltip(string hotkeyLabel, bool hotkeyActive)
    {
        var text = hotkeyActive ? $"AnyPath · {hotkeyLabel}" : "AnyPath · 快捷键未注册";
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    private static Icon LoadIcon()
    {
        try
        {
            var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/anypath.ico"));
            if (res?.Stream is not null) return new Icon(res.Stream);
        }
        catch { }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        try { _notifyIcon.Visible = false; _notifyIcon.Dispose(); } catch { }
        try { _menu.Dispose(); } catch { }
        try { _icon.Dispose(); } catch { }
    }
}
