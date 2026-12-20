using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public sealed class CaptureCoordinator : IDisposable
{
    private static readonly HashSet<string> TerminalApps = new(StringComparer.OrdinalIgnoreCase) { "windowsterminal", "wt", "conhost", "cmd", "powershell", "pwsh", "mintty", "wezterm", "wezterm-gui", "alacritty", "kitty", "tabby", "hyper" };
    private static readonly HashSet<string> ElectronApps = new(StringComparer.OrdinalIgnoreCase) { "code", "code - insiders", "cursor", "windsurf", "vscodium", "antigravity", "obsidian", "typora", "slack", "discord", "notion", "feishu", "lark", "telegram", "telegramdesktop", "claude", "chatgpt" };
    private static readonly HashSet<string> ChatApps = new(StringComparer.OrdinalIgnoreCase) { "wechat", "weixin", "wechatappex", "qq", "qqnt", "tim" };

    private readonly AppConfig _config;
    private readonly BlockingCollection<TaskCompletionSource<CaptureResult>> _queue = new(2);
    private int _busy;

    public CaptureCoordinator(AppConfig config)
    {
        _config = config;
        var worker = new Thread(() => { foreach (var tcs in _queue.GetConsumingEnumerable()) tcs.TrySetResult(Capture()); }) { IsBackground = true, Name = "AnyPath.CaptureWorker" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public Task<CaptureResult> CaptureAsync()
    {
        var tcs = new TaskCompletionSource<CaptureResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.TryAdd(tcs)) tcs.TrySetResult(CaptureResult.Fail("正在捕获，请稍候。"));
        return tcs.Task;
    }

    public CaptureResult Capture()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return CaptureResult.Fail("正在捕获，请稍候。");
        try { return CaptureCore(); }
        catch (Exception ex) { AppPaths.Log($"capture: {ex}"); return CaptureResult.Fail("捕获失败：" + ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private CaptureResult CaptureCore()
    {
        var sw = Stopwatch.StartNew();
        var app = ForegroundApp.Get();
        if (app is null) return CaptureResult.Fail("没有可用的前台窗口。");
        AppPaths.Log($"fg: pid={app.ProcessId} proc={app.ProcessName} class={app.ClassName}");
        if (app.IsOwnProcess) return CaptureResult.Fail("AnyPath 不能捕获自己的窗口。");

        CaptureResult Tag(CaptureResult r, string stage, ClipboardService.ClipboardSnapshot? snap = null)
        {
            r.ClipboardBefore ??= snap;
            r.SourceHwnd = app.Hwnd;
            var outcome = r.StartedPicker ? "picker" : r.Choices.Count > 0 ? $"choices({r.Choices.Count})" : r.Result is not null ? r.Result.Source : "fail";
            AppPaths.Log($"capture-done: outcome={outcome} stage={stage} ms={sw.ElapsedMilliseconds} proc={app.ProcessName}");
            return r;
        }

        if (ObsidianCapture.TryCapture(app, _config.QuotePathsWithSpaces) is { } note) return Tag(note, "obsidian");
        if (BrowserCapture.Identify(app) is { } browser) return Tag(BrowserCapture.Capture(app, browser, _config, app.Hwnd), "browser");
        if (app.IsExplorer && ExplorerCapture.Capture(app, _config.QuotePathsWithSpaces) is { } exp) return Tag(CaptureResult.Success(exp), "explorer");

        var skipUia = ElectronApps.Contains(app.ProcessName) || app.ClassName.Contains("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase);
        var selection = GetTerminalSelection(app, skipUia ? null : UiAutomationUtil.FromHandle(app.Hwnd));
        var hasFreshUia = selection is { Text.Length: > 0 };
        bool fresh = false;
        ClipboardService.ClipboardSnapshot? snapshot = null;

        if (!hasFreshUia && IsCopySafe(app))
        {
            if (NativeMethods.GetForegroundWindow() != app.Hwnd) return Tag(CaptureResult.Fail("前台窗口已切换。"), "copy-focus");
            snapshot = ClipboardService.CaptureSnapshot();
            var seq = snapshot.Sequence;
            fresh = SendCopyAndWait(seq, app.Hwnd);
            if (NativeMethods.GetForegroundWindow() != app.Hwnd) return Tag(CaptureResult.Fail("前台窗口已切换。"), "copy-focus", snapshot);
            if (fresh && app.ProcessName.Equals("Obsidian", StringComparison.OrdinalIgnoreCase) && ClipboardService.ReadText() is { Length: > 0 } raw)
                return Tag(CaptureResult.Success(ResolvedResult.FromCapture(NoteEvidence.Save(raw, null, 0, 0, null), "captured-text", raw)), "obsidian-excerpt", snapshot);
            var text = ClipboardService.ReadText().Trim();
            if (fresh && text.Length > 0 && text != ClipboardService.LastPlainText && !LooksLikeAnyPathOutput(text))
                selection = new UiAutomationUtil.SelectionInfo { Text = text };
        }

        var useClipboard = fresh;
        var plain = useClipboard ? ClipboardService.ReadText().Trim() : "";
        if (plain == ClipboardService.LastPlainText) plain = "";
        if (!hasFreshUia && useClipboard)
        {
            var drop = ClipboardService.ReadFileDropList();
            if (drop.Count > 0) return Tag(CaptureResult.Success(ResolvedResult.FromPaths(drop, "clipboard-file", _config.QuotePathsWithSpaces)), "clipboard-file", snapshot);
            var html = ClipboardService.ReadHtml();
            var htmlFiles = PathUtil.ExtractExistingFileUrisFromHtml(html);
            if (htmlFiles.Count > 0) return Tag(CaptureResult.Success(ResolvedResult.FromPaths(htmlFiles, "clipboard-media-path", _config.QuotePathsWithSpaces)), "clipboard-media", snapshot);
            if (!(plain.Length >= 12 && html.Length > 0) && ClipboardService.HasImage() && ClipboardService.ReadImagePng() is { } png)
                return Tag(CaptureResult.Success(ResolvedResult.FromCapture(PathUtil.SaveCapturedImageBytes(png, "png", app.ProcessName), "captured-image", "")), "clipboard-image", snapshot);
        }

        var selectedText = selection?.Text ?? "";
        if (!hasFreshUia && EditorDocumentResolver.Resolve(app, selectedText, _config.QuotePathsWithSpaces) is { } document)
            return Tag(document, "editor", snapshot);

        if (!hasFreshUia && PathUtil.IsDirectPathOrUrlLines(plain) is { } direct)
            return Tag(CaptureResult.Success(ResolvedResult.FromPaths(direct, "clipboard-file-url", _config.QuotePathsWithSpaces)), "direct-path", snapshot);
        if (selectedText.Length == 0 && ChatApps.Contains(app.ProcessName) && ChatFileResolver.TryCaptureHovered(app, _config.QuotePathsWithSpaces) is { } chat)
            return Tag(chat, "chat-file", snapshot);
        if (selectedText.Length == 0 && (MediaResolver.IsMediaPlayer(app) || ChatApps.Contains(app.ProcessName)) && MediaResolver.Capture(app, _config.QuotePathsWithSpaces) is { } media)
            return Tag(media, "media", snapshot);

        var payload = selectedText.Length > 0 ? selectedText : (!LooksLikeAnyPathOutput(plain) ? plain : "");
        if (payload.Length > 0)
        {
            // Clipboard fallback has no reliable UIA position. Extracting from the focused
            // window in that case can attach unrelated messages to an otherwise exact copy.
            var ctx = hasFreshUia
                ? UiAutomationUtil.WithTimeout(() => TextContextExtractor.Extract((int)app.ProcessId, payload), 900, new List<string>())
                : new List<string>();
            var origin = hasFreshUia ? TextCaptureOrigin.FromUiAutomation(ctx.Count > 0) : TextCaptureOrigin.FromClipboard();
            return Tag(CaptureResult.Success(ResolvedResult.FromCapture(PathUtil.SaveCapturedText(payload, app.ProcessName, app.Title, ctx, origin: origin), "captured-text", payload, 36)), "text", snapshot);
        }
        var hint = TerminalApps.Contains(app.ProcessName) ? "终端内请先选中文字再按快捷键（不会自动发 Ctrl+C）。" : "先选中内容，或在 QQ/微信点开文件后再试。";
        return Tag(CaptureResult.Fail(hint), "empty", snapshot);
    }

    private static UiAutomationUtil.SelectionInfo? GetTerminalSelection(ForegroundApp app, AutomationElement? win)
    {
        if (!app.ProcessName.Equals("windowsterminal", StringComparison.OrdinalIgnoreCase) && !app.ProcessName.Equals("conhost", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var info = UiAutomationUtil.GetTextSelection(AutomationElement.FocusedElement);
            if (info.Text.Length > 0 || info.CaretLine.Length > 0) return info;
            if (win is not null && UiAutomationUtil.GetTextSelection(UiAutomationUtil.FindDocument(win)) is { } d && (d.Text.Length > 0 || d.CaretLine.Length > 0)) return d;
        }
        catch { }
        return null;
    }

    private static bool SendCopyAndWait(uint before, IntPtr target)
    {
        NativeMethods.SendCtrl(NativeMethods.VK_C); if (Wait(before, 16)) return true;
        if (NativeMethods.GetForegroundWindow() != target) return false;
        NativeMethods.SendCopyToFocus(); if (Wait(before, 12)) return true;
        if (NativeMethods.GetForegroundWindow() != target) return false;
        NativeMethods.SendCtrlLegacy(NativeMethods.VK_C); return Wait(before, 12);
    }

    private static bool Wait(uint before, int n) { for (var i = 0; i < n; i++) { Thread.Sleep(10); if (ClipboardService.Sequence != before) return true; } return false; }

    public static bool IsCopySafe(ForegroundApp app) => !app.IsOwnProcess && !TerminalApps.Contains(app.ProcessName);

    private static bool LooksLikeAnyPathOutput(string text)
    {
        var path = PathUtil.StripLineAnchor(PathUtil.UnquotePath(text.Split('\n').FirstOrDefault() ?? ""));
        var name = Path.GetFileName(path);
        return path.Length > 0 && PathUtil.IsInsideDirectory(path, AppPaths.CaptureDir) &&
               (name.StartsWith("text_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("web_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("img_", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => _queue.CompleteAdding();
}
