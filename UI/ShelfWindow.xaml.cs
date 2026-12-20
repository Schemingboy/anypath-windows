using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.UI;

public partial class ShelfWindow : Window
{
    private readonly ContextShelf _shelf;
    private readonly AppConfig _config;
    private readonly System.Windows.Threading.DispatcherTimer _clearTimer;
    private bool _clearArmed;
    public ShelfWindow(ContextShelf shelf, AppConfig config, bool historyOnly = false)
    {
        InitializeComponent();
        _shelf = shelf;
        _config = config;
        _clearTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _clearTimer.Tick += (_, _) => DisarmClear();
        InitializeWorkspace(historyOnly);
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) => { _clearTimer.Stop(); Theme.Changed -= OnThemeChanged; _shelf.Active = false; App.CurrentApp?.RefreshTrayStatus(); };
        Activated += (_, _) => { if (!IsQuick) Refresh(); };
        Deactivated += (_, _) => DisarmClear();
        Refresh();
    }

    private void OnThemeChanged(object? s, EventArgs e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);

    public void Refresh(string? message = null, int? index = null)
    {
        int n = _shelf.Items.Count;
        var selected = index ?? Entries.SelectedIndex;
        var changed = Entries.ItemsSource is not ContextEntry[] loaded || !loaded.SequenceEqual(_shelf.Items);
        if (changed) Entries.ItemsSource = _shelf.Items.ToArray();
        Entries.SelectedIndex = n == 0 ? -1 : Math.Clamp(selected, 0, n - 1);
        if (Entries.SelectedItem != null && (changed || index.HasValue)) Entries.ScrollIntoView(Entries.SelectedItem);
        Count.Text = n == 0 ? "收集栏" : $"收集栏 · {n}";
        Toggle.Content = _shelf.Active ? "暂停" : "继续";
        Toggle.ToolTip = _config.HotkeyLabel;
        Toggle.SetResourceReference(BackgroundProperty, _shelf.Active ? "AccentSoftBrush" : "SurfaceAltBrush");
        Toggle.SetResourceReference(ForegroundProperty, _shelf.Active ? "AccentTextBrush" : "MutedBrush");
        Pin.Content = Topmost ? "已置顶" : "置顶";
        Pin.SetResourceReference(BackgroundProperty, Topmost ? "AccentSoftBrush" : "SurfaceAltBrush");
        Pin.SetResourceReference(ForegroundProperty, Topmost ? "AccentTextBrush" : "MutedBrush");
        RefreshEmptyHint();
        Empty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.IsEnabled = n > 0;
        if (n == 0) DisarmClear();
        Preview.Text = _shelf.Preview(Plain.IsChecked == true);
        var lost = _shelf.Items.FirstOrDefault(e => e.Missing);
        Copy.IsEnabled = n > 0 && lost == null;
        Status.SetResourceReference(ForegroundProperty, lost != null ? "DangerBrush" : "MutedBrush");
        Status.Text = lost != null ? $"找不到文件 · {PathUtil.Shorten(lost.Reference, 70)}" :
            message ?? (_shelf.Active ? "收集中" : "已暂停");
        if (App.CurrentApp?.IsPreview == true && !Status.Text.StartsWith("预览")) Status.Text = "预览 · " + Status.Text;
        if (changed) History.RefreshMarkers();
        Selection(null, null);
        App.CurrentApp?.RefreshTrayStatus();
    }

    private void RefreshEmptyHint() => Empty.Text = HasHistory ? "点左侧材料旁的 ＋ 加入收集栏" :
        App.CurrentApp?.IsPreview == true ? "点「从历史加入」，再点材料旁的 ＋" :
        _shelf.Active ? $"按 {_config.HotkeyLabel} 捕获，或拖入文件" : "点「继续」恢复收集，或从历史加入";

    private void PinClick(object s, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        if (_companion != null) _companion.Topmost = Topmost;
        _config.ShelfPinned = Topmost;
        if (App.CurrentApp?.IsPreview != true && !_config.Save()) App.Notify("置顶状态未保存", "本次仍然生效。", true);
        Refresh();
    }

    private void Selection(object? sender, System.Windows.Controls.SelectionChangedEventArgs? e)
    {
        int i = Entries.SelectedIndex;
        Up.IsEnabled = i > 0;
        Down.IsEnabled = i >= 0 && i + 1 < Entries.Items.Count;
        Remove.IsEnabled = i >= 0;
    }
    private void ToggleClick(object s, RoutedEventArgs e) { _shelf.Active = !_shelf.Active; Refresh(); }
    private void FormatClick(object s, RoutedEventArgs e) => Refresh();
    private void Move(object s, RoutedEventArgs e)
    {
        int i = Entries.SelectedIndex, to = i + (s == Up ? -1 : 1);
        _shelf.Move(i, to);
        Refresh(index: to);
    }
    private void RemoveClick(object s, RoutedEventArgs e) { _shelf.Remove(Entries.SelectedIndex); Refresh(); }
    private void DisarmClear()
    {
        if (!_clearArmed) return;
        _clearArmed = false;
        _clearTimer.Stop();
        Clear.Content = "清空";
        Clear.Background = System.Windows.Media.Brushes.Transparent;
    }

    private void ClearClick(object s, RoutedEventArgs e)
    {
        if (!_clearArmed)
        {
            _clearArmed = true;
            Clear.Content = "确认清空";
            Clear.SetResourceReference(BackgroundProperty, "DangerSoftBrush");
            _clearTimer.Stop();
            _clearTimer.Start();
            return;
        }
        DisarmClear();
        _shelf.Clear();
        Refresh();
    }
    private void HistoryClick(object s, RoutedEventArgs e)
    {
        if (HasHistory) CloseHistory();
        else Expand();
    }
    private void AddFiles(object s, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        int n = _shelf.Add("explorer", PathUtil.FormatPaths(files, _config.QuotePathsWithSpaces), "");
        Refresh(n == 0 ? "已在收集栏" : $"已加入 {n} 项", _shelf.Items.Count - 1);
    }
    private void CopyClick(object s, RoutedEventArgs e)
    {
        var preview = App.CurrentApp?.IsPreview == true;
        var ok = _shelf.Copy(Plain.IsChecked == true, preview ? _ => true : ClipboardService.SetPlainText);
        Refresh(!ok ? "复制失败，请重试" : preview ? "预览 · 已暂停，未写入剪贴板" : $"已复制 {_shelf.Items.Count} 项 · 已暂停");
    }
    private void OnKey(object s, KeyEventArgs e)
    {
        if (History.IsKeyboardFocusWithin) return;
        if (e.Key == Key.Escape) { if (!e.IsRepeat) Escape(); }
        else if (e.Key == Key.Delete && !Preview.IsKeyboardFocusWithin) RemoveClick(s,e);
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) CopyClick(s,e);
        else return;
        e.Handled = true;
    }
}
