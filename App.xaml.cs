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
    private readonly bool _controlsOnly;
    public App() { }
    internal App(bool controlsOnly) => _controlsOnly = controlsOnly;
    private AppConfig _config = new();
    private HotkeyManager? _hotkey;
    private CaptureCoordinator? _coordinator;
    private LocalServer? _bridge;
    private TrayIcon? _tray;
    internal bool IsPreview { get; private set; }
    private static readonly HashSet<string> Experiments = new(
        (Environment.GetEnvironmentVariable("ANYPATH_EXPERIMENTS") ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
    internal static bool Trial(string name) => Experiments.Contains(name);
    private readonly ContextShelf _shelf = new();
    private ShelfWindow? _shelfWindow;
    private bool _resolving;
    private SettingsWindow? _settingsWindow;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _eventCts;
    private bool _captureNow, _shuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (AnyPath.Core.NoteEvidence.TryCommand(e.Args, out var exitCode) || WebEvidence.TryCommand(e.Args, out exitCode)) { Shutdown(exitCode); return; }
        base.OnStartup(e);
        CurrentApp = this;
        // WPF posts Startup even when an isolated controls test pumps the dispatcher without Run().
        if (_controlsOnly) return;
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToHashSet();
        if (args.Contains("--visual-trial"))
        {
            InitializeInterface();
            VisualTrial.Start(this);
            return;
        }
        IsPreview = args.Contains("--preview");
        if (IsPreview)
        {
            try { StartPreview(args); }
            catch (Exception ex)
            {
                MessageBox.Show($"无法启动交互预览。\n\n{ex.Message}",
                    "AnyPath · 预览启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
            return;
        }
        AppPaths.Ensure();
        ClipboardService.Initialize();
        InitializeInterface();
        if (args.Contains("--diagnose")) { WriteJson("diagnose.json", BuildDiagnostics()); Shutdown(); return; }
        if (!AcquireSingleInstance()) { Shutdown(); return; }

        _config = AppConfig.Load();
        Theme.Select(_config.ThemeMode);
        _coordinator = new CaptureCoordinator(_config);
        _hotkey = new HotkeyManager();
        ClipboardService.OwnerHwnd = _hotkey.Handle;
        _hotkey.ActionPressed += OnHotkeyAction;
        var hotkeyRegistered = _hotkey.TryRegisterAll(_config.Shortcut, _config.HistoryShortcut, _config.ShelfShortcut, out var hotkeyErrors);
        var hotkeyError = string.Join(" ", hotkeyErrors);
        if (!hotkeyRegistered || hotkeyErrors.Count > 0) AppPaths.Log("hotkey issues: " + hotkeyError);

        _bridge = new LocalServer(_config, OnBridgeCapture);
        if (!_bridge.Start()) AppPaths.Log("local bridge start failed");
        BrowserCapture.CaptureCompleted += OnBrowserCaptureCompleted;

        _tray = new TrayIcon(() => ShowHistoryPopup(true), OpenHistoryPanel, ShowSettings, Quit, () => ShowShelf(toggle: false), StartVisualTrial);
        HistoryStore.ProtectedPaths = () => _shelf.ProtectedPaths;
        RefreshTrayStatus();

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
            else if (hotkeyErrors.Count > 0) Notify("部分辅助快捷键未注册", hotkeyError, true);
            else if (Trial("ready")) Notify("AnyPath 已就绪", _config.HotkeyLabel);
        }, DispatcherPriority.ApplicationIdle);
    }

    private void InitializeInterface()
    {
        Theme.Initialize();
        DispatcherUnhandledException += (_, a) => { AppPaths.Log("dispatcher: " + a.Exception); try { Notify("AnyPath 出错", a.Exception.Message, true); } catch { } a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => AppPaths.Log("domain: " + a.ExceptionObject);
    }

    private void StartPreview(HashSet<string> args)
    {
        foreach (var arg in args.Where(a => a.StartsWith("--"))) Experiments.Add(arg[2..]);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) throw new IOException("找不到本地应用数据目录。");
        var root = Path.Combine(local, "AnyPath-Preview");
        try { PreparePreviewFiles(root); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            PreparePreviewFiles(Path.Combine(AppContext.BaseDirectory, "PreviewData"));
        }
        InitializeInterface();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _config.Normalize();
        _config.ThemeMode = Trial("dark") ? "dark" : Trial("light") ? "light" : "system";
        Theme.Select(_config.ThemeMode);
        OpenPreview(args);
    }

    private static void PreparePreviewFiles(string root)
    {
        var samples = Path.Combine(root, "samples");
        Environment.SetEnvironmentVariable("ANYPATH_DATA_ROOT", Path.Combine(root, "data"));
        Environment.SetEnvironmentVariable("ANYPATH_CONFIG_ROOT", Path.Combine(root, "config"));
        Directory.CreateDirectory(samples);
        Directory.CreateDirectory(AppPaths.CaptureDir);
        Directory.CreateDirectory(AppPaths.ConfigRoot);
        var history = HistoryStore.LoadRawRecords();
        var count = history.Count;
        foreach (var name in new[] { "项目说明.md", "界面评审.txt", "验收清单.md" })
        {
            var path = Path.Combine(samples, name);
            if (!File.Exists(path))
            {
                try
                {
                    using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                    writer.WriteLine("AnyPath · 仅供交互预览");
                }
                catch (IOException) when (File.Exists(path)) { } // A second preview may have created it.
            }
            if (history.Any(row => row.Text == path)) continue;
            history.Insert(0, new HistoryRecord
            {
                Id = "demo-" + name, Label = name, Text = path, Source = "explorer",
                Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            });
        }
        if (count != history.Count) HistoryStore.SaveRawRecords(history);
    }

    private void OpenPreview(HashSet<string> args)
    {
        if (Trial("badge"))
        {
            _tray = new TrayIcon(() => ShowShelf(), onQuit: Quit);
            Exit += (_, _) => _tray?.Dispose();
        }
        if (args.Contains("--settings")) ShowSettings();
        else if (args.Contains("--history")) ShowHistoryPopup(false);
        else ShowShelf();
        if (Trial("ready")) Notify("AnyPath 已就绪", _config.HotkeyLabel);
        else if (Trial("success")) Notify("已复制 · 选中文本", "");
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
        if (_resolving) { Notify("正在读取内容…", "请稍候片刻。"); return; }
        _resolving = true;
        var origin = MonitorArea.Cursor();
        var pendingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        pendingTimer.Tick += (_, _) =>
        {
            pendingTimer.Stop();
            if (_config.EnableNotifications && _resolving && !BrowserCapture.IsPickerActive) ToastWindow.ShowProgress("正在捕获…", "正在读取当前窗口内容");
        };
        pendingTimer.Start();
        try
        {
            var r = _coordinator is null ? null : await _coordinator.CaptureAsync();
            pendingTimer.Stop();
            ToastWindow.DismissProgress();
            if (r is null) return;
            if (r.StartedPicker) { if (_captureNow) _ = Task.Delay(9000).ContinueWith(_ => Dispatcher.BeginInvoke(Quit)); return; }
            if (r.Choices.Count > 0)
            {
                var dialog = new ChoiceWindow(r, _shelf.Active);
                WindowPlacement.Prepare(dialog, "choice", origin: origin);
                if (dialog.ShowDialog() == true && dialog.Selected is { } chosen)
                    FinishCapture(chosen, writeDiag, r.Evidence, r.ClipboardBefore);
                else
                    ClipboardService.RestoreSnapshot(r.ClipboardBefore);
                var foreground = NativeMethods.GetForegroundWindow();
                NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
                if (foreground == IntPtr.Zero || pid == Environment.ProcessId) NativeMethods.RestoreForeground(r.SourceHwnd);
                return;
            }
            if (r.Result is not null) { FinishCapture(r.Result, writeDiag, r.Evidence, r.ClipboardBefore); return; }
            ClipboardService.RestoreSnapshot(r.ClipboardBefore);
            Notify("未获取到路径", r.Error ?? "先选中内容，再按快捷键。", true);
            if (writeDiag) WriteCaptureDiag(r.Error ?? "no result");
        }
        catch (Exception ex) { pendingTimer.Stop(); ToastWindow.DismissProgress(); AppPaths.Log($"capture: {ex}"); Notify("捕获失败", ex.Message, true); if (writeDiag) WriteCaptureDiag(ex.ToString()); }
        finally { pendingTimer.Stop(); _resolving = false; }
    }

    private void FinishCapture(ResolvedResult result, bool writeDiag, string evidence = "", ClipboardService.ClipboardSnapshot? clipboardBefore = null)
    {
        if (_shelf.Active)
        {
            ClipboardService.RestoreSnapshot(clipboardBefore);
            AddMaterial(result.Source, result.FormattedText, result.Summary, activateShelf: false);
            SaveToHistory(result);
            return;
        }
        if (!ClipboardService.SetPlainText(result.FormattedText))
        {
            Notify("复制失败", "剪贴板正被其他程序占用。", true);
            if (writeDiag) WriteCaptureDiag("clipboard write failed", result.Source);
            return;
        }
        SaveToHistory(result);
        if (_config.EnableNotifications)
            Notify($"已复制 · {SourceLabel(result.Source)}", "");
        RefreshTrayStatus();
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
            HistoryStore.Cleanup(AppPaths.CaptureDir, obsolete);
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

    private void StartVisualTrial()
    {
        var host = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        try
        {
            var info = new ProcessStartInfo(host) { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "AnyPath.dll"));
            info.ArgumentList.Add("--visual-trial");
            info.Environment["ANYPATH_TRIAL_PARENT"] = Environment.ProcessId.ToString();
            using var child = Process.Start(info);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ToastWindow.Show("未启动图文试用", "请检查 .NET 8 桌面运行时。", true);
        }
    }

    private void OnHotkeyAction(HotkeyAction action)
    {
        AppPaths.Log($"hotkey: action={action}");
        if (action == HotkeyAction.Capture)
        {
            if (BrowserCapture.IsPickerActive) BrowserCapture.RequestPageCapture();
            else _ = PerformCaptureAsync(false);
        }
        else if (action == HotkeyAction.History) ShowHistoryPopup(toggle: true);
        else if (action == HotkeyAction.Shelf) ShowShelf(toggle: true);
    }

    public void RefreshTrayStatus() => _tray?.UpdateTooltip(IsPreview ? "仅预览" : _config.HotkeyLabel, IsPreview || _hotkey?.IsActive == true,
        _shelf.Active, _shelf.Items.Count, _hotkey?.GetShortcut(HotkeyAction.History)?.Label,
        _hotkey?.GetShortcut(HotkeyAction.Shelf)?.Label);

    public bool IsInShelf(string source, string formattedText) => _shelf.Contains(source, formattedText);

    private void OnBrowserCaptureCompleted(ResolvedResult result, string reason) => FinishCapture(result, false, reason);

    private ShelfWindow Workspace(bool historyOnly)
    {
        if (_shelfWindow is not null) return _shelfWindow;
        if (!historyOnly) _shelf.Active = true;
        var window = _shelfWindow = new ShelfWindow(_shelf, _config, historyOnly);
        window.Closed += (_, _) => { _shelfWindow = null; RefreshTrayStatus(); FinishPreviewIfEmpty(); };
        window.OpenAtCursor();
        RefreshTrayStatus();
        return window;
    }

    public void ShowShelf(bool toggle = false)
    {
        if (_shuttingDown) return;
        if (_shelfWindow == null) { Workspace(false); return; }
        if (_shelfWindow.IsQuick) _shelfWindow.Expand();
        _shelfWindow.BringForward(false);
    }

    public void AddMaterial(string source, string text, string title, bool activateShelf = true)
    {
        if (activateShelf && (_shelfWindow is null || _shelfWindow.IsQuick)) ShowShelf();
        int added = _shelf.Add(source, text, title);
        string message = added == 0 ? "已在收集栏" : $"已加入收集栏 · 共 {_shelf.Items.Count} 项";
        _shelfWindow?.Refresh(message, _shelf.Items.Count - 1);
        RefreshTrayStatus();
        if (_shelfWindow?.HasFocusInGroup != true) Notify(message, "");
    }

    public void ShowHistoryPopup(bool toggle = true, bool pairWithShelf = false)
    {
        if (_shuttingDown) return;
        if (_shelfWindow == null && !pairWithShelf) { Workspace(true); return; }
        var window = Workspace(false);
        if (!window.HasHistory) window.Expand();
        window.BringForward(true);
    }

    public void ShowSettings()
    {
        if (_settingsWindow is { IsVisible: true }) { _settingsWindow.Activate(); return; }
        var source = _shelfWindow is { HasFocusInGroup: true } ? _shelfWindow : null;
        _settingsWindow = new SettingsWindow(_config, _hotkey);
        _settingsWindow.Topmost = source?.Topmost == true;
        WindowPlacement.Prepare(_settingsWindow, "settings", source);
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    internal bool HasSettings => _settingsWindow is { IsVisible: true };
    public void OnSettingsClosed()
    {
        _settingsWindow = null;
        _shelfWindow?.SettingsChanged();
        FinishPreviewIfEmpty();
    }

    private void FinishPreviewIfEmpty()
    {
        if (IsPreview && !_shuttingDown && _shelfWindow == null && _settingsWindow == null) Shutdown();
    }

    public bool ApplySettings(AppConfig next, bool silent = false)
    {
        if (IsPreview) { _config.CopyFrom(next); Theme.Select(_config.ThemeMode); return true; }
        next.ShelfPinned = _config.ShelfPinned;
        List<string> hotkeyErrors = [];
        if (_hotkey is not null && !_hotkey.TryRegisterAll(next.Shortcut, next.HistoryShortcut, next.ShelfShortcut, out hotkeyErrors))
        {
            Notify("快捷键未生效", string.Join(" ", hotkeyErrors), true);
            return false;
        }
        var startup = StartupManager.IsEnabled();
        if (startup != next.LaunchAtLogin && !StartupManager.SetEnabled(next.LaunchAtLogin))
        {
            Notify("设置未保存", "无法更改开机启动。", true);
            return false;
        }
        if (!next.Save())
        {
            var restored = startup == next.LaunchAtLogin || StartupManager.SetEnabled(startup);
            Notify("设置未保存", restored ? "无法写入配置文件。" : "配置写入失败，开机启动未能还原。", true);
            return false;
        }
        _config.CopyFrom(next);
        Theme.Select(_config.ThemeMode);
        RefreshTrayStatus();
        if (hotkeyErrors.Count > 0) Notify("部分辅助快捷键未注册", string.Join(" ", hotkeyErrors), true);
        else if (!silent) Notify("设置已保存", _config.HotkeyLabel);
        return true;
    }

    public void OpenHistoryPanel()
    {
        if (IsPreview) { Notify("预览未启动本地服务", ""); return; }
        try
        {
            var port = (_bridge?.Port ?? 0) > 0 ? _bridge!.Port : _config.BridgePort;
            if (port <= 0) { Notify("历史面板未启动", "本地桥接端口不可用。", true); return; }
            Process.Start(new ProcessStartInfo($"http://{_config.BridgeHost}:{port}/") { UseShellExecute = true });
        }
        catch (Exception ex) { Notify("无法打开历史面板", ex.Message, true); }
    }

    public void OpenCapturesFolder() { if (IsPreview) { Notify("预览使用独立目录", ""); return; } try { Directory.CreateDirectory(AppPaths.CaptureDir); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.CaptureDir}\"") { UseShellExecute = true }); } catch { } }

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
        foreach (var act in new Action[] { () => _settingsWindow?.Close(), () => _shelfWindow?.Close(), () => ToastWindow.Shutdown(), () => _tray?.Dispose(), () => _bridge?.Dispose(), () => _coordinator?.Dispose(), () => _hotkey?.Dispose(), () => _eventCts?.Cancel(), () => _showEvent?.Dispose(), () => _instanceMutex?.ReleaseMutex(), () => _instanceMutex?.Dispose() })
            try { act(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e) { BrowserCapture.CaptureCompleted -= OnBrowserCaptureCompleted; base.OnExit(e); }
}
