using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using AnyPath.Capture;
using AnyPath.Core;
using AnyPath.Interop;
using AnyPath.UI;
using AnyPath.Web;

namespace AnyPath;

public partial class App : Application
{
    public static App? CurrentApp { get; private set; }
    private AppConfig _config = new();
    private HotkeyManager? _hotkey;
    private CaptureCoordinator? _coordinator;
    private LocalServer? _bridge;
    private TrayIcon? _tray;
    private HistoryPopup? _historyPopup;
    private SettingsWindow? _settingsWindow;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _eventCts;
    private bool _captureNow, _shuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CurrentApp = this;
        AppPaths.Ensure();
        ClipboardService.Initialize();
        Theme.Initialize();
        DispatcherUnhandledException += (_, a) => { AppPaths.Log("dispatcher: " + a.Exception); try { Notify("AnyPath 出错", a.Exception.Message, true); } catch { } a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => AppPaths.Log("domain: " + a.ExceptionObject);

        var args = e.Args.Select(a => a.ToLowerInvariant()).ToHashSet();
        if (args.Contains("--diagnose")) { WriteJson("diagnose.json", BuildDiagnostics()); Shutdown(); return; }
        if (!AcquireSingleInstance()) { Shutdown(); return; }

        _config = AppConfig.Load();
        _coordinator = new CaptureCoordinator(_config);
        _hotkey = new HotkeyManager();
        ClipboardService.OwnerHwnd = _hotkey.Handle;
        _hotkey.Pressed += () => { if (BrowserCapture.IsPickerActive) BrowserCapture.RequestPageCapture(); else _ = PerformCaptureAsync(false); };
        if (!_hotkey.TryRegister(_config.Shortcut, out var hotkeyError)) AppPaths.Log("hotkey failed: " + hotkeyError);

        _bridge = new LocalServer(_config, OnBridgeCapture);
        if (!_bridge.Start()) AppPaths.Log("local bridge start failed");
        BrowserCapture.CaptureCompleted += OnBrowserCaptureCompleted;

        _tray = new TrayIcon(() => ShowHistoryPopup(true), OpenHistoryPanel, ShowSettings, Quit);
        _tray.UpdateTooltip(_config.HotkeyLabel, _hotkey.IsActive);

        _captureNow = args.Contains("--capture-now");
        if (args.Contains("--settings")) { Dispatcher.BeginInvoke(ShowSettings, DispatcherPriority.ApplicationIdle); return; }
        Dispatcher.BeginInvoke(async () =>
        {
            if (_captureNow)
            {
                await Task.Delay(900);
                await PerformCaptureAsync(true);
                if (!BrowserCapture.IsPickerActive) { await Task.Delay(400); Quit(); }
                return;
            }
            if (!_hotkey.IsActive) Notify("快捷键未注册", hotkeyError, true);
            else if (_config.EnableNotifications) Notify("AnyPath 已就绪", $"{_config.HotkeyLabel} · 选中内容即可复制路径");
        }, DispatcherPriority.ApplicationIdle);
    }

    private bool AcquireSingleInstance()
    {
        _instanceMutex = new Mutex(true, @"Local\AnyPath.Windows.Singleton", out var created);
        if (!created)
        {
            try { using var ev = EventWaitHandle.OpenExisting(@"Local\AnyPath.Windows.Show"); ev.Set(); } catch { }
            _instanceMutex.Dispose(); _instanceMutex = null; return false;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AnyPath.Windows.Show");
        _eventCts = new CancellationTokenSource();
        new Thread(() => { while (!_eventCts.IsCancellationRequested) try { if (_showEvent.WaitOne(500)) Dispatcher.BeginInvoke(() => ShowHistoryPopup(false)); } catch { break; } })
            { IsBackground = true, Name = "AnyPath.SingleInstance" }.Start();
        return true;
    }

    private async Task PerformCaptureAsync(bool writeDiag)
    {
        try
        {
            var r = _coordinator is null ? null : await _coordinator.CaptureAsync();
            if (r is null) return;
            if (r.StartedPicker) { if (_captureNow) _ = Task.Delay(9000).ContinueWith(_ => Dispatcher.BeginInvoke(Quit)); return; }
            if (r.Result is not null) { FinishCapture(r.Result, writeDiag); return; }
            Notify("未获取到路径", r.Error ?? "先选中内容，再按快捷键。", true);
            if (writeDiag) WriteCaptureDiag(r.Error ?? "no result");
        }
        catch (Exception ex) { AppPaths.Log($"capture: {ex}"); Notify("捕获失败", ex.Message, true); if (writeDiag) WriteCaptureDiag(ex.ToString()); }
    }

    private void FinishCapture(ResolvedResult result, bool writeDiag)
    {
        AppPaths.Log($"capture: source={result.Source} text={result.FormattedText}");
        if (!ClipboardService.SetPlainText(result.FormattedText))
        {
            Notify("复制失败", "剪贴板正被其他程序占用。", true);
            if (writeDiag) WriteCaptureDiag("clipboard write failed", result.Source);
            return;
        }
        SaveToHistory(result);
        if (_config.EnableNotifications) Notify("已复制", result.Summary, false, $"{SourceLabel(result.Source)} · {result.FormattedText}");
        _tray?.UpdateTooltip(_config.HotkeyLabel, _hotkey?.IsActive == true);
        if (writeDiag) WriteCaptureDiag(result.FormattedText, result.Source);
    }

    private void SaveToHistory(ResolvedResult r)
    {
        try
        {
            var obsolete = HistoryStore.AddRecord(new HistoryRecord
            {
                Id = HistoryStore.NextId(), Label = r.Summary, Text = r.FormattedText, Source = r.Source,
                Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                CardPaths = r.CardPaths.Count > 0 ? r.CardPaths : null, OriginalPaths = r.OriginalPaths.Count > 0 ? r.OriginalPaths : null
            }, _config.MaxHistory);
            foreach (var p in obsolete) try { File.Delete(p); } catch { }
        }
        catch (Exception ex) { AppPaths.Log($"history write: {ex.Message}"); }
    }

    private BridgeCaptureResponse OnBridgeCapture(BridgeCaptureRequest req)
    {
        try
        {
            var text = req.Text.Trim();
            if (text.Length == 0) return new() { Ok = false, Error = "empty" };
            var label = string.IsNullOrWhiteSpace(req.Label) ? text.Split('\n')[0] : req.Label;
            var saved = PathUtil.SaveWebCapture(text, label);
            var set = ClipboardService.SetPlainText(saved);
            SaveToHistory(ResolvedResult.FromCapture(saved, string.IsNullOrWhiteSpace(req.Source) ? "web-element" : req.Source, label));
            return new() { Ok = true, ShortPath = saved, CardName = Path.GetFileName(saved), ClipboardSet = set };
        }
        catch (Exception ex) { AppPaths.Log($"bridge capture: {ex.Message}"); return new() { Ok = false, Error = ex.Message }; }
    }

    private void OnBrowserCaptureCompleted(ResolvedResult result) => FinishCapture(result, false);

    public void ShowHistoryPopup(bool toggle = true)
    {
        if (_shuttingDown) return;
        try
        {
            if (_historyPopup is { IsVisible: true }) { if (toggle) { _historyPopup.Close(); _historyPopup = null; } else _historyPopup.Activate(); return; }
            _historyPopup = new HistoryPopup(_config);
            _historyPopup.Closed += (_, _) => _historyPopup = null;
            NativeMethods.GetCursorPos(out var pt);
            _historyPopup.ShowNear(new RECT { Left = pt.X, Top = pt.Y, Right = pt.X + 1, Bottom = pt.Y + 1 });
        }
        catch (Exception ex) { AppPaths.Log($"history popup: {ex.Message}"); }
    }

    public void ShowSettings()
    {
        if (_settingsWindow is { IsVisible: true }) { _settingsWindow.Activate(); return; }
        _settingsWindow = new SettingsWindow(_config, _hotkey!);
        _settingsWindow.Show(); _settingsWindow.Activate();
    }

    public void OnSettingsClosed() => _settingsWindow = null;

    public bool ApplySettings(AppConfig next)
    {
        if (_hotkey is not null && !_hotkey.TryRegister(next.Shortcut, out var err)) { Notify("快捷键未生效", err, true); return false; }
        _config.CopyFrom(next);
        _tray?.UpdateTooltip(_config.HotkeyLabel, _hotkey?.IsActive == true);
        Notify("设置已保存", _config.HotkeyLabel);
        return true;
    }

    public void OpenHistoryPanel()
    {
        try
        {
            var port = (_bridge?.Port ?? 0) > 0 ? _bridge!.Port : _config.BridgePort;
            if (port <= 0) { Notify("历史面板未启动", "本地桥接端口不可用。", true); return; }
            Process.Start(new ProcessStartInfo($"http://{_config.BridgeHost}:{port}/") { UseShellExecute = true });
        }
        catch (Exception ex) { Notify("无法打开历史面板", ex.Message, true); }
    }

    public void OpenCapturesFolder() { try { Directory.CreateDirectory(AppPaths.CaptureDir); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.CaptureDir}\"") { UseShellExecute = true }); } catch { } }

    public static void Notify(string title, string detail, bool error = false, string? footer = null)
    {
        if (CurrentApp is null || (!CurrentApp._config.EnableNotifications && !error)) return;
        ToastWindow.Show(title, !string.IsNullOrWhiteSpace(footer) && footer != detail ? $"{detail}\n{footer}" : detail, error);
    }

    private static string SourceLabel(string s) => s switch
    {
        "explorer" => "资源管理器", "clipboard-file" => "剪贴板文件", "chat-file" => "聊天文件", "clipboard-media-path" => "聊天图片/媒体",
        "captured-image" => "图片", "captured-text" => "选中文本", "active-media" => "正在播放的媒体", "active-document" => "编辑器文档",
        "clipboard-file-url" => "剪贴板路径", "web-selection" => "网页文字定位", "web-element" => "网页元素", "web-media" => "网页媒体", "web-page" => "网页", _ => s
    };

    private object BuildDiagnostics()
    {
        var app = ForegroundApp.Get();
        return new { time = DateTime.Now.ToString("O"), process = app?.ProcessName, title = app?.Title, className = app?.ClassName, exe = app?.ExePath, browser = app is null ? null : BrowserCapture.Identify(app)?.DisplayName, commandLine = app?.CommandLine, dataRoot = AppPaths.DataRoot, config = _config };
    }

    private static void WriteCaptureDiag(string result, string source = "") =>
        WriteJson("last-capture.json", new { time = DateTime.Now.ToString("O"), source, result, clipboard = ClipboardService.ReadText() });

    private static void WriteJson(string name, object payload) { try { File.WriteAllText(Path.Combine(AppPaths.DataRoot, name), JsonSerializer.Serialize(payload, AppConfig.JsonOptions)); } catch { } }

    public void Quit()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        Theme.Shutdown();
        foreach (var act in new Action[] { () => _historyPopup?.Close(), () => _settingsWindow?.Close(), () => _tray?.Dispose(), () => _bridge?.Dispose(), () => _coordinator?.Dispose(), () => _hotkey?.Dispose(), () => _eventCts?.Cancel(), () => _showEvent?.Dispose(), () => _instanceMutex?.ReleaseMutex(), () => _instanceMutex?.Dispose() })
            try { act(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e) { BrowserCapture.CaptureCompleted -= OnBrowserCaptureCompleted; base.OnExit(e); }
}
