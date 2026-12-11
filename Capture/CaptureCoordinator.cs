using System.Collections.Concurrent;
using System.IO;
using System.Windows.Automation;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public sealed class CaptureCoordinator : IDisposable
{
    private static readonly HashSet<string> TerminalApps = new(StringComparer.OrdinalIgnoreCase) { "windowsterminal", "conhost", "cmd", "powershell", "pwsh", "mintty", "wezterm", "alacritty", "kitty", "tabby", "hyper" };
    private static readonly HashSet<string> CopySafeApps = new(StringComparer.OrdinalIgnoreCase) { "code", "code - insiders", "cursor", "windsurf", "vscodium", "notepad", "notepad++", "sublime_text", "obsidian", "typora", "winword", "excel", "powerpnt", "acrord32", "acrobat", "foxitpdfreader", "foxitreader", "wechat", "weixin", "wechatappex", "qq", "qqnt", "tim", "feishu", "lark", "slack", "discord", "telegram", "telegramdesktop", "chrome", "msedge", "firefox", "brave", "vivaldi", "opera", "arc", "twinkstar", "notion", "winmerge", "everything", "explorer" };
    private static readonly HashSet<string> ElectronApps = new(StringComparer.OrdinalIgnoreCase) { "code", "code - insiders", "cursor", "windsurf", "vscodium", "obsidian", "typora", "slack", "discord", "notion", "feishu", "lark", "telegram", "telegramdesktop", "claude", "chatgpt" };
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
        var app = ForegroundApp.Get();
        if (app is null) return CaptureResult.Fail("没有可用的前台窗口。");
        AppPaths.Log($"fg: pid={app.ProcessId} proc={app.ProcessName} class={app.ClassName} title={app.Title}");
        if (app.IsOwnProcess) return CaptureResult.Fail("AnyPath 不能捕获自己的窗口。");
        if (BrowserCapture.Identify(app) is { } browser) return BrowserCapture.Capture(app, browser, _config, app.Hwnd);
        if (app.IsExplorer && ExplorerCapture.Capture(app, _config.QuotePathsWithSpaces) is { } exp) return CaptureResult.Success(exp);

        var skipUia = ElectronApps.Contains(app.ProcessName) || app.ClassName.Contains("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase);
        var selection = GetTerminalSelection(app, skipUia ? null : UiAutomationUtil.FromHandle(app.Hwnd));
        var hasFreshUia = selection is { Text.Length: > 0 };
        var docPath = EditorDocumentResolver.FindDocumentPath(app, selection?.Text, selection?.Container);

        if (!hasFreshUia && IsCopySafe(app))
        {
            var seq = ClipboardService.Sequence;
            var fresh = SendCopyAndWait(seq);
            var text = ClipboardService.ReadText().Trim();
            if ((fresh || docPath is not null) && text.Length > 0 && text != ClipboardService.LastPlainText && !LooksLikeAnyPathOutput(text))
                selection = new UiAutomationUtil.SelectionInfo { Text = text };
        }

        var plain = ClipboardService.ReadText().Trim();
        if (plain == ClipboardService.LastPlainText) plain = "";
        if (!hasFreshUia)
        {
            var drop = ClipboardService.ReadFileDropList();
            if (drop.Count > 0) return CaptureResult.Success(ResolvedResult.FromPaths(drop, "clipboard-file", _config.QuotePathsWithSpaces));
            var html = ClipboardService.ReadHtml();
            var htmlFiles = PathUtil.ExtractExistingFileUrisFromHtml(html);
            if (htmlFiles.Count > 0) return CaptureResult.Success(ResolvedResult.FromPaths(htmlFiles, "clipboard-media-path", _config.QuotePathsWithSpaces));
            if (!(plain.Length >= 12 && html.Length > 0) && ClipboardService.HasImage() && ClipboardService.ReadImagePng() is { } png)
                return CaptureResult.Success(ResolvedResult.FromCapture(PathUtil.SaveCapturedImageBytes(png, "png", app.ProcessName), "captured-image", ""));
        }

        var selectedText = selection?.Text ?? "";
        if (docPath is not null && File.Exists(docPath))
        {
            var snippet = selectedText.Length > 0 ? selectedText : (selection?.CaretLine ?? "");
            var range = snippet.Length > 0 ? PathUtil.FindLineRangeInFile(docPath, snippet) : null;
            var refPath = PathUtil.FormatFileWithLines(docPath, range);
            var anchor = range is null ? "" : (range.Value.Start == range.Value.End ? $"#L{range.Value.Start}" : $"#L{range.Value.Start}-L{range.Value.End}");
            return CaptureResult.Success(new ResolvedResult { Paths = [refPath], Source = "active-document", FormattedText = refPath, DisplayLabel = Path.GetFileName(docPath) + anchor, CardPaths = [docPath], OriginalPaths = [docPath] });
        }

        if (!hasFreshUia && PathUtil.IsDirectPathOrUrlLines(plain) is { } direct)
            return CaptureResult.Success(ResolvedResult.FromPaths(direct, "clipboard-file-url", _config.QuotePathsWithSpaces));
        if (ChatApps.Contains(app.ProcessName) && ChatFileResolver.TryCaptureHovered(app, _config.QuotePathsWithSpaces) is { } chat)
            return CaptureResult.Success(chat);
        if ((MediaResolver.IsMediaPlayer(app) || ChatApps.Contains(app.ProcessName)) && MediaResolver.Capture(app, _config.QuotePathsWithSpaces) is { } media)
            return CaptureResult.Success(media);

        var payload = selectedText.Length > 0 ? selectedText : (!LooksLikeAnyPathOutput(plain) ? plain : "");
        if (payload.Length > 0)
        {
            var ctx = UiAutomationUtil.WithTimeout(() => TextContextExtractor.Extract((int)app.ProcessId, payload), 900, new List<string>());
            return CaptureResult.Success(ResolvedResult.FromCapture(PathUtil.SaveCapturedText(payload, app.ProcessName, app.Title, ctx), "captured-text", payload, 22));
        }
        return CaptureResult.Fail("先选中内容，或在 QQ/微信点开文件后再试。");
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

    private static bool SendCopyAndWait(uint before)
    {
        NativeMethods.SendCtrl(NativeMethods.VK_C); if (Wait(before, 16)) return true;
        NativeMethods.SendCopyToFocus(); if (Wait(before, 12)) return true;
        NativeMethods.SendCtrlLegacy(NativeMethods.VK_C); return Wait(before, 12);
    }

    private static bool Wait(uint before, int n) { for (var i = 0; i < n; i++) { Thread.Sleep(10); if (ClipboardService.Sequence != before) return true; } return false; }

    public static bool IsCopySafe(ForegroundApp app) => !TerminalApps.Contains(app.ProcessName) && CopySafeApps.Contains(app.ProcessName);

    private static bool LooksLikeAnyPathOutput(string text)
    {
        var path = PathUtil.StripLineAnchor(PathUtil.UnquotePath(text.Split('\n').FirstOrDefault() ?? ""));
        var name = Path.GetFileName(path);
        return path.Length > 0 && PathUtil.IsInsideDirectory(path, AppPaths.CaptureDir) &&
               (name.StartsWith("text_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("web_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("img_", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => _queue.CompleteAdding();
}
