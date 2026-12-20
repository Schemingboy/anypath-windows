using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AnyPath.UI;

public sealed class TrayIcon : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly NotifyIcon _notifyIcon;
    private readonly TrayMenu _menu;
    private readonly Icon _normalIcon;
    private readonly Icon _collectingIcon;
    private DateTime _lastActivate = DateTime.MinValue;

    public TrayIcon(Action onActivate, Action? onPanel = null, Action? onSettings = null, Action? onQuit = null, Action? onShelf = null, Action? visual = null)
    {
        _normalIcon = LoadIcon();
        _collectingIcon = App.Trial("badge") ? CreateCollectingIcon(_normalIcon) : _normalIcon;
        _menu = new TrayMenu(onActivate, onShelf, onPanel, onSettings, onQuit, visual);

        _notifyIcon = new NotifyIcon { Icon = _normalIcon, Text = "AnyPath", Visible = true, ContextMenuStrip = _menu };
        _notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || (DateTime.UtcNow - _lastActivate).TotalMilliseconds < 280) return;
            _lastActivate = DateTime.UtcNow;
            onActivate();
        };
    }

    public void UpdateTooltip(string hotkeyLabel, bool hotkeyActive, bool collecting = false, int shelfCount = 0,
        string? historyKey = null, string? shelfKey = null)
    {
        _menu.SetShortcuts(historyKey, shelfKey);
        _notifyIcon.Icon = collecting ? _collectingIcon : _normalIcon;
        var text = !hotkeyActive
            ? "AnyPath · 快捷键未注册"
            : collecting
                ? $"AnyPath · 收集栏中 ({shelfCount} 项) · {hotkeyLabel}"
                : $"AnyPath · {hotkeyLabel}";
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

    private static Icon CreateCollectingIcon(Icon baseIcon)
    {
        try
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawIcon(baseIcon, new Rectangle(0, 0, 32, 32));
                using var ring = new SolidBrush(System.Drawing.Color.FromArgb(255, 24, 24, 27));
                using var dot = new SolidBrush(System.Drawing.Color.FromArgb(255, 31, 138, 76));
                g.FillEllipse(ring, 17, 17, 15, 15);
                g.FillEllipse(dot, 19, 19, 11, 11);
            }
            var hIcon = bmp.GetHicon();
            try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
            finally { DestroyIcon(hIcon); }
        }
        catch { return (Icon)baseIcon.Clone(); }
    }

    public void Dispose()
    {
        try { _notifyIcon.Visible = false; _notifyIcon.Dispose(); } catch { }
        try { _menu.Dispose(); } catch { }
        try { _normalIcon.Dispose(); } catch { }
        try { if (_collectingIcon != _normalIcon) _collectingIcon.Dispose(); } catch { }
    }
}
