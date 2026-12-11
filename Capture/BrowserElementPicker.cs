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
    private AutomationElement? _current;

    public event Action<WebElementInfo>? ElementCaptured;
    public event Action? Cancelled;
    public event Action? PageCaptureRequested;
    public bool IsActive => _active;

    public BrowserElementPicker(ForegroundApp app, AutomationElement browserWindow, BrowserInfo browser,
        string url, string title, string hotkeyLabel = "Ctrl+2")
    {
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

    public void RequestPageCapture() { if (!_active) return; StopActive(); PageCaptureRequested?.Invoke(); }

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

    private void OnTick(object? s, EventArgs e)
    {
        if (!_active || Environment.TickCount64 - _lastMoveTick < 40) return;
        NativeMethods.GetCursorPos(out var pt);
        if (Math.Abs(pt.X - _lastQueried.X) <= 2 && Math.Abs(pt.Y - _lastQueried.Y) <= 2) return;
        _lastQueried = pt;
        if (pt.X < _browserRect.Left + 2 || pt.X > _browserRect.Right - 2 || pt.Y < _browserRect.Top + 2 || pt.Y > _browserRect.Bottom - 2)
        { _border?.HideVisual(); _pill?.HideVisual(); return; }

        _border?.SetQueryMode(true); _pill?.SetQueryMode(true);
        AutomationElement? el;
        try { el = UiAutomationUtil.ElementAtPoint(pt.X, pt.Y); }
        finally { _border?.SetQueryMode(false); _pill?.SetQueryMode(false); }
        if (el is null || UiAutomationUtil.ProcessId(el) == Environment.ProcessId) return;

        var ancestors = UiAutomationUtil.GetAncestors(el, 14);
        var docIdx = ancestors.FindIndex(x => UiAutomationUtil.ControlTypeName(x) == "Document");
        if (docIdx < 0) return;
        var chain = ancestors.Take(docIdx + 1).ToList();
        while (chain.Count > 1 && UiAutomationUtil.ControlTypeName(chain[0]) is "Pane" or "Group" or "Custom" or "Document" && UiAutomationUtil.Name(chain[0]).Trim().Length == 0)
            chain.RemoveAt(0);
        if (chain.Count == 0 || SameElement(chain[0], _current)) return;
        _candidates = chain; _index = 0; _current = chain[0];
        UpdateHighlight();
    }

    private void MoveParent() { if (_active && _index < _candidates.Count - 1) { _current = _candidates[++_index]; UpdateHighlight(); } }
    private void MoveChild() { if (_active && _index > 0) { _current = _candidates[--_index]; UpdateHighlight(); } }

    private void UpdateHighlight()
    {
        if (_current is null) return;
        var b = UiAutomationUtil.Bounds(_current);
        if (b.IsEmpty || b.Width < 1 || b.Height < 1) { _border?.HideVisual(); _pill?.HideVisual(); return; }
        var r = new RECT { Left = (int)Math.Round(b.Left), Top = (int)Math.Round(b.Top), Right = (int)Math.Round(b.Right), Bottom = (int)Math.Round(b.Bottom) };
        _border?.SetBounds(r);
        var id = UiAutomationUtil.AutomationId(_current);
        _pill?.SetText($"{UiAutomationUtil.RoleLabel(_current)}{(id.Length > 0 ? "#" + id : "")}  {PathUtil.Shorten(UiAutomationUtil.Name(_current), 46)}  {r.Width}×{r.Height}  [{_index + 1}/{_candidates.Count}]");
        var top = r.Top > 48 ? r.Top - 38 : Math.Min(r.Bottom + 6, _browserRect.Bottom - 40);
        _pill?.SetBounds(new RECT { Left = Math.Max(r.Left, 8), Top = top, Right = Math.Min(r.Left + 760, _browserRect.Right - 8), Bottom = top + 32 });
    }

    private void CaptureCurrent()
    {
        if (!_active || _current is null) { Cancel(); return; }
        var el = _current; StopActive();
        var text = UiAutomationUtil.Name(el).Trim();
        if (text.Length == 0)
            text = string.Join(" ", UiAutomationUtil.FindAll(el, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text), 8)
                .Select(c => UiAutomationUtil.Name(c).Trim()).Where(s => s.Length > 0));
        ElementCaptured?.Invoke(new WebElementInfo
        {
            Url = _url, Title = _title, Role = UiAutomationUtil.RoleLabel(el), Name = UiAutomationUtil.Name(el).Trim(),
            AutomationId = UiAutomationUtil.AutomationId(el), ClassName = UiAutomationUtil.ClassName(el),
            Selector = UiAutomationUtil.BuildSelector(el), XPath = UiAutomationUtil.BuildApproximateXPath(el),
            Locator = UiAutomationUtil.BuildLocator(el), Text = PathUtil.SafeSlice(text, 400),
            Bounds = UiAutomationUtil.Bounds(el), LinkUrl = UiAutomationUtil.ControlTypeName(el) == "Hyperlink" ? UiAutomationUtil.GetValue(el) : ""
        });
    }

    private void Cancel() { if (!_active) return; StopActive(); Cancelled?.Invoke(); }
    private static bool SameElement(AutomationElement? a, AutomationElement? b) { if (a is null || b is null) return false; try { return a.GetRuntimeId().SequenceEqual(b.GetRuntimeId()); } catch { return false; } }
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
            _text = new TextBlock { Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            _border = new Border { Background = new SolidColorBrush(Color.FromArgb(238, 15, 23, 42)), BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Child = _text };
        }
        else _border = new Border { Background = new SolidColorBrush(Color.FromArgb(26, 14, 165, 233)), BorderBrush = new SolidColorBrush(Color.FromRgb(14, 165, 233)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3) };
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
