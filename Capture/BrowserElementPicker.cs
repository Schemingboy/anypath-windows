using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public sealed class BrowserElementPicker
{
    private readonly string _url, _title, _hotkeyLabel;
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly RECT _browserRect;
    private PickerWindow? _border, _pill;
    private IntPtr _mouseHook, _keyboardHook;
    private NativeMethods.HookProc? _mouseProc, _keyboardProc;
    private POINT _lastPoint, _lastQueried = new(int.MinValue, int.MinValue);
    private long _lastMoveTick;
    private bool _active, _closed, _actionQueued;
    private List<AutomationElement> _candidates = [];
    private int _index;
    private bool _querying;
    private readonly IntPtr _browser;
    private bool Inside(POINT p) => NativeMethods.GetForegroundWindow() == _browser &&
        p.X >= _browserRect.Left + 2 && p.X <= _browserRect.Right - 2 &&
        p.Y >= _browserRect.Top + 2 && p.Y <= _browserRect.Bottom - 2;

    private void ClearTarget()
    {
        _current = null;
        _candidates = [];
        _border?.HideVisual();
        _pill?.HideVisual();
    }
    private AutomationElement? _current;

    public event Action<WebElementInfo>? ElementCaptured;
    public event Action? Cancelled;
    public event Action<string>? PageCaptureRequested;
    public bool IsActive => _active;

    public BrowserElementPicker(ForegroundApp app, AutomationElement browserWindow, BrowserInfo browser,
        string url, string title, string hotkeyLabel = "Ctrl+2")
    {
        _browser = app.Hwnd;
        _url = url; _title = title; _hotkeyLabel = hotkeyLabel;
        NativeMethods.GetWindowRect(app.Hwnd, out _browserRect);
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(32) };
        _timer.Tick += OnTick;
    }

    public void Start(IntPtr owner)
    {
        if (_active) return;
        _active = true;
        _border = new PickerWindow(false);
        _pill = new PickerWindow(true);
        _border.Show(); _pill.Show();
        _pill.SetText($"点击选择元素  ·  滚轮 / ↑↓ / W S 调层级  ·  再按 {_hotkeyLabel} 抓整页  ·  Esc 退出");
        var w = Math.Min(780, Math.Max(260, _browserRect.Width - 20));
        var l = _browserRect.Left + (_browserRect.Width - w) / 2;
        _pill.SetBounds(new RECT { Left = l, Top = _browserRect.Top + 14, Right = l + w, Bottom = _browserRect.Top + 48 });

        if (!InstallHooks()) { Cancel(); return; }
        NativeMethods.GetCursorPos(out _lastPoint);
        _timer.Start();
    }

    public void RequestPageCapture(string reason = "") { if (!_active) return; StopActive(); PageCaptureRequested?.Invoke(reason); }

    public void Close()
    {
        if (_closed) return;
        _closed = true; StopActive();
        try { _border?.Close(); } catch { }
        try { _pill?.Close(); } catch { }
        _border = _pill = null;
    }

    private void StopActive() { _active = false; _timer.Stop(); UninstallHooks(); }

    private bool InstallHooks()
    {
        _mouseProc = MouseHook; _keyboardProc = KeyboardHook;
        var mod = NativeMethods.GetModuleHandle(null);
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, mod, 0);
        _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, mod, 0);
        if (_mouseHook != IntPtr.Zero && _keyboardHook != IntPtr.Zero) return true;
        AppPaths.Log("picker hook install failed");
        UninstallHooks();
        return false;
    }

    private void UninstallHooks()
    {
        if (_mouseHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_mouseHook);
        if (_keyboardHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_keyboardHook);
        _mouseHook = _keyboardHook = IntPtr.Zero; _mouseProc = _keyboardProc = null;
    }

    private void Async(Action a) => _dispatcher.BeginInvoke(a, DispatcherPriority.Input);

    private IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _active)
        {
            var msg = wParam.ToInt32();
            var pos = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam).pt;
            if (!Inside(pos))
            {
                if (msg == NativeMethods.WM_MOUSEMOVE) { _lastQueried = new(int.MinValue, int.MinValue); ClearTarget(); }
                else Async(Cancel);
                return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }
            if (msg == NativeMethods.WM_MOUSEMOVE)
            {
                var pt = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam).pt;
                if (Math.Abs(pt.X - _lastPoint.X) > 2 || Math.Abs(pt.Y - _lastPoint.Y) > 2) { _lastPoint = pt; _lastMoveTick = Environment.TickCount64; }
            }
            else if (msg == NativeMethods.WM_MOUSEWHEEL)
            {
                var d = (short)(Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam).mouseData >> 16);
                Async(d > 0 ? MoveParent : MoveChild); return (IntPtr)1;
            }
            else if (msg == NativeMethods.WM_LBUTTONDOWN) { if (!_actionQueued) { _actionQueued = true; Async(CaptureCurrent); } return (IntPtr)1; }
            else if (msg is NativeMethods.WM_LBUTTONUP or NativeMethods.WM_RBUTTONUP) return (IntPtr)1;
            else if (msg == NativeMethods.WM_RBUTTONDOWN) { if (!_actionQueued) { _actionQueued = true; Async(Cancel); } return (IntPtr)1; }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _active && wParam.ToInt32() is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN)
        {
            switch ((int)Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam).vkCode)
            {
                case NativeMethods.VK_ESCAPE: if (!_actionQueued) { _actionQueued = true; Async(Cancel); } return (IntPtr)1;
                case NativeMethods.VK_UP or NativeMethods.VK_W: Async(MoveParent); return (IntPtr)1;
                case NativeMethods.VK_DOWN or NativeMethods.VK_S: Async(MoveChild); return (IntPtr)1;
                case NativeMethods.VK_RETURN: if (!_actionQueued) { _actionQueued = true; Async(CaptureCurrent); } return (IntPtr)1;
            }
        }
        return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private async void OnTick(object? s, EventArgs e)
    {
        if (!_active || _querying || Environment.TickCount64 - _lastMoveTick < 40) return;
        NativeMethods.GetCursorPos(out var pt);
        if (Math.Abs((long)pt.X - _lastQueried.X) <= 2 && Math.Abs((long)pt.Y - _lastQueried.Y) <= 2) return;
        _lastQueried = pt;
        ClearTarget();
        if (!Inside(pt)) return;
        _querying = true;
        _border?.SetQueryMode(true); _pill?.SetQueryMode(true);
        List<AutomationElement> chain;
        try { chain = await Task.Run(() => Query(pt)).WaitAsync(TimeSpan.FromMilliseconds(650)); }
        catch
        {
            AppPaths.Log("picker: uia timeout -> fallback page");
            RequestPageCapture("页面元素树响应超时，已改为捕获整页");
            return;
        }
        finally { _querying = false; _border?.SetQueryMode(false); _pill?.SetQueryMode(false); }
        NativeMethods.GetCursorPos(out var now);
        var (dx, dy) = NativeMethods.DragThreshold();
        if (!_active || !Inside(now) || Math.Abs(now.X - pt.X) > dx || Math.Abs(now.Y - pt.Y) > dy || chain.Count == 0) return;
        _candidates = chain; _index = 0; _current = chain[0];
        UpdateHighlight();
    }

    private static List<AutomationElement> Query(POINT pt)
    {
        var el = UiAutomationUtil.ElementAtPoint(pt.X, pt.Y);
        if (el is null || UiAutomationUtil.ProcessId(el) == Environment.ProcessId) return [];
        var ancestors = UiAutomationUtil.GetAncestors(el, 14);
        var docIdx = ancestors.FindIndex(x => UiAutomationUtil.ControlTypeName(x) == "Document");
        if (docIdx < 0) return [];
        var chain = ancestors.Take(docIdx + 1).ToList();
        while (chain.Count > 1 && UiAutomationUtil.ControlTypeName(chain[0]) is "Pane" or "Group" or "Custom" or "Document" && UiAutomationUtil.Name(chain[0]).Trim().Length == 0)
            chain.RemoveAt(0);
        return chain;
    }

    private void MoveParent() { if (_active && _index < _candidates.Count - 1) { _current = _candidates[++_index]; UpdateHighlight(); } }
    private void MoveChild() { if (_active && _index > 0) { _current = _candidates[--_index]; UpdateHighlight(); } }

    private async void UpdateHighlight()
    {
        if (_current is null) return;
        var target = _current;
        (Rect b, string id, string role, string name) data;
        try { data = await Task.Run(() => (UiAutomationUtil.Bounds(target), UiAutomationUtil.AutomationId(target),
            UiAutomationUtil.RoleLabel(target), UiAutomationUtil.Name(target))).WaitAsync(TimeSpan.FromMilliseconds(500)); }
        catch { if (_current == target) RequestPageCapture("页面元素响应超时，已改为捕获整页"); return; }
        if (!_active || _current != target) return;
        var b = data.b;
        if (b.IsEmpty || b.Width < 1 || b.Height < 1) { _border?.HideVisual(); _pill?.HideVisual(); return; }
        var r = new RECT { Left = (int)Math.Round(b.Left), Top = (int)Math.Round(b.Top), Right = (int)Math.Round(b.Right), Bottom = (int)Math.Round(b.Bottom) };
        _border?.SetBounds(r);
        var id = data.id;
        _pill?.SetText($"{data.role}{(id.Length > 0 ? "#" + id : "")}  {PathUtil.Shorten(data.name, 46)}  {r.Width}×{r.Height}  [{_index + 1}/{_candidates.Count}]");
        _pill?.SetBounds(ComputePillBounds(r, _browserRect));
    }

    public static RECT ComputePillBounds(RECT element, RECT browser)
    {
        var maxW = Math.Max(180, Math.Min(760, browser.Width - 16));
        var minLeft = browser.Left + 8;
        var maxLeft = Math.Max(minLeft, browser.Right - 8 - maxW);
        var left = Math.Clamp(element.Left, minLeft, maxLeft);
        var top = element.Top - browser.Top > 48
            ? element.Top - 38
            : Math.Min(element.Bottom + 6, Math.Max(browser.Top + 8, browser.Bottom - 40));
        return new RECT { Left = left, Top = top, Right = left + maxW, Bottom = top + 32 };
    }

    private async void CaptureCurrent()
    {
        NativeMethods.GetCursorPos(out var pt);
        if (!_active || !Inside(pt)) { Cancel(); return; }
        var el = _current;
        if (el is null)
        {
            var chain = await Task.Run(() => Query(pt));
            el = chain.FirstOrDefault();
            if (el is null) { RequestPageCapture("未命中页面元素，已改为捕获整页"); return; }
        }
        StopActive();
        WebElementInfo info;
        try { info = await Task.Run(() => Describe(el)).WaitAsync(TimeSpan.FromMilliseconds(1200)); }
        catch { PageCaptureRequested?.Invoke("元素读取超时，已改为捕获整页"); return; }
        ElementCaptured?.Invoke(info);
    }

    private WebElementInfo Describe(AutomationElement el)
    {
        var text = UiAutomationUtil.Name(el).Trim();
        if (text.Length == 0)
            text = string.Join(" ", UiAutomationUtil.FindAll(el, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text), 8)
                .Select(c => UiAutomationUtil.Name(c).Trim()).Where(s => s.Length > 0));
        return new WebElementInfo
        {
            Url = _url, Title = _title, Role = UiAutomationUtil.RoleLabel(el), Name = UiAutomationUtil.Name(el).Trim(),
            AutomationId = UiAutomationUtil.AutomationId(el), ClassName = UiAutomationUtil.ClassName(el),
            Selector = UiAutomationUtil.BuildSelector(el), XPath = UiAutomationUtil.BuildApproximateXPath(el),
            Locator = UiAutomationUtil.BuildLocator(el), Text = PathUtil.SafeSlice(text, 400),
            Bounds = UiAutomationUtil.Bounds(el), LinkUrl = UiAutomationUtil.ControlTypeName(el) == "Hyperlink" ? UiAutomationUtil.GetValue(el) : ""
        };
    }

    private void Cancel() { if (!_active) return; StopActive(); Cancelled?.Invoke(); }
}

internal sealed class PickerWindow : Window
{
    private readonly Border _border;
    private readonly TextBlock? _text;
    private bool _queryMode;

    public PickerWindow(bool isPill)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
        Width = Height = 1; Left = Top = -10000;
        if (isPill)
        {
            _text = new TextBlock { FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            _text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            _border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _text };
        }
        else _border = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3) };
        _border.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        _border.SetResourceReference(Border.BackgroundProperty, isPill ? "SurfaceBrush" : "PickerBrush");
        Content = _border;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW));
        };
    }

    public void SetBounds(RECT rect)
    {
        if (_queryMode) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int wPx = Math.Max(1, rect.Width), hPx = Math.Max(1, rect.Height);
        var scale = Math.Max(1.0, NativeMethods.GetDpiForWindow(hwnd) / 96.0);
        _border.Visibility = Visibility.Visible; Visibility = Visibility.Visible;
        Width = wPx / scale; Height = hPx / scale;
        NativeMethods.SetWindowPos(hwnd, new IntPtr(-1), rect.Left, rect.Top, wPx, hPx, NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        UpdateLayout();
    }

    public void SetText(string text) { if (_text is not null) _text.Text = text; }
    public void HideVisual() => _border.Visibility = Visibility.Hidden;
    public void SetQueryMode(bool q) { _queryMode = q; var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) NativeMethods.ShowWindow(h, q ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOWNA); }
}
