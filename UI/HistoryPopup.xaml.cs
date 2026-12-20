using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using AnyPath.Core;

namespace AnyPath.UI;

public sealed record HistoryRow(string Id, int Number, string Glyph, string Title, string Subtitle, string Time, string Text, string RealPath, List<string> FilePaths, string Source, bool Missing, bool CanReveal, string TooltipText)
    : System.ComponentModel.INotifyPropertyChanged
{
    public bool InShelf { get; private set; }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    internal void RefreshMarker()
    {
        bool marked = App.CurrentApp?.IsInShelf(Source, Text) == true;
        if (marked == InShelf) return;
        InShelf = marked;
        PropertyChanged?.Invoke(this, new(nameof(AddGlyph)));
        PropertyChanged?.Invoke(this, new(nameof(AddTip)));
    }

    public string AddGlyph => InShelf ? "\uE73E" : "\uE710";
    public string AddTip => InShelf ? "已在收集栏" : "加入收集栏 (Ctrl+Enter)";
    public Visibility MissingVisibility => Missing ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RevealVisibility => CanReveal ? Visibility.Visible : Visibility.Collapsed;
}

public partial class HistoryPopup : System.Windows.Controls.UserControl
{
    private readonly AppConfig _config;
    private readonly ShelfWindow _host;
    private List<EnrichedItem> _allItems = [];
    private long _loadedRevision = -1;
    private int _loadedLimit;
    private string _category = "all";
    private Point _dragStart;
    private HistoryRow? _pressedRow;
    private bool _dragging;
    internal bool IsDragging => _dragging;
    internal bool Editing => SearchBox.Text.Length > 0 || _category != "all";

    public HistoryPopup(AppConfig config, ShelfWindow host)
    {
        _config = config;
        _host = host;
        InitializeComponent();
        HotkeyText.Text = config.HotkeyLabel;
    }

    public void LoadItems()
    {
        long current = HistoryStore.Revision;
        var limit = Math.Max(_config.MaxVisibleHistory, _config.MaxHistory);
        if (_loadedRevision == current && _loadedLimit == limit) return;
        _allItems = HistoryStore.ListEnrichedItems(limit, "all", "");
        _loadedRevision = current;
        _loadedLimit = limit;
        ApplyFilter();
    }

    internal void RefreshMarkers()
    {
        if (HistoryList.ItemsSource is not List<HistoryRow> rows) return;
        foreach (var row in rows) row.RefreshMarker();
    }

    private void ApplyFilter()
    {
        UpdateCategoryPills();
        var q = SearchBox.Text.Trim();
        SearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var limit = Math.Max(_config.MaxVisibleHistory, _config.MaxHistory);
        var filtered = HistoryStore.FilterItems(_allItems, limit, _category, q);
        var rows = filtered.Select((it, idx) =>
        {
            var canReveal = it.RealPath.Length > 0 && (File.Exists(it.RealPath) || Directory.Exists(it.RealPath));
            var missing = it.Category != "web" && it.RealPath.Length > 0 && !it.Exists;
            var subtitle = it.Category switch
            {
                "web" => PathUtil.FirstNonEmpty(it.Subtitle, it.Domain, it.Url),
                "text" => PathUtil.FirstNonEmpty(it.Subtitle, it.Excerpt),
                _ => PathUtil.FirstNonEmpty(it.Subtitle, it.RealPath)
            };
            var tip = PathUtil.FirstNonEmpty(it.Url, it.RealPath, it.ShortPath);
            return new HistoryRow(
                it.Id, idx + 1, it.IsMedia ? "\uE768" : it.Category switch { "web" => "\uE774", "image" => "\uEB9F", "text" => "\uE8F2", _ => "\uE8A5" },
                PathUtil.Shorten(PathUtil.FirstNonEmpty(it.Title, it.Label), 46),
                PathUtil.Shorten(subtitle, 66),
                DateTime.TryParse(it.Timestamp, out var dt) ? (dt.Date == DateTime.Today ? dt.ToString("HH:mm") : dt.ToString("MM-dd HH:mm")) : it.Timestamp,
                it.ShortPath, it.RealPath,
                (it.OriginalPaths.Count > 0 ? it.OriginalPaths : it.CardPaths).Where(p => File.Exists(p) || Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                it.Source,
                missing, canReveal, tip
            );
        }).ToList();
        foreach (var row in rows) row.RefreshMarker();
        var previous = (HistoryList.SelectedItem as HistoryRow)?.Id;
        HistoryList.ItemsSource = rows;
        HistoryList.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = q.Length > 0 || _category != "all" ? "无匹配记录" : "暂无记录";
        if (rows.Count > 0) HistoryList.SelectedIndex = Math.Max(0, rows.FindIndex(r => r.Id == previous));
    }

    private void UpdateCategoryPills()
    {
        foreach (var btn in new[] { CatAll, CatFile, CatWeb, CatText, CatImage })
        {
            var active = string.Equals(btn.Tag as string, _category, StringComparison.OrdinalIgnoreCase);
            if (active) btn.SetResourceReference(BackgroundProperty, "SegActiveBrush");
            else btn.Background = System.Windows.Media.Brushes.Transparent;
            btn.SetResourceReference(ForegroundProperty, active ? "TextBrush" : "MutedBrush");
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void Category_Click(object s, RoutedEventArgs e)
    {
        if (s is System.Windows.Controls.Button { Tag: string cat }) { _category = cat; ApplyFilter(); SearchBox.Focus(); }
    }

    private void RevealClick(object s, RoutedEventArgs e)
    {
        if (s is FrameworkElement { DataContext: HistoryRow row }) RevealRow(row);
        e.Handled = true;
    }

    private void CopyRow(HistoryRow row)
    {
        bool preview = App.CurrentApp?.IsPreview == true;
        if (!preview && !ClipboardService.SetPlainText(row.Text))
        {
            App.Notify("复制失败", "剪贴板正被其他程序占用。", true);
            return;
        }
        App.Notify(preview ? "预览 · 未写入剪贴板" : "已复制", "");
    }

    private void RevealRow(HistoryRow row)
    {
        if (App.CurrentApp?.IsPreview == true) { App.Notify("预览不打开外部窗口", ""); return; }
        if (File.Exists(row.RealPath)) { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.RealPath}\"") { UseShellExecute = true }); }
        else if (Directory.Exists(row.RealPath)) { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{row.RealPath}\"") { UseShellExecute = true }); }
        else App.Notify("文件不存在", row.Title, true);
    }

    private void SearchBox_TextChanged(object s, System.Windows.Controls.TextChangedEventArgs e) => ApplyFilter();

    private void Header_MouseLeftButtonDown(object s, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        _dragging = true;
        try { Window.GetWindow(this)?.DragMove(); }
        catch { }
        finally { _dragging = false; }
    }

    private void Window_PreviewKeyDown(object s, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var count = HistoryList.Items.Count;
        if (key == Key.Escape) { if (!e.IsRepeat) _host.Escape(); e.Handled = true; return; }
        if (key is Key.Down or Key.Up && count > 0) { HistoryList.SelectedIndex = (HistoryList.SelectedIndex + (key == Key.Down ? 1 : count - 1)) % count; HistoryList.ScrollIntoView(HistoryList.SelectedItem); e.Handled = true; return; }
        if (key == Key.Enter && HistoryList.SelectedItem is HistoryRow sel)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control) AddRow(sel);
            else CopyRow(sel);
            e.Handled = true;
            return;
        }
        if (key == Key.O && Keyboard.Modifiers == ModifierKeys.Control && HistoryList.SelectedItem is HistoryRow rev) { RevealRow(rev); e.Handled = true; return; }
        if (key == Key.Delete && SearchBox.Text.Length == 0 && HistoryList.SelectedItem is HistoryRow del)
        { if (HistoryStore.DeleteRecordById(del.Id)) LoadItems(); e.Handled = true; return; }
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
        if (App.Trial("blur") && !_host.HasFocusInGroup && _host.IsQuick) _host.Dismiss(false);
    }

    private void Row_MouseLeftButtonUp(object s, MouseButtonEventArgs e)
    {
        if (_dragging) { _dragging = false; e.Handled = true; return; }
        if (s is FrameworkElement { Tag: HistoryRow row }) { CopyRow(row); e.Handled = true; }
        _pressedRow = null;
    }

    private void AddRow(HistoryRow row)
    {
        var item = _allItems.FirstOrDefault(x => x.Id == row.Id);
        if (item == null) return;
        App.CurrentApp?.AddMaterial(item.Source, item.ShortPath, item.Title, activateShelf: true);
        SearchBox.Focus();
    }
    private void AddClick(object s, RoutedEventArgs e)
    {
        if (s is FrameworkElement { DataContext: HistoryRow row }) AddRow(row);
        e.Handled = true;
    }
    private void CloseClick(object s, RoutedEventArgs e) => _host.CloseHistory();
    private void ShelfClick(object s, RoutedEventArgs e)
    {
        if (_host.IsQuick) _host.Expand();
        else _host.CloseHistory();
    }
    private void OpenPanel_Click(object s, RoutedEventArgs e) => App.CurrentApp?.OpenHistoryPanel();
    private void OpenSettings_Click(object s, RoutedEventArgs e) => App.CurrentApp?.ShowSettings();
    private void OpenCaptures_Click(object s, RoutedEventArgs e) => App.CurrentApp?.OpenCapturesFolder();
    private void Quit_Click(object s, RoutedEventArgs e) => App.CurrentApp?.Quit();
}
