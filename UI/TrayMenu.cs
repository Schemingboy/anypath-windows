using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using AnyPath.Interop;
using Ink = System.Drawing.Color;

namespace AnyPath.UI;

internal sealed class TrayMenu : ContextMenuStrip
{
    private readonly ToolStripMenuItem _history;
    private readonly ToolStripMenuItem? _shelf;
    private readonly Font _label = new("Microsoft YaHei UI", 10f);
    private readonly Font _hint = new("Segoe UI", 9.5f);
    private readonly Font _icons = new(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        ? "Segoe Fluent Icons" : "Segoe MDL2 Assets", 12f);

    public TrayMenu(Action history, Action? shelf, Action? panel, Action? settings, Action? quit, Action? visual = null)
    {
        ShowImageMargin = false;
        Font = _label;
        Renderer = new MenuRenderer(this);
        _history = Add("历史记录", "\uE81C", history);
        if (shelf != null) _shelf = Add("收集栏", "\uE8B7", shelf);
        if (panel != null) Add("历史面板", "\uE774", panel);
        if (visual != null) Add("图文试用 · 10 分钟", "\uE91B", visual);
        if (settings != null) Add("设置", "\uE713", settings);
        if (quit != null)
        {
            Items.Add(new ToolStripSeparator());
            Add("退出 AnyPath", "\uE7E8", quit);
        }
        Theme.Changed += OnThemeChanged;
        ApplyMetrics();
    }

    private ToolStripMenuItem Add(string label, string glyph, Action action)
    {
        var item = new ToolStripMenuItem(label, null, (_, _) => action()) { Tag = glyph };
        Items.Add(item);
        return item;
    }

    public void SetShortcuts(string? history, string? shelf)
    {
        if (_history.ShortcutKeyDisplayString == (history ?? "") &&
            (_shelf == null || _shelf.ShortcutKeyDisplayString == (shelf ?? ""))) return;
        _history.ShortcutKeyDisplayString = history ?? "";
        if (_shelf != null) _shelf.ShortcutKeyDisplayString = shelf ?? "";
        ApplyMetrics();
    }

    private int Px(int value) => LogicalToDeviceUnits(value);

    private void ApplyMetrics()
    {
        var longest = Items.OfType<ToolStripMenuItem>().Max(item =>
            TextRenderer.MeasureText(item.Text, Font).Width +
            TextRenderer.MeasureText(item.ShortcutKeyDisplayString, _hint).Width);
        int width = Math.Max(Px(220), longest + Px(84));
        int rowHeight = Math.Max(Px(32), Font.Height + Px(10));
        SuspendLayout();
        // WinForms measures the popup and each clickable row separately.
        MinimumSize = new System.Drawing.Size(width, 0);
        foreach (ToolStripItem item in Items)
        {
            item.AutoSize = false;
            item.Size = new System.Drawing.Size(width, item is ToolStripSeparator ? Px(9) : rowHeight);
            item.Margin = new Padding(0, item == _history ? Px(4) : 0, 0, item == Items[Items.Count - 1] ? Px(4) : 0);
        }
        ResumeLayout();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyMetrics();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.ApplyWindowChrome(Handle);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsHandleCreated) return;
        NativeMethods.ApplyWindowChrome(Handle);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Changed -= OnThemeChanged;
            _icons.Dispose();
            _hint.Dispose();
            _label.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class MenuRenderer(TrayMenu menu) : ToolStripRenderer
    {
        private const TextFormatFlags TextFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

        private static Ink Tone(string key, Ink contrast)
        {
            if (SystemInformation.HighContrast) return contrast;
            if (Application.Current?.TryFindResource(key) is not System.Windows.Media.SolidColorBrush brush) return contrast;
            var c = brush.Color;
            return Ink.FromArgb(c.R, c.G, c.B);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) =>
            e.Graphics.Clear(Tone("SurfaceBrush", SystemColors.Menu));

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Tone("BorderBrush", SystemColors.WindowFrame));
            e.Graphics.DrawRectangle(pen, 0, 0, menu.Width - 1, menu.Height - 1);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Tone("BorderBrush", SystemColors.MenuText));
            int y = e.Item.Height / 2, inset = menu.Px(14);
            e.Graphics.DrawLine(pen, inset, y, e.Item.Width - inset, y);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            int x = menu.Px(6), d = menu.Px(12), w = e.Item.Width - x, h = e.Item.Height - 1;
            using var path = new GraphicsPath();
            path.AddArc(x, 1, d, d, 180, 90);
            path.AddArc(w - d, 1, d, d, 270, 90);
            path.AddArc(w - d, h - d, d, d, 0, 90);
            path.AddArc(x, h - d, d, d, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(Tone("AccentFillBrush", SystemColors.Highlight));
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(fill, path);
            e.Graphics.Restore(state);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var item = e.Item;
            int h = item.Height, x = menu.Px(41), end = item.Width - menu.Px(16);
            var text = item.Selected ? (SystemInformation.HighContrast ? SystemColors.HighlightText : Ink.White)
                : Tone("TextBrush", SystemColors.MenuText);
            var secondary = item.Selected ? text : Tone("MutedBrush", SystemColors.MenuText);
            if (e.TextFormat.HasFlag(TextFormatFlags.Right))
            {
                TextRenderer.DrawText(e.Graphics, e.Text, menu._hint, new Rectangle(x, 0, end - x, h),
                    secondary, TextFlags | TextFormatFlags.Right);
                return;
            }
            TextRenderer.DrawText(e.Graphics, item.Tag as string, menu._icons, new Rectangle(menu.Px(11), 0, menu.Px(24), h),
                secondary, TextFlags | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics, e.Text, menu.Font, new Rectangle(x, 0, end - x, h), text, TextFlags);
        }
    }
}
