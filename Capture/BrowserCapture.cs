using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public sealed record BrowserInfo(string DisplayName);

public sealed class WebElementInfo
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Role { get; set; } = "";
    public string Name { get; set; } = "";
    public string AutomationId { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Selector { get; set; } = "";
    public string XPath { get; set; } = "";
    public string Locator { get; set; } = "";
    public string Text { get; set; } = "";
    public System.Windows.Rect Bounds { get; set; }
    public string LinkUrl { get; set; } = "";
    public List<string> MediaUrls { get; set; } = [];

    public string ToMarkdown()
    {
        var sb = new StringBuilder().AppendLine("[Web Element Path]");
        sb.AppendLine($"URL: {(string.IsNullOrWhiteSpace(Text) ? Url : BrowserCapture.BuildTextFragmentUrl(Url, Text))}");
        foreach (var (k, v) in new[] { ("Title", Title), ("Selector", Selector), ("XPath", XPath), ("Locator", Locator), ("Link", LinkUrl) })
            if (!string.IsNullOrWhiteSpace(v)) sb.AppendLine($"{k}: {v}");
        foreach (var m in MediaUrls) sb.AppendLine($"Media: {m}");
        if (!string.IsNullOrWhiteSpace(Text)) sb.AppendLine($"Text: {Text}");
        return sb.AppendLine($"Bounds: {Bounds.Left:0},{Bounds.Top:0},{Bounds.Width:0},{Bounds.Height:0}").ToString().TrimEnd();
    }
}

public static class BrowserCapture
{
    private static readonly Dictionary<string, BrowserInfo> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = new("Google Chrome"), ["msedge"] = new("Microsoft Edge"), ["brave"] = new("Brave"),
        ["vivaldi"] = new("Vivaldi"), ["opera"] = new("Opera"), ["operagx"] = new("Opera GX"), ["arc"] = new("Arc"),
        ["chromium"] = new("Chromium"), ["twinkstar"] = new("星愿浏览器"), ["firefox"] = new("Firefox"),
        ["librewolf"] = new("LibreWolf"), ["zen"] = new("Zen")
    };
    private static readonly Regex SchemelessUrlRe = new(@"^(?:localhost(?::\d+)?|127\.0\.0\.1(?::\d+)?|(?:[a-z0-9-]+\.)+[a-z]{2,})(?:[:/?#]\S*)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TabMemorySuffixRe = new(@"\s*[-—–]\s*(?:内存用量|Memory usage)\s*[-—–]\s*[\d.,]+\s*(?:KB|MB|GB|B)\b.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] Restricted = ["edge://", "chrome://", "brave://", "vivaldi://", "opera://", "about:", "chrome-extension://"];
    private static readonly string[] Suffixes = [" - Microsoft Edge", " - Google Chrome", " - Brave", " - Vivaldi", " - Opera", " - Firefox", "- 星愿浏览器", " - 星愿浏览器"];

    public static event Action<ResolvedResult, string>? CaptureCompleted;
    private static BrowserElementPicker? _activePicker;
    public static bool IsPickerActive => _activePicker?.IsActive == true;
    public static void RequestPageCapture() => _activePicker?.RequestPageCapture();
    public static BrowserInfo? Identify(ForegroundApp app) => Browsers.GetValueOrDefault(app.ProcessName);

    public static CaptureResult Capture(ForegroundApp app, BrowserInfo browser, AppConfig config, IntPtr owner)
    {
        ClipboardService.ClipboardSnapshot? snap = null;
        try
        {
            var win = UiAutomationUtil.WithTimeout(() => UiAutomationUtil.FromHandle(app.Hwnd), 450, null);
            if (win is null) return CaptureResult.Fail("无法读取浏览器窗口。");
            snap = ClipboardService.CaptureSnapshot();
            // Ctrl+L can destroy a transient selection. Copy before any address-bar fallback.
            var sel = GetSelectedText(win, app.Hwnd, out var fresh);
            if (sel.Text.Length > 0)
            {
                var address = UiAutomationUtil.WithTimeout(() => UiAutomationUtil.GetValue(sel.Container), 250, "");
                return new CaptureResult { Result = SaveSelection(address, CleanTabTitle(app.Title), sel, app), ClipboardBefore = snap };
            }
            if (NativeMethods.GetForegroundWindow() != app.Hwnd)
                return new CaptureResult { Error = "浏览器已切换，请重新选择。", ClipboardBefore = snap };
            var (url, title) = GetUrlAndTitle(win, app);
            if (string.IsNullOrWhiteSpace(url)) return new CaptureResult { Error = "无法读取当前标签页链接。", ClipboardBefore = snap };
            if (fresh && TryClipboardMedia(app, url, title, config.QuotePathsWithSpaces) is { } media) return new CaptureResult { Result = media, ClipboardBefore = snap };

            if (config.EnableBrowserPicker && !Restricted.Any(p => url.StartsWith(p, StringComparison.OrdinalIgnoreCase)) && Application.Current is not null)
            {
                ClipboardService.RestoreSnapshot(snap);
                Application.Current.Dispatcher.BeginInvoke(() => StartPicker(app, win, browser, url, title, config.HotkeyLabel, owner));
                return CaptureResult.PickerStarted();
            }
            return new CaptureResult { Result = SavePage(url, title), ClipboardBefore = snap };
        }
        catch (Exception ex) { AppPaths.Log($"browser capture: {ex.Message}"); return new CaptureResult { Error = "网页捕获失败：" + ex.Message, ClipboardBefore = snap }; }
    }

    private static void StartPicker(ForegroundApp app, AutomationElement win, BrowserInfo browser, string url, string title, string hk, IntPtr owner)
    {
        _activePicker?.Close();
        var p = _activePicker = new BrowserElementPicker(app, win, browser, url, title, hk);
        p.ElementCaptured += info => { _activePicker = null; p.Close(); CaptureCompleted?.Invoke(SaveElement(info), ""); };
        p.Cancelled += () => { _activePicker = null; p.Close(); };
        p.PageCaptureRequested += reason => { _activePicker = null; p.Close(); CaptureCompleted?.Invoke(SavePage(url, title), reason); };
        p.Start(owner);
    }

    public static string BuildTextFragmentUrl(string baseUrl, string? selectedText)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return baseUrl;
        var basePart = baseUrl.IndexOf('#') is >= 0 and var h ? baseUrl[..h] : baseUrl;
        var raw = selectedText ?? "";
        var clean = string.Join(" ", raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (clean.Length == 0) return baseUrl;
        if (clean.Length <= 56 && !raw.Contains('\n') && !raw.Contains('\r')) return $"{basePart}#:~:text={Enc(clean)}";
        var words = clean.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 8) return $"{basePart}#:~:text={Enc(string.Join(" ", words.Take(4)))},{Enc(string.Join(" ", words.TakeLast(4)))}";
        var s = PathUtil.SafeSlice(clean, 14).Trim();
        var e = PathUtil.SafeSliceEnd(clean, 14).Trim();
        return s.Length > 0 && e.Length > 0 && s != e ? $"{basePart}#:~:text={Enc(s)},{Enc(e)}" : $"{basePart}#:~:text={Enc(PathUtil.SafeSlice(clean, 48))}";
    }

    private static string Enc(string t) => Uri.EscapeDataString(t).Replace("-", "%2D").Replace(",", "%2C");

    public static string NormalizeBrowserUrl(string value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return "";
        if (Regex.IsMatch(v, @"^[a-zA-Z]:[\\/]")) return "file:///" + v.Replace('\\', '/').TrimStart('/');
        if (LooksLikeUrl(v)) return v;
        if (SchemelessUrlRe.IsMatch(v)) return (v.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || v.StartsWith("127.0.0.1") ? "http://" : "https://") + v;
        return v;
    }

    private static bool LooksLikeUrl(string t) =>
        t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        t.StartsWith("file://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("edge://", StringComparison.OrdinalIgnoreCase) ||
        t.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(t, @"^[a-zA-Z]:[\\/]");

    public static string CleanTabTitle(string raw)
    {
        var t = (raw ?? "").Trim();
        if (t.Length == 0) return "";
        t = TabMemorySuffixRe.Replace(t, "").Trim();
        foreach (var s in Suffixes)
            if (t.EndsWith(s, StringComparison.OrdinalIgnoreCase)) { t = t[..^s.Length].Trim(); break; }
        return t;
    }

    public static (string Url, string Title) GetUrlAndTitle(AutomationElement win, ForegroundApp app)
    {
        var url = ReadAddressBar(win);
        if (url.Length == 0) url = ReadUrlViaKeyboard();
        var title = CleanTabTitle(ReadSelectedTabTitle(win));
        if (title.Length == 0) title = CleanTabTitle(UiAutomationUtil.Name(UiAutomationUtil.FindDocument(win)));
        if (title.Length == 0) title = CleanTabTitle(app.Title);
        return (url.Trim(), title.Trim());
    }

    private static string ReadAddressBar(AutomationElement win)
    {
        foreach (var edit in UiAutomationUtil.FindAll(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), 80))
        {
            string id = UiAutomationUtil.AutomationId(edit), name = UiAutomationUtil.Name(edit);
            if (!(id.Contains("omnibox", StringComparison.OrdinalIgnoreCase) || id.Contains("address", StringComparison.OrdinalIgnoreCase) ||
                  id.Equals("urlbar-input", StringComparison.OrdinalIgnoreCase) || name.Contains("地址", StringComparison.OrdinalIgnoreCase) ||
                  name.Contains("Address", StringComparison.OrdinalIgnoreCase) || name.Contains("Search or enter", StringComparison.OrdinalIgnoreCase)))
                continue;
            var norm = NormalizeBrowserUrl(UiAutomationUtil.GetValue(edit));
            if (LooksLikeUrl(norm)) return norm;
        }
        return "";
    }

    private static string ReadUrlViaKeyboard()
    {
        var seq = ClipboardService.Sequence;
        NativeMethods.SendCtrl(NativeMethods.VK_L); Thread.Sleep(35); NativeMethods.SendCtrl(NativeMethods.VK_C);
        for (var i = 0; i < 14; i++)
        {
            Thread.Sleep(15);
            if (ClipboardService.Sequence == seq) continue;
            var t = NormalizeBrowserUrl(ClipboardService.ReadText());
            NativeMethods.SendKeyCombo((NativeMethods.VK_ESCAPE, false), (NativeMethods.VK_ESCAPE, true));
            return LooksLikeUrl(t) ? t : "";
        }
        NativeMethods.SendKeyCombo((NativeMethods.VK_ESCAPE, false), (NativeMethods.VK_ESCAPE, true));
        return "";
    }

    private static string ReadSelectedTabTitle(AutomationElement win)
    {
        foreach (var tab in UiAutomationUtil.FindAll(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem), 80))
            try { if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var p) && ((SelectionItemPattern)p).Current.IsSelected) return UiAutomationUtil.Name(tab); } catch { }
        return "";
    }

    internal static UiAutomationUtil.SelectionInfo GetSelectedText(AutomationElement win, IntPtr hwnd, out bool fresh)
    {
        var doc = UiAutomationUtil.FindDocument(win);
        fresh = false;
        if (NativeMethods.GetForegroundWindow() != hwnd) return new();
        var seq = ClipboardService.Sequence;
        NativeMethods.SendCtrl(NativeMethods.VK_C);
        for (var i = 0; i < 16; i++)
        {
            Thread.Sleep(15);
            if (ClipboardService.Sequence == seq) continue;
            fresh = true;
            var t = ClipboardService.ReadText();
            return !string.IsNullOrWhiteSpace(t) ? new() { Text = t, Container = doc } : new();
        }
        return new();
    }

    private static ResolvedResult? TryClipboardMedia(ForegroundApp app, string url, string title, bool quoteSpaces)
    {
        var files = ClipboardService.ReadFileDropList();
        if (files.Count > 0) return ResolvedResult.FromPaths(files, "clipboard-file", quoteSpaces);
        var media = ClipboardService.ExtractMediaUrlsFromHtml(ClipboardService.ReadHtml(), url).Where(u => u.StartsWith("http", StringComparison.OrdinalIgnoreCase)).Take(5).ToList();
        if (media.Count > 0)
        {
            var sb = new StringBuilder().AppendLine("[Web Media Path]").AppendLine($"URL: {url}");
            if (!string.IsNullOrWhiteSpace(title)) sb.AppendLine($"Title: {title}");
            foreach (var u in media) sb.AppendLine($"Media: {u}");
            return ResolvedResult.FromCapture(PathUtil.SaveWebCapture(sb.ToString(), title), "web-media", title);
        }
        return ClipboardService.HasImage() && ClipboardService.ReadImagePng() is { } png
            ? ResolvedResult.FromCapture(PathUtil.SaveCapturedImageBytes(png, "png", app.ProcessName), "captured-image", "") : null;
    }

    internal static ResolvedResult SaveSelection(string url, string title, UiAutomationUtil.SelectionInfo sel, ForegroundApp app, bool includeImage = false)
    {
        var html = ClipboardService.ReadHtml();
        var source = Regex.Match(html[..Math.Min(2048, html.Length)], @"(?im)^SourceURL:([^\r\n]+)").Groups[1].Value.Trim();

        var binding = WebSelectionReader.Capture(app, sel.Container, sel.Text, source, includeImage);
        var card = WebEvidence.Save(sel.Text, binding == null ? url : source, title, binding);
        return ResolvedResult.FromCapture(card, "web-selection", sel.Text, 30);
    }

    public static ResolvedResult SaveElement(WebElementInfo info)
    {
        var label = PathUtil.FirstNonEmpty(info.Name, info.Text, info.Title);
        return ResolvedResult.FromCapture(PathUtil.SaveWebCapture(info.ToMarkdown(), PathUtil.FirstNonEmpty(info.Title, info.Name)), "web-element", label, 36);
    }

    public static ResolvedResult SavePage(string url, string title) =>
        ResolvedResult.FromCapture(PathUtil.SaveWebCapture($"[Web Page]\nURL: {url}{(string.IsNullOrWhiteSpace(title) ? "" : $"\nTitle: {title}")}", title), "web-page", title);
}
