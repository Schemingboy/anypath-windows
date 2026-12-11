using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.UI;

public sealed record HistoryRow(string Id, int Number, string Glyph, string Title, string Subtitle, string Time, string Text, string RealPath, List<string> FilePaths);

public partial class HistoryPopup : Window
{
    private readonly AppConfig _config;
    private List<EnrichedItem> _allItems = [];
    private Point _dragStart;
    private HistoryRow? _pressedRow;
    private bool _dragging, _closing;

    public HistoryPopup(AppConfig config)
    {
        _config = config;
        InitializeComponent();
        HotkeyText.Text = config.HotkeyLabel;
        Deactivated += (_, _) => { if (!_dragging && !_closing) Close(); };
        Theme.Changed += OnThemeChanged;
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
    }

    private void OnThemeChanged(object? s, EventArgs e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);

    public void ShowNear(RECT? iconRect = null)
    {
        _allItems = HistoryStore.ListEnrichedItems(Math.Max(_config.MaxVisibleHistory, _config.MaxHistory), "all", "");
        ApplyFilter();
        if (!IsVisible) Show();
        UpdateLayout();
        Position(iconRect);
        Activate();
        SearchBox.Focus();
        Opacity = 0; var targetTop = Top; Top = targetTop + 8;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(110)));
        BeginAnimation(TopProperty, new DoubleAnimation(targetTop, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void ApplyFilter()
    {
        var q = SearchBox.Text.Trim();
        SearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var filtered = q.Length == 0 ? _allItems.Take(_config.MaxVisibleHistory).ToList() : HistoryStore.FilterItems(_allItems, _config.MaxVisibleHistory, "all", q);
        var rows = filtered.Select((it, idx) => new HistoryRow(
            it.Id, idx + 1, it.IsMedia ? "\uE768" : it.Category switch { "web" => "\uE774", "image" => "\uEB9F", _ => "\uE8A5" },
            PathUtil.Shorten(PathUtil.FirstNonEmpty(it.Title, it.Label), 46),
            PathUtil.Shorten(PathUtil.FirstNonEmpty(it.Subtitle, it.ShortPath), 70),
            DateTime.TryParse(it.Timestamp, out var dt) ? (dt.Date == DateTime.Today ? dt.ToString("HH:mm") : dt.ToString("MM-dd HH:mm")) : it.Timestamp,
            it.ShortPath, it.RealPath,
            (it.OriginalPaths.Count > 0 ? it.OriginalPaths : it.CardPaths).Where(p => File.Exists(p) || Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        )).ToList();
        HistoryList.ItemsSource = rows;
        HistoryList.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = q.Length > 0 ? "无匹配记录" : "暂无记录";
        StatusText.Text = rows.Count == 0 ? "按一次快捷键开始" : $"{rows.Count} 条记录 · 单击/Enter 复制 · 拖出文件";
        if (rows.Count > 0) HistoryList.SelectedIndex = 0;
    }

    private void Position(RECT? iconRect)
    {
        var anchor = iconRect is { Width: > 0, Height: > 0 } r ? new POINT(r.Right, r.Bottom) : (NativeMethods.GetCursorPos(out var c) ? c : new POINT());
        var (area, scale) = NativeMethods.GetMonitorWorkAreaDip(anchor);
        var left = iconRect is { Width: > 0 } ? anchor.X / scale - Width : area.Right - Width - 12;
        var top = iconRect is { Height: > 0 } ? anchor.Y / scale - ActualHeight - 8 : area.Bottom - ActualHeight - 12;
        Left = Math.Clamp(left, area.Left + 8, Math.Max(area.Left + 8, area.Right - Width - 8));
        Top = Math.Clamp(top, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - ActualHeight - 8));
    }

    private void CopyRow(HistoryRow row) { if (ClipboardService.SetPlainText(row.Text)) { App.Notify("已复制", row.Title); Close(); } else App.Notify("复制失败", "剪贴板正被其他程序占用。", true); }

    private void RevealRow(HistoryRow row)
    {
        if (File.Exists(row.RealPath)) { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.RealPath}\"") { UseShellExecute = true }); Close(); }
        else if (Directory.Exists(row.RealPath)) { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{row.RealPath}\"") { UseShellExecute = true }); Close(); }
        else App.Notify("文件不存在", row.Title, true);
    }

    private void SearchBox_TextChanged(object s, System.Windows.Controls.TextChangedEventArgs e) => ApplyFilter();

    private void Window_PreviewKeyDown(object s, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var count = HistoryList.Items.Count;
        if (key == Key.Escape) { if (SearchBox.Text.Length > 0) SearchBox.Clear(); else Close(); e.Handled = true; return; }
        if (key is Key.Down or Key.Up && count > 0) { HistoryList.SelectedIndex = (HistoryList.SelectedIndex + (key == Key.Down ? 1 : count - 1)) % count; HistoryList.ScrollIntoView(HistoryList.SelectedItem); e.Handled = true; return; }
        if (key == Key.Enter && HistoryList.SelectedItem is HistoryRow sel) { CopyRow(sel); e.Handled = true; return; }
        if (key == Key.O && Keyboard.Modifiers == ModifierKeys.Control && HistoryList.SelectedItem is HistoryRow rev) { RevealRow(rev); e.Handled = true; return; }
        if (key == Key.Delete && SearchBox.Text.Length == 0 && HistoryList.SelectedItem is HistoryRow del)
        { if (HistoryStore.DeleteRecordById(del.Id)) { _allItems.RemoveAll(i => i.Id == del.Id); ApplyFilter(); } e.Handled = true; return; }
        var digit = key is >= Key.D1 and <= Key.D9 ? key - Key.D1 : (key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad1 : -1);
        if (digit >= 0 && digit < count && (Keyboard.Modifiers == ModifierKeys.Alt || (Keyboard.Modifiers == ModifierKeys.None && SearchBox.Text.Length == 0)))
        { CopyRow((HistoryRow)HistoryList.Items[digit]); e.Handled = true; }
    }

    private void Row_MouseLeftButtonDown(object s, MouseButtonEventArgs e)
    {
        if (s is not FrameworkElement { Tag: HistoryRow row }) return;
        _pressedRow = row; _dragging = false; _dragStart = e.GetPosition(this); HistoryList.SelectedItem = row; e.Handled = true;
    }

    private void Row_MouseMove(object s, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressedRow is null || _dragging) return;
        var pt = e.GetPosition(this);
        if (Math.Abs(pt.X - _dragStart.X) < 6 && Math.Abs(pt.Y - _dragStart.Y) < 6) return;
        _dragging = true;
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, _pressedRow.Text);
        if (_pressedRow.FilePaths.Count > 0) data.SetData(DataFormats.FileDrop, _pressedRow.FilePaths.ToArray());
        try { DragDrop.DoDragDrop((DependencyObject)s, data, DragDropEffects.Copy); }
        finally { _dragging = false; _pressedRow = null; }
        if (!IsActive && !_closing) Close();
    }

    private void Row_MouseLeftButtonUp(object s, MouseButtonEventArgs e)
    {
        if (_dragging) { _dragging = false; e.Handled = true; return; }
        if (s is FrameworkElement { Tag: HistoryRow row }) { CopyRow(row); e.Handled = true; }
        _pressedRow = null;
    }

    private void OpenPanel_Click(object s, RoutedEventArgs e) { Close(); App.CurrentApp?.OpenHistoryPanel(); }
    private void OpenSettings_Click(object s, RoutedEventArgs e) { Close(); App.CurrentApp?.ShowSettings(); }
    private void OpenCaptures_Click(object s, RoutedEventArgs e) { Close(); App.CurrentApp?.OpenCapturesFolder(); }
    private void Quit_Click(object s, RoutedEventArgs e) { Close(); App.CurrentApp?.Quit(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; Theme.Changed -= OnThemeChanged; base.OnClosing(e); }
}
