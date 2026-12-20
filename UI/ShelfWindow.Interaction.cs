using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.UI;

public partial class ShelfWindow
{
    private Window? _companion;
    private bool _moving, _closing, _expandedFromHistory;
    private IntPtr _previous;
    internal HistoryPopup History { get; private set; } = null!;
    internal bool IsQuick => ShelfPane.Visibility == Visibility.Collapsed;
    internal bool HasHistory => HistoryColumn.Width.Value > 0 || _companion != null;
    internal bool HasFocusInGroup => IsActive || _companion?.IsActive == true;
    private int Panes => !IsQuick && HistoryColumn.Width.Value > 0 ? 2 : 1;
    private static GridLength Star => new(1, GridUnitType.Star);

    private void InitializeWorkspace(bool historyOnly)
    {
        History = new HistoryPopup(_config, this);
        HistoryStore.Changed += HistoryChanged;
        Closed += (_, _) => HistoryStore.Changed -= HistoryChanged;
        HistoryPane.Child = History;
        _previous = NativeMethods.GetForegroundWindow();
        if (historyOnly)
        {
            Title = "AnyPath";
            ShelfPane.Visibility = Visibility.Collapsed;
            ShelfColumn.Width = new GridLength(0);
            HistoryColumn.Width = Star;
            HistoryPane.Visibility = Visibility.Visible;
            Width = 464;
            Height = 600;
            History.LoadItems();
        }
        Topmost = !historyOnly && _config.ShelfPinned;
        WindowPlacement.Observe(this, () => IsQuick ? "history" : "shelf", () => Panes, Refit);
        Deactivated += OnBlur;
        LocationChanged += SyncPair;
        SizeChanged += SyncPair;
        Closing += (_, _) => _closing = true;
    }

    internal void OpenAtCursor()
    {
        var pt = MonitorArea.Cursor();
        var area = MonitorArea.At(pt);
        var preferred = WindowSize.Load(IsQuick ? "history" : "shelf", new(Width, Height));
        Adapt(area);
        WindowPlacement.Place(this, area.Near(pt, preferred));
        Show();
        BringForward(IsQuick);
        if (!IsQuick) Dispatcher.InvokeAsync(() =>
        {
            if (!_closing && !HasHistory) History.LoadItems();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    internal void BringForward(bool history)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!HasFocusInGroup && IsQuick) _previous = NativeMethods.GetForegroundWindow();
        var target = history ? _companion ?? this : this;
        if (!target.IsVisible) return;
        target.Activate();
        if (history) History.SearchBox.Focus();
        else HistoryToggle.Focus();
    }

    internal void Dismiss(bool returnFocus = true)
    {
        if (_closing) return;
        var restore = returnFocus && IsQuick && IsActive && NativeMethods.GetForegroundWindow() == new WindowInteropHelper(this).Handle;
        Close();
        if (restore) NativeMethods.RestoreForeground(_previous);
    }

    private void OnBlur(object? sender, EventArgs e)
    {
        // Deactivation is delivered before the receiving window has finished activation.
        Dispatcher.InvokeAsync(() =>
        {
            if (_closing || !IsVisible || HasFocusInGroup || History.IsDragging || App.CurrentApp?.HasSettings == true) return;
            if (App.Trial("blur") && !Topmost) Dismiss(false);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    internal void SettingsChanged()
    {
        if (HasHistory) History.LoadItems();
        History.HotkeyText.Text = _config.HotkeyLabel;
        Toggle.ToolTip = _config.HotkeyLabel;
        if (IsVisible && IsActive && HasHistory) History.SearchBox.Focus();
        else if (IsVisible && !HasFocusInGroup) OnBlur(this, EventArgs.Empty);
    }

    private void HistoryChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (!_closing && HasHistory) History.LoadItems();
    });

    private void Adapt(MonitorArea area)
    {
        // Narrow desktops can still show both columns without pushing actions off screen.
        double columnWidth = area.Work.Width / area.Scale / (_companion != null ? 2 : Panes);
        double zoom = Math.Min(1, Math.Min(columnWidth / 380, area.Work.Height / area.Scale / 380));
        Body.LayoutTransform = new System.Windows.Media.ScaleTransform(zoom, zoom);
        MinWidth = Math.Floor(380 * zoom * Panes);
        MinHeight = Math.Floor(380 * zoom);
        if (_companion != null)
        {
            _companion.MinWidth = MinWidth;
            _companion.MinHeight = MinHeight;
            History.LayoutTransform = Body.LayoutTransform;
        }
    }

    private void Refit()
    {
        Adapt(MonitorArea.At(ScreenBox.Read(this).Center));
        WindowPlacement.KeepVisible(this);
        SyncPair(this, EventArgs.Empty);
    }

    internal void Expand()
    {
        if (HasHistory && !IsQuick) return;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var before = ScreenBox.Read(this);
        var area = MonitorArea.At(before.Center);
        var pair = before.Expand(area.Work, !IsQuick, App.Trial("center"));
        _expandedFromHistory = IsQuick;
        if (IsQuick)
        {
            _shelf.Active = true;
            ShelfPane.Visibility = Visibility.Visible;
            ShelfColumn.Width = Star;
            Title = "AnyPath · 收集栏";
            Topmost = _config.ShelfPinned;
            Refresh();
        }
        else History.LoadItems();
        HistoryToggle.Content = "收起历史";
        if (_shelf.Items.Count == 0) Empty.Text = "点左侧材料旁的 ＋ 加入收集栏";
        History.ShelfAction.Visibility = Visibility.Collapsed;
        History.CloseHistory.ToolTip = "收起历史";
        if (App.Trial("separate"))
        {
            OpenCompanion(pair, area);
            return;
        }
        HistoryColumn.Width = Star;
        HistoryPane.Visibility = Visibility.Visible;
        // Raising MinWidth first produces an intermediate resize at the old X coordinate.
        WindowPlacement.Place(this, pair);
        Adapt(area);
        History.SearchBox.Focus();
    }

    internal void CloseHistory()
    {
        if (IsQuick) { Dismiss(); return; }
        if (!HasHistory || _closing) return;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var before = ScreenBox.Read(this);
        var shelf = Panes == 2 ? before.Half(true) : before;
        DetachCompanion();
        HistoryColumn.Width = new GridLength(0);
        HistoryPane.Visibility = Visibility.Collapsed;
        HistoryToggle.Content = "从历史加入";
        RefreshEmptyHint();
        Adapt(MonitorArea.At(shelf.Center));
        WindowPlacement.Place(this, shelf);
        BringForward(false);
    }

    internal void CloseShelfPane()
    {
        if (!HasHistory) { Dismiss(); return; }
        if (IsQuick || _closing) return;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var history = _companion != null ? ScreenBox.Read(_companion) : ScreenBox.Read(this).Half(false);
        DetachCompanion();
        DisarmClear();
        _shelf.Active = false;
        ShelfPane.Visibility = Visibility.Collapsed;
        ShelfColumn.Width = new GridLength(0);
        HistoryColumn.Width = Star;
        HistoryPane.Visibility = Visibility.Visible;
        History.ShelfAction.Visibility = Visibility.Visible;
        History.CloseHistory.ToolTip = "关闭历史 (Esc)";
        Topmost = false;
        Title = "AnyPath";
        Adapt(MonitorArea.At(history.Center));
        WindowPlacement.Place(this, history);
        BringForward(true);
        App.CurrentApp?.RefreshTrayStatus();
    }

    internal void Escape()
    {
        if (_clearArmed) DisarmClear();
        else if (HasHistory && History.SearchBox.Text.Length > 0) History.SearchBox.Clear();
        else if (HasHistory && !IsQuick && _expandedFromHistory) CloseShelfPane();
        else if (HasHistory) CloseHistory();
        else Dismiss();
    }

    private void DetachCompanion()
    {
        if (_companion is { } extra)
        {
            _companion = null;
            extra.Content = null;
            extra.Close();
            History.LayoutTransform = null;
            HistoryPane.Child = History;
        }
    }

    private void OpenCompanion(ScreenBox pair, MonitorArea area)
    {
        HistoryColumn.Width = new GridLength(0);
        HistoryPane.Visibility = Visibility.Collapsed;
        HistoryPane.Child = null;
        var extra = _companion = new Window
        {
            Title = "AnyPath", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.CanResize,
            Background = Background, Content = History, Owner = this, ShowInTaskbar = false,
            UseLayoutRounding = true, Topmost = Topmost
        };
        extra.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        WindowChrome.SetWindowChrome(extra, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(5) });
        extra.SourceInitialized += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(extra).Handle);
        extra.Deactivated += OnBlur;
        extra.Closing += (_, e) =>
        {
            if (_closing || _companion == null) return;
            e.Cancel = true;
            Dispatcher.InvokeAsync(CloseHistory);
        };
        WindowPlacement.Observe(extra, () => "shelf", () => 1, Refit);
        Adapt(area);
        WindowPlacement.Place(this, pair.Half(true));
        WindowPlacement.Place(extra, pair.Half(false));
        extra.Show();
        extra.LocationChanged += SyncPair;
        extra.SizeChanged += SyncPair;
        History.SearchBox.Focus();
    }

    private void SyncPair(object? sender, EventArgs e)
    {
        if (_moving || _closing || _companion is not { IsVisible: true } || sender is not Window w ||
            WindowState != WindowState.Normal || _companion.WindowState != WindowState.Normal) return;
        _moving = true;
        try
        {
            var box = ScreenBox.Read(w);
            var pair = box.Expand(MonitorArea.At(box.Center).Work, w == this, false);
            if (ScreenBox.Read(this) != pair.Half(true)) WindowPlacement.Place(this, pair.Half(true));
            if (ScreenBox.Read(_companion) != pair.Half(false)) WindowPlacement.Place(_companion, pair.Half(false));
        }
        finally { _moving = false; }
    }

    private void HeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void CloseShelfClick(object sender, RoutedEventArgs e) => CloseShelfPane();
    private void SettingsClick(object sender, RoutedEventArgs e) => App.CurrentApp?.ShowSettings();
}
