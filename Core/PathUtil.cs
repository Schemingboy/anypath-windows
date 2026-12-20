using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AnyPath.Core;

public static class PathUtil
{
    public const int MaxCapturedFiles = 200;
    private static readonly Regex LineAnchorRe = new(@"#L(\d+)(?:-L?(\d+))?$", RegexOptions.Compiled);
    private static readonly Regex HttpRe = new(@"^https?://\S+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DriveRe = new(@"^[a-zA-Z]:[\\/]", RegexOptions.Compiled);
    private static readonly Regex FileUriRe = new(@"file://[^\s""'<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly object CaptureLock = new();

    public static string UnquotePath(string raw)
    {
        var s = (raw ?? "").Trim();
        return s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1].Replace("\\\"", "\"") : s;
    }

    public static string ExpandPath(string raw)
    {
        var t = UnquotePath(raw);
        return t.StartsWith("~/", StringComparison.Ordinal) || t.StartsWith(@"~\", StringComparison.Ordinal)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), t[2..]) : t;
    }

    public static string StripLineAnchor(string raw) => LineAnchorRe.Replace(UnquotePath(raw), "");

    public static (string Anchor, int? Start, int? End) ExtractLineAnchor(string raw)
    {
        var m = LineAnchorRe.Match(UnquotePath(raw));
        if (!m.Success || !int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) || s < 1)
            return ("", null, null);
        var e = s;
        if (m.Groups[2].Success && (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out e) || e < 1))
            return ("", null, null);
        if (e < s) (s, e) = (e, s);
        return (s == e ? $"#L{s}" : $"#L{s}-L{e}", s, e);
    }

    public static string? NormalizeFileUri(string raw)
    {
        if (!raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var u = new Uri(raw, UriKind.Absolute);
            if (!u.IsFile) return null;
            var p = Uri.UnescapeDataString(u.LocalPath);
            if (u.Host is not ("" or "localhost") && !p.StartsWith(@"\\", StringComparison.Ordinal))
                p = $@"\\{u.Host}{Uri.UnescapeDataString(u.AbsolutePath).Replace('/', '\\')}";
            return string.IsNullOrWhiteSpace(p) ? null : Path.GetFullPath(p);
        }
        catch { return null; }
    }

    public static List<string> ExtractExistingFileUrisFromHtml(string? html)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(html)) return found;
        foreach (Match m in FileUriRe.Matches(html))
        {
            var p = NormalizeFileUri(m.Value.TrimEnd(')', ';', ',', '"', '\''));
            if (p is not null && File.Exists(p) && !found.Contains(p, StringComparer.OrdinalIgnoreCase)) found.Add(p);
        }
        return found;
    }

    public static List<string>? IsDirectPathOrUrlLines(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(UnquotePath).Where(l => l.Length > 0).ToList();
        if (lines.Count is 0 or > 50) return null;
        var res = new List<string>(lines.Count);
        foreach (var l in lines)
        {
            if (l.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) { var p = NormalizeFileUri(l); if (p is null) return null; res.Add(p); }
            else if (HttpRe.IsMatch(l)) res.Add(l);
            else if (IsAbsolutePathLike(l)) { var e = ExpandPath(l); if (!File.Exists(e) && !Directory.Exists(e)) return null; res.Add(e); }
            else return null;
        }
        return res;
    }

    public static bool IsAbsolutePathLike(string text)
    {
        var s = UnquotePath(text);
        return DriveRe.IsMatch(s) || s.StartsWith(@"\\", StringComparison.Ordinal) || s.StartsWith(@"~\", StringComparison.Ordinal) || s.StartsWith("~/", StringComparison.Ordinal);
    }

    public static string FormatPaths(IEnumerable<string> paths, bool quoteSpaces) => string.Join(Environment.NewLine,
        paths.Select(r => r.Trim()).Where(i => i.Length > 0).Select(i =>
        {
            if (i.Length > 3 && i.EndsWith('\\') && !i.EndsWith(@":\", StringComparison.Ordinal)) i = i.TrimEnd('\\');
            return quoteSpaces && (i.Contains(' ') || i.IndexOfAny(['(', ')', '[', ']', '\'', '"', '&', ';']) >= 0) ? "\"" + i.Replace("\"", "\\\"") + "\"" : i;
        }));

    public static (int Start, int End)? FindLineRangeInFile(string filePath, string snippet, int maxBytes = 2 * 1024 * 1024)
    {
        var hits = FindLineRanges(filePath, snippet, maxBytes);
        return hits.Count == 1 ? hits[0] : null;
    }

    public static List<(int Start, int End)> FindLineRanges(string filePath, string snippet, int maxBytes = 2 * 1024 * 1024)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || new FileInfo(filePath).Length > maxBytes) return [];
            var content = ReadTextWithDetectedEncoding(filePath).Replace("\r\n", "\n").Replace('\r', '\n');
            var needle = (snippet ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n');
            if (string.IsNullOrWhiteSpace(needle)) return [];
            var pos = content.IndexOf(needle, StringComparison.Ordinal);
            if (pos < 0 && needle.Trim() is { Length: >= 4 } stripped) { pos = content.IndexOf(stripped, StringComparison.Ordinal); needle = stripped; }
            if (pos < 0) return [];
            List<(int, int)> hits = [];
            var extra = needle.AsSpan().Count('\n');
            var line = 1;
            var previous = 0;
            while (pos >= 0 && hits.Count < 32)
            {
                line += content.AsSpan(previous, pos - previous).Count('\n');
                if (hits.Count == 0 || hits[^1].Item1 != line) hits.Add((line, line + extra));
                previous = pos;
                pos = content.IndexOf(needle, pos + 1, StringComparison.Ordinal);
            }
            return hits;
        }
        catch { return []; }
    }

    public static string ReadTextWithDetectedEncoding(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[fs.Length];
        int read = 0, n;
        while (read < b.Length && (n = fs.Read(b, read, b.Length - read)) > 0) read += n;
        if (read >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, read - 3);
        if (read >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, read - 2);
        if (read >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, read - 2);
        return Encoding.UTF8.GetString(b, 0, read);
    }

    public static string FormatFileWithLines(string p, (int Start, int End)? r) =>
        r is null ? p : r.Value.Start == r.Value.End ? $"{p}#L{r.Value.Start}" : $"{p}#L{r.Value.Start}-L{r.Value.End}";

    public static string HumanSize(long bytes)
    {
        double s = Math.Max(0, bytes);
        foreach (var u in new[] { "B", "KB", "MB", "GB", "TB" }) { if (s < 1024 || u == "TB") return u == "B" ? $"{bytes} B" : $"{s:0.0} {u}"; s /= 1024; }
        return $"{bytes} B";
    }

    public static string SafeName(string p) => Path.GetFileName((p ?? "").TrimEnd('\\', '/')) is { Length: > 0 } n ? n : (p ?? "");

    public static string SafeSlice(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || maxLen <= 0) return "";
        if (text.Length <= maxLen) return text;
        var len = char.IsHighSurrogate(text[maxLen - 1]) ? maxLen - 1 : maxLen;
        return len > 0 ? text[..len] : "";
    }

    public static string SafeSliceEnd(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || maxLen <= 0) return "";
        if (text.Length <= maxLen) return text;
        var start = text.Length - maxLen;
        if (char.IsLowSurrogate(text[start])) start++;
        return start < text.Length ? text[start..] : "";
    }

    public static string Shorten(string? text, int max)
    {
        var one = string.Join(" ", (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return one.Length <= max ? one : SafeSlice(one, Math.Max(1, max - 1)) + "…";
    }

    public static string FirstNonEmpty(params string?[] v) => v.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";
    public static DateTime SafeLastWrite(string p) { try { return File.GetLastWriteTimeUtc(p); } catch { return DateTime.MinValue; } }

    public static string CleanSlug(string? raw, int maxLen = 24, string fallback = "item")
    {
        var c = Regex.Replace(Regex.Replace(raw ?? "", @"[\r\n\t/\\:*?""<>|#]+", " ").Trim(), @"\s+", "_").Trim('.', '_', '-');
        c = SafeSlice(c, maxLen).TrimEnd('.', '_', '-');
        return c.Length == 0 ? fallback : c;
    }

    public static string SanitizeMetaField(string? raw) =>
        string.Join(" ", (raw ?? "").Replace("|", "·").Replace("-->", "—>").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string WriteCaptureAtomic(string prefix, string? slug, string ext, string? captureDir, int maxLen, string fallback, byte[] bytes)
    {
        var dir = captureDir ?? AppPaths.CaptureDir;
        Directory.CreateDirectory(dir);
        var e = (ext ?? "txt").TrimStart('.').ToLowerInvariant();
        if (e.Length == 0) e = "txt";
        var baseName = $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}_{CleanSlug(slug, maxLen, fallback)}";
        lock (CaptureLock)
        {
            for (var n = 1; n < 10_000; n++)
            {
                var path = Path.Combine(dir, n == 1 ? $"{baseName}.{e}" : $"{baseName}_{n}.{e}");
                try { using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) fs.Write(bytes); }
                catch (IOException) when (File.Exists(path)) { continue; }
                // Without an NTFS ownership marker the file must never be auto-deleted.
                try { File.WriteAllBytes(path + Marker, System.Security.Cryptography.SHA256.HashData(bytes)); }
                catch (Exception ex) { AppPaths.Log("capture marker: " + ex.Message); }
                return path;
            }
        }
        throw new IOException("无法分配唯一的捕获文件名。");
    }

    public static string SaveCapturedText(string text, string appName, string windowTitle, IReadOnlyList<string>? ctx = null, string? captureDir = null, TextCaptureOrigin? origin = null)
    {
        var app = SanitizeMetaField(appName);
        var win = SanitizeMetaField(windowTitle);
        var originMeta = origin is null ? "" : $" | Method: {SanitizeMetaField(origin.Method)} | Locator: {SanitizeMetaField(origin.Locator)} | Context: {SanitizeMetaField(origin.ContextQuality)}";
        var header = $"<!-- AnyPath Text | App: {app}{(win.Length == 0 ? "" : $" | Window: {win}")} | Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}{originMeta} -->\n\n";
        var body = ctx is { Count: > 0 }
            ? $"## Selected\n\n{text}\n\n## Surrounding Context\n\n{string.Join("\n", ctx.Select(l => "- " + l))}\n"
            : text + "\n";
        return WriteCaptureAtomic("text", appName, "md", captureDir, 24, "text", new UTF8Encoding(false).GetBytes(header + body));
    }

    public static string SaveCapturedImageBytes(byte[] bytes, string ext, string appName, string? captureDir = null) =>
        WriteCaptureAtomic("img", appName, ext, captureDir, 24, "image", bytes);

    public static string SaveWebCapture(string content, string? label, string? captureDir = null) =>
        WriteCaptureAtomic("web", label, "md", captureDir, 28, "page", new UTF8Encoding(false).GetBytes(content.TrimEnd() + "\n"));

    private const string Marker = ":AnyPath.sha256";

    internal static bool HasMarker(FileInfo file)
    {
        try { return !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && new FileInfo(file.FullName + Marker).Length == 32; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static void DeleteOwned(string path, string root, HashSet<string> live)
    {
        if (live.Contains(path) || !IsInsideDirectory(path, root)) return;
        try
        {
            if (!Path.GetDirectoryName(path)!.Equals(root, StringComparison.OrdinalIgnoreCase)) return;
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return;
            var expected = File.ReadAllBytes(path + Marker);
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Delete);
            if (System.Security.Cryptography.SHA256.HashData(file).SequenceEqual(expected)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void PruneCaptureDir(string? captureDir = null, int keep = MaxCapturedFiles)
        => HistoryStore.Cleanup(captureDir ?? AppPaths.CaptureDir, [], keep);

    public static bool IsInsideDirectory(string path, string directory)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(directory).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return full.Length > root.Length && full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool WalkFiles(IEnumerable<string> roots, IReadOnlySet<string> skipDirs, int timeoutMs, int maxDirs, Func<string, bool> onFile)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        foreach (var root in roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var q = new Queue<string>(); q.Enqueue(root);
            for (var visited = 0; q.Count > 0 && Environment.TickCount64 < deadline && visited < maxDirs; visited++)
            {
                try
                {
                    var dir = q.Dequeue();
                    foreach (var f in Directory.EnumerateFiles(dir))
                        if (Environment.TickCount64 >= deadline || !onFile(f)) return false;
                    foreach (var sub in Directory.EnumerateDirectories(dir)) if (!skipDirs.Contains(Path.GetFileName(sub))) q.Enqueue(sub);
                }
                catch { }
            }
            if (q.Count > 0) return false;
        }
        return true;
    }
}
