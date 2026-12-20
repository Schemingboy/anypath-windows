using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public static class ChatFileResolver
{
    private static readonly HashSet<string> ChatApps = new(StringComparer.OrdinalIgnoreCase) { "wechat", "weixin", "wechatappex", "qq", "qqnt", "tim" };
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", "cache", "temp", "tmp" };
    private static readonly Regex SizeRe = new(@"(?:^|\s)(\d+(?:\.\d+)?)\s*(TB|GB|MB|KB|B|T|G|M|K)(?![a-zA-Z0-9])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex UnavailableRe = new(@"(?:未下载|已过期|已失效|已撤回|已清理|not\s+downloaded|expired)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FileNameRe = new(@"\.(?:mp4|mov|mkv|avi|webm|mp3|wav|m4a|flac|png|jpe?g|gif|webp|pdf|md|txt|py|js|ts|json|zip|rar|7z|docx?|xlsx?|pptx?|exe|apk|dmg|iso)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DupSuffixRe = new(@"(?:\s*\(\d+\)|_\d+|-\d+)(?=\.[^.]+$)", RegexOptions.Compiled);

    public static CaptureResult? TryCaptureHovered(ForegroundApp app, bool quoteSpaces)
    {
        if (!ChatApps.Contains(app.ProcessName) || ParseFileCard(CollectNearbyTexts(app.Hwnd)) is not { } parsed) return null;
        return FindCandidates(parsed.Names, parsed.BinaryBytes, parsed.DecimalBytes, quoteSpaces);
    }

    private static List<string> CollectNearbyTexts(IntPtr hwnd)
    {
        var result = new List<string>();
        try
        {
            if (UiAutomationUtil.FromHandle(hwnd) is not { } win) return result;
            NativeMethods.GetCursorPos(out var pt);
            var cur = UiAutomationUtil.ElementAtPoint(pt.X, pt.Y);
            if (cur is null || UiAutomationUtil.ProcessId(cur) != UiAutomationUtil.ProcessId(win)) cur = System.Windows.Automation.AutomationElement.FocusedElement;
            for (var d = 0; d < 4 && cur is not null; d++, cur = UiAutomationUtil.Parent(cur))
            {
                if (UiAutomationUtil.Name(cur) is { Length: > 0 } n) result.Add(n);
                foreach (var el in UiAutomationUtil.FindAll(cur, System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition, 80))
                    if (UiAutomationUtil.Name(el) is { Length: > 0 } t) result.Add(t);
            }
        }
        catch { }
        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    public static (List<string> Names, long? BinaryBytes, long? DecimalBytes)? ParseFileCard(IReadOnlyList<string> texts)
    {
        var cleaned = texts.Select(t => (t ?? "").Trim()).Where(t => t.Length is > 0 and < 240).ToList();
        if (cleaned.Count == 0 || cleaned.Any(UnavailableRe.IsMatch)) return null;

        string? sizeLine = null; long? bin = null, dec = null;
        foreach (var line in cleaned)
        {
            if (line.Length > 90 || !char.IsDigit(line[0])) continue;
            var m = SizeRe.Match(line);
            if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)) continue;
            var pow = m.Groups[2].Value.ToUpperInvariant() switch { "B" => 0, "K" or "KB" => 1, "M" or "MB" => 2, "G" or "GB" => 3, "T" or "TB" => 4, _ => -1 };
            if (pow < 0) continue;
            double b = num * Math.Pow(1024, pow), d = num * Math.Pow(1000, pow);
            if (double.IsNaN(b) || double.IsInfinity(b) || b > long.MaxValue / 2) continue;
            bin = (long)b; dec = (long)d; sizeLine = line; break;
        }
        if (sizeLine is null) return null;

        var names = new List<string>();
        for (var i = 0; i < cleaned.Count; i++)
        {
            var line = cleaned[i];
            if (line == sizeLine || SizeRe.IsMatch(line) || !FileNameRe.IsMatch(line)) continue;
            names.Add(line);
            if (i > 0 && cleaned[i - 1].Length <= 80 && !FileNameRe.IsMatch(cleaned[i - 1]) && !SizeRe.IsMatch(cleaned[i - 1]))
                names.Add(cleaned[i - 1] + line);
        }
        names = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count == 0 ? null : (names, bin, dec);
    }

    public static string? FindDownloadedFile(IReadOnlyList<string> names, long? bin, long? dec, IEnumerable<string>? searchRoots = null, int timeoutMs = 1200)
        => FindCandidates(names, bin, dec, false, searchRoots, timeoutMs)?.Result?.OriginalPaths[0];

    public static CaptureResult? FindCandidates(IReadOnlyList<string> names, long? bin, long? dec, bool quote, IEnumerable<string>? searchRoots = null, int timeoutMs = 1200)
    {
        List<(string Path, DateTime Time)> exact = []; List<(string Path, DateTime Time, double Score)> fuzzy = [];
        var complete = PathUtil.WalkFiles(searchRoots ?? DefaultRoots(), SkipDirs, timeoutMs, 8000, file =>
        {
            var fn = Path.GetFileName(file);
            if (names.Any(n => fn.Equals(n, StringComparison.OrdinalIgnoreCase)) && SizeMatches(file, bin, dec)) { exact.Add((file, PathUtil.SafeLastWrite(file))); return exact.Count < 4; }
            var ext = Path.GetExtension(fn);
            if (ext.Length == 0 || !names.Any(n => n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) || !SizeMatches(file, bin, dec)) return true;
            var score = names.Max(n => Similarity(n, fn));
            if (score >= 0.62) fuzzy.Add((file, PathUtil.SafeLastWrite(file), score));
            return true;
        });
        var paths = exact.Count > 0 ? exact.Select(x => x.Path)
            : fuzzy.OrderByDescending(x => x.Score).Select(x => x.Path);
        var options = paths.Distinct(StringComparer.OrdinalIgnoreCase).Take(12)
            .Select(p => ResolvedResult.FromPaths([p], "chat-file", quote)).ToList();
        if (options.Count == 0) return null;
        var reason = !complete ? "搜索未完成，请核对附件" : exact.Count == 0 ? "文件名相似，请核对附件" : "文件名和大小匹配";
        return CaptureResult.Decide(options, reason, !complete || exact.Count == 0 || bin is null && dec is null);
    }

    private static bool SizeMatches(string file, long? bin, long? dec)
    {
        if (bin is null && dec is null) return true;
        try { var len = new FileInfo(file).Length; return new[] { bin, dec }.Any(e => e is > 0 && Math.Abs(len - e.Value) <= Math.Max(2048, e.Value / 200)); }
        catch { return false; }
    }

    private static double Similarity(string a, string b)
    {
        string sa = Path.GetFileNameWithoutExtension(DupSuffixRe.Replace(a, "")).ToLowerInvariant(), sb = Path.GetFileNameWithoutExtension(DupSuffixRe.Replace(b, "")).ToLowerInvariant();
        if (sa == sb) return 1.0;
        var max = Math.Max(sa.Length, sb.Length); if (max == 0) return 0;
        var common = 0; while (common < Math.Min(sa.Length, sb.Length) && sa[common] == sb[common]) common++;
        return sa.Contains(sb) || sb.Contains(sa) ? Math.Max((double)common / max, 0.85) : (double)common / max;
    }

    private static IEnumerable<string> DefaultRoots()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return [Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.Desktop), docs, Path.Combine(docs, "WeChat Files"), Path.Combine(docs, "xwechat_files"), Path.Combine(docs, "Tencent Files"), Path.Combine(docs, "QQ Files"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tencent"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tencent")];
    }
}
