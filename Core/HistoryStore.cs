using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AnyPath.Core;

public sealed class EnrichedItem
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("ref")] public string Ref { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "file";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("short_path")] public string ShortPath { get; set; } = "";
    [JsonPropertyName("card_path")] public string CardPath { get; set; } = "";
    [JsonPropertyName("card_paths")] public List<string> CardPaths { get; set; } = [];
    [JsonPropertyName("real_path")] public string RealPath { get; set; } = "";
    [JsonPropertyName("original_paths")] public List<string> OriginalPaths { get; set; } = [];
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("missing_count")] public int MissingCount { get; set; }
    [JsonPropertyName("line_anchor")] public string LineAnchor { get; set; } = "";
    [JsonPropertyName("line_start")] public int? LineStart { get; set; }
    [JsonPropertyName("line_end")] public int? LineEnd { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = "";
    [JsonPropertyName("excerpt")] public string Excerpt { get; set; } = "";
    [JsonPropertyName("full_content")] public string FullContent { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("domain")] public string Domain { get; set; } = "";
    [JsonPropertyName("selector")] public string Selector { get; set; } = "";
    [JsonPropertyName("xpath")] public string XPath { get; set; } = "";
    [JsonPropertyName("locator")] public string Locator { get; set; } = "";
    [JsonPropertyName("media_urls")] public List<string> MediaUrls { get; set; } = [];
    [JsonPropertyName("size_human")] public string SizeHuman { get; set; } = "";
    [JsonPropertyName("exists")] public bool Exists { get; set; }
    [JsonPropertyName("is_image")] public bool IsImage { get; set; }
    [JsonPropertyName("is_media")] public bool IsMedia { get; set; }
    [JsonPropertyName("image_path")] public string ImagePath { get; set; } = "";
    [JsonPropertyName("has_detail")] public bool HasDetail { get; set; }
}

public static class HistoryStore
{
    public static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".heic", ".tif", ".tiff", ".svg" };
    public static readonly HashSet<string> MediaExts = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v", ".flv", ".mp3", ".wav", ".m4a", ".flac", ".aac", ".wma", ".opus" };
    private static readonly HashSet<string> TextPreviewExts = new(StringComparer.OrdinalIgnoreCase) { ".md", ".txt", ".json", ".py", ".js", ".ts", ".tsx", ".jsx", ".yaml", ".yml", ".log", ".go", ".rs", ".java", ".c", ".h", ".cpp", ".hpp", ".cs", ".sh", ".ps1", ".psm1", ".css", ".scss", ".html", ".xml", ".toml", ".ini", ".conf", ".sql", ".rb", ".php", ".swift", ".kt", ".csv", ".vue", ".svelte" };
    private static readonly Regex TextMetaRe = new(@"^<!--\s*AnyPath Text\s*\|\s*App:\s*(?<app>[^|]+?)(?:\s*\|\s*Window:\s*(?<window>.+?))?(?:\s*\|\s*Time:\s*(?<time>[^>]+?))?\s*-->", RegexOptions.Compiled);
    private static readonly Regex RefIndexRe = new(@"^#?(\d+)$", RegexOptions.Compiled);
    private static readonly object Sync = new();
    private static long _idSeq, _revision;

    public static long Revision => Interlocked.Read(ref _revision);
    public static event Action? Changed;
    internal static Func<string[]>? ProtectedPaths { get; set; }
    public static string NextId() => $"ap-{DateTime.UtcNow.Ticks}-{Interlocked.Increment(ref _idSeq)}";
    public static string ExpandPath(string raw) => PathUtil.ExpandPath(PathUtil.StripLineAnchor(raw));

    public static List<HistoryRecord> LoadRawRecords(int limit = 200, string? historyFile = null)
    {
        lock (Sync)
        {
            var file = historyFile ?? AppPaths.HistoryFile;
            if (!File.Exists(file)) return [];
            try { return JsonSerializer.Deserialize<List<HistoryRecord>>(File.ReadAllText(file))?.Take(Math.Max(1, limit)).Where(r => !string.IsNullOrWhiteSpace(r.Text)).ToList() ?? []; }
            catch (Exception ex) { AppPaths.Log($"history load: {ex.Message}"); return []; }
        }
    }

    public static void SaveRawRecords(IReadOnlyList<HistoryRecord> records, string? historyFile = null)
    {
        lock (Sync)
        {
            var file = historyFile ?? AppPaths.HistoryFile;
            AppPaths.Ensure();
            var tmp = file + $".tmp.{Environment.ProcessId}.{Guid.NewGuid():N}";
            File.WriteAllText(tmp, JsonSerializer.Serialize(records, AppConfig.JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, file, true);
            if (historyFile is null) Interlocked.Increment(ref _revision);
        }
        if (historyFile is null) Changed?.Invoke();
    }

    public static List<string> AddRecord(HistoryRecord record, int maxHistory, string? historyFile = null, string? captureDir = null)
    {
        lock (Sync)
        {
            var history = new LinkedList<HistoryRecord>(LoadRawRecords(maxHistory, historyFile));
            var obsolete = DeduplicateHistoryInsert(history, record, maxHistory, captureDir);
            SaveRawRecords(history.ToList(), historyFile);
            return obsolete;
        }
    }

    internal static void Cleanup(string root, List<string> obsolete, int keep = PathUtil.MaxCapturedFiles)
    {
        lock (Sync)
        {
            // A failed history read must prevent cleanup.
            var history = File.Exists(AppPaths.HistoryFile)
                ? JsonSerializer.Deserialize<List<HistoryRecord>>(File.ReadAllText(AppPaths.HistoryFile))
                : [];
            if (history is null) return;
            var live = history.SelectMany(r => (r.CardPaths ?? []).Concat(r.OriginalPaths ?? []).Concat(r.Text.Split('\n')))
                .Select(ExpandPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (ProtectedPaths != null) live.UnionWith(ProtectedPaths());
            foreach (var p in obsolete) PathUtil.DeleteOwned(p, root, live);
            var files = new DirectoryInfo(root).GetFiles();
            if (files.Length <= keep) return;
            foreach (var f in files.Where(PathUtil.HasMarker).OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
                PathUtil.DeleteOwned(f.FullName, root, live);
        }
    }

    public static bool DeleteRecordById(string id, string? historyFile = null)
    {
        lock (Sync)
        {
            var file = historyFile ?? AppPaths.HistoryFile;
            var records = LoadRawRecords(200, file);
            var remaining = records.Where(r => r.Id != id).ToList();
            if (remaining.Count == records.Count) return false;
            SaveRawRecords(remaining, historyFile);
            return true;
        }
    }

    public static void ClearAllRecords(string? historyFile = null) => SaveRawRecords([], historyFile);

    public static (string AppName, string WindowTitle, string Body, string Selected) ExtractSelectedText(string raw)
    {
        var body = (raw ?? "").Replace("\r\n", "\n");
        if (NoteEvidence.Extract(body, out var exact)) return ("Obsidian", "", body, exact);
        string app = "", win = "";
        var m = TextMetaRe.Match(body);
        if (m.Success) { app = m.Groups["app"].Value.Trim(); win = m.Groups["window"].Value.Trim(); body = body[(m.Index + m.Length)..].TrimStart(); }
        var sel = body.Trim();
        if (body.StartsWith("## Selected\n", StringComparison.Ordinal) && body.IndexOf("\n## Surrounding Context", StringComparison.Ordinal) is >= 0 and var cut)
            sel = body["## Selected\n".Length..cut].Trim();
        return (app, win, body, sel);
    }

    public static string CapturedTextSignature(string pathStr)
    {
        if (string.IsNullOrWhiteSpace(pathStr)) return "";
        try
        {
            var p = ExpandPath(pathStr);
            if (!File.Exists(p) || new FileInfo(p).Length > 256_000) return "";
            var sel = ExtractSelectedText(File.ReadAllText(p, Encoding.UTF8)).Selected;
            return Path.GetFileName(p).Contains("_Obsidian_", StringComparison.Ordinal) ? p : sel;
        }
        catch { return ""; }
    }

    public static List<string> DeduplicateHistoryInsert(LinkedList<HistoryRecord> history, HistoryRecord entry, int maxHistory, string? captureDir = null)
    {
        var cap = Math.Max(1, maxHistory);
        var root = captureDir ?? AppPaths.CaptureDir;
        var entrySig = entry.Source == "captured-text" ? CapturedTextSignature(entry.Text) : "";
        var entryReal = ExpandPath(entry.Text);
        List<HistoryRecord> kept = [], dropped = [];
        foreach (var ex in history)
        {
            if (ex.Text == entry.Text || (entrySig.Length > 0 && ex.Source == "captured-text" && CapturedTextSignature(ex.Text) == entrySig)) dropped.Add(ex);
            else kept.Add(ex);
        }
        history.Clear();
        history.AddFirst(entry);
        foreach (var it in kept) { if (history.Count < cap) history.AddLast(it); else dropped.Add(it); }

        var live = history.Select(h => ExpandPath(h.Text)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var obsolete = new List<string>();
        foreach (var d in dropped)
        {
            var p = ExpandPath(d.Text);
            if (p.Length > 0 && !p.Equals(entryReal, StringComparison.OrdinalIgnoreCase) && !live.Contains(p) &&
                File.Exists(p) && PathUtil.IsInsideDirectory(p, root) && !obsolete.Contains(p, StringComparer.OrdinalIgnoreCase))
                obsolete.Add(p);
        }
        return obsolete;
    }

    public static List<EnrichedItem> ListEnrichedItems(int limit = 100, string category = "all", string query = "", string? historyFile = null)
    {
        var recs = LoadRawRecords(200, historyFile);
        if ((string.IsNullOrWhiteSpace(category) || category == "all") && string.IsNullOrWhiteSpace(query))
            recs = recs.Take(Math.Max(1, limit)).ToList();
        return FilterItems(recs.Select((r, i) => EnrichRecord(r, i + 1)).ToList(), limit, category, query);
    }

    public static List<EnrichedItem> FilterItems(IReadOnlyList<EnrichedItem> items, int limit, string category, string query)
    {
        IEnumerable<EnrichedItem> seq = items;
        if (!string.IsNullOrWhiteSpace(category) && category != "all")
            seq = category == "media" ? seq.Where(i => i.IsMedia) : seq.Where(i => i.Category == category);
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length > 0)
            seq = seq.Where(i => string.Join(" ", i.Ref, i.Title, i.Subtitle, i.Excerpt, i.RealPath, string.Join(" ", i.OriginalPaths), i.Url, i.Selector, i.XPath, i.ShortPath, i.FullContent).ToLowerInvariant().Contains(q));
        return seq.Take(Math.Max(1, limit)).ToList();
    }

    public static Dictionary<string, int> Counts(IReadOnlyList<EnrichedItem> items) => new()
    {
        ["all"] = items.Count, ["web"] = items.Count(i => i.Category == "web"), ["image"] = items.Count(i => i.Category == "image"),
        ["media"] = items.Count(i => i.IsMedia), ["text"] = items.Count(i => i.Category == "text"), ["file"] = items.Count(i => i.Category == "file")
    };

    public static EnrichedItem? ResolveItemRef(string reference, string? historyFile = null)
    {
        var items = ListEnrichedItems(200, "all", "", historyFile);
        if (items.Count == 0) return null;
        var clean = (reference ?? "").Trim();
        if (clean.Length == 0 || clean.ToLowerInvariant() is "latest" or "last" or "recent") return items[0];
        var m = RefIndexRe.Match(clean);
        if (m.Success) return int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) ? items.FirstOrDefault(i => i.Index == idx) : null;
        var exact = items.FirstOrDefault(i => i.Id == clean);
        return exact is not null || clean.StartsWith("ap-", StringComparison.OrdinalIgnoreCase) ? exact : FilterItems(items, 1, "all", clean).FirstOrDefault();
    }

    public static EnrichedItem EnrichRecord(HistoryRecord rec, int index)
    {
        var firstCard = ExpandPath(rec.CardPaths?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? "");
        var firstOrig = ExpandPath(rec.OriginalPaths?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? "");
        var recText = rec.Text ?? "";
        var rawFirst = recText.Split('\n').FirstOrDefault()?.Trim() ?? "";
        var (anchor, lineStart, lineEnd) = PathUtil.ExtractLineAnchor(rawFirst);
        var firstTextLine = ExpandPath(rawFirst);
        var realPath = firstOrig.Length > 0 ? firstOrig : (firstCard.Length > 0 && File.Exists(firstCard) ? firstCard : (PathUtil.IsAbsolutePathLike(firstTextLine) ? firstTextLine : ""));
        var allOrig = (rec.OriginalPaths ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(ExpandPath).ToList();
        if (allOrig.Count == 0 && recText.Contains('\n'))
        {
            var cands = recText.Split('\n').Select(PathUtil.UnquotePath).Where(PathUtil.IsAbsolutePathLike).Select(ExpandPath).ToList();
            if (cands.Count > 1) allOrig = cands;
        }

        var isMulti = allOrig.Count > 1;
        var cat = isMulti ? "file" : rec.Source.StartsWith("web-", StringComparison.Ordinal) ? "web" : rec.Source == "captured-text" ? "text"
            : rec.Source == "active-media" || MediaExts.Contains(Path.GetExtension(realPath)) ? "media"
            : rec.Source is "captured-image" or "clipboard-media-path" || ImageExts.Contains(Path.GetExtension(realPath)) ? "image" : "file";
        var missing = isMulti ? allOrig.Count(p => !File.Exists(p) && !Directory.Exists(p)) : (realPath.Length == 0 || File.Exists(realPath) || Directory.Exists(realPath) ? 0 : 1);

        var item = new EnrichedItem
        {
            Index = index, Ref = $"#{index}", Id = rec.Id, Category = cat, Source = rec.Source, Timestamp = rec.Timestamp, Label = rec.Label,
            ShortPath = recText, CardPath = firstCard, CardPaths = rec.CardPaths ?? (firstCard.Length > 0 ? [firstCard] : []),
            RealPath = realPath, OriginalPaths = allOrig.Count > 0 ? allOrig : (realPath.Length > 0 ? [realPath] : []),
            FileCount = allOrig.Count > 0 ? allOrig.Count : (realPath.Length > 0 ? 1 : 0), MissingCount = missing,
            LineAnchor = anchor, LineStart = lineStart, LineEnd = lineEnd, Title = rec.Label,
            Exists = isMulti ? missing == 0 : (realPath.Length > 0 && (File.Exists(realPath) || Directory.Exists(realPath))),
            IsMedia = cat == "media" || rec.Source == "web-media"
        };

        var contentFile = firstCard.Length > 0 && File.Exists(firstCard) ? firstCard : (realPath.Length > 0 && File.Exists(realPath) ? realPath : "");
        if (cat == "web" && contentFile.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) PopulateWeb(item, contentFile, rec.Label);
        else if (cat == "text" && contentFile.Length > 0) PopulateText(item, contentFile, rec.Label);
        else if (cat == "image" && !isMulti && (File.Exists(realPath) ? realPath : contentFile) is { Length: > 0 } img && File.Exists(img))
        {
            item.IsImage = true; item.ImagePath = img; item.Exists = true;
            item.Title = Path.GetFileName(img); item.Subtitle = Path.GetDirectoryName(img) ?? "";
            try { item.SizeHuman = PathUtil.HumanSize(new FileInfo(img).Length); } catch { }
        }
        else PopulateFile(item, allOrig, isMulti, realPath.Length > 0 ? realPath : contentFile, anchor, lineStart, lineEnd, rec.Label);

        item.HasDetail = item.FullContent.Length > 0 || item.Selector.Length > 0 || item.Url.Length > 0 || item.RealPath.Length > 0;
        return item;
    }

    private static void PopulateWeb(EnrichedItem item, string file, string fallback)
    {
        try
        {
            item.FullContent = File.ReadAllText(file, Encoding.UTF8);
            string title = "", excerpt = "";
            var citation = WebEvidence.Extract(item.FullContent, out var quote);
            if (citation) excerpt = PathUtil.SafeSlice(quote, 200);
            // Only the generated URL and title belong to the web metadata.
            foreach (var s in item.FullContent.Split('\n').Select(l => l.Trim()))
            {
                if (citation && s.StartsWith("捕获于 ")) break;
                if (s.StartsWith("URL:")) { item.Url = s[4..].Trim(); if (Uri.TryCreate(item.Url, UriKind.Absolute, out var u)) item.Domain = u.Host; }
                else if (s.StartsWith("Title:")) title = s[6..].Trim();
                else if (s.StartsWith("Selector:")) item.Selector = s[9..].Trim();
                else if (s.StartsWith("XPath:")) item.XPath = s[6..].Trim();
                else if (s.StartsWith("Locator:")) item.Locator = s[8..].Trim();
                else if (s.StartsWith("Media:")) item.MediaUrls.Add(s[6..].Trim());
                else if (s.StartsWith("Text:")) excerpt = s[5..].Trim();
            }
            var primary = item.Source == "web-element"
                ? PathUtil.FirstNonEmpty(excerpt, title, item.Domain, fallback)
                : PathUtil.FirstNonEmpty(title, excerpt, item.Domain, fallback);
            item.Title = primary;
            item.Subtitle = item.Source == "web-element" && !string.IsNullOrWhiteSpace(title) && !title.Equals(primary, StringComparison.OrdinalIgnoreCase)
                ? (item.Domain.Length > 0 ? $"{item.Domain} · {title}" : title)
                : PathUtil.FirstNonEmpty(item.Domain, item.Url);
            item.Excerpt = PathUtil.FirstNonEmpty(excerpt, item.Selector, item.Url);
        }
        catch { }
    }

    private static void PopulateText(EnrichedItem item, string file, string fallback)
    {
        try
        {
            var (app, win, body, sel) = ExtractSelectedText(File.ReadAllText(file, Encoding.UTF8));
            item.FullContent = body;
            var clean = string.Join(" ", sel.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            item.Title = clean.Length > 0 ? PathUtil.SafeSlice(clean, 44) : fallback;
            item.Subtitle = win.Length > 0 ? $"{app} · {win}" : app;
            item.Excerpt = PathUtil.SafeSlice(clean, 180);
        }
        catch { }
    }

    private static void PopulateFile(EnrichedItem item, List<string> allOrig, bool isMulti, string target, string anchor, int? ls, int? le, string fallback)
    {
        if (isMulti)
        {
            item.Title = PathUtil.FirstNonEmpty(fallback, $"{PathUtil.SafeName(allOrig[0])} 等 {allOrig.Count} 个文件");
            item.Subtitle = $"{allOrig.Count} 个文件 · {Path.GetDirectoryName(allOrig[0])}";
            item.SizeHuman = $"{allOrig.Count} 项"; item.Excerpt = string.Join(", ", allOrig.Take(6).Select(PathUtil.SafeName));
            return;
        }
        if (target.Length == 0) { if (string.IsNullOrWhiteSpace(item.Title)) item.Title = fallback; return; }
        item.Title = PathUtil.SafeName(target) + anchor; item.Subtitle = Path.GetDirectoryName(target) ?? "";
        if (Directory.Exists(target)) { item.SizeHuman = "文件夹"; item.Exists = true; return; }
        if (!File.Exists(target)) return;
        item.Exists = true;
        long len = 0; try { len = new FileInfo(target).Length; item.SizeHuman = PathUtil.HumanSize(len); } catch { }
        try
        {
            if (ls is not null && len is > 0 and <= 2 * 1024 * 1024)
            {
                var text = PathUtil.ReadTextWithDetectedEncoding(target).Replace("\r\n", "\n").Replace('\r', '\n');
                if (len <= 64_000) item.FullContent = text;
                var lines = text.Split('\n');
                var lo = Math.Clamp(ls.Value - 1, 0, lines.Length);
                var hi = Math.Clamp(le ?? ls.Value, lo, lines.Length);
                if (lo < hi) item.Excerpt = PathUtil.SafeSlice(string.Join(" ", lines[lo..hi].Select(l => l.Trim()).Where(l => l.Length > 0)), 160);
            }
            else if (TextPreviewExts.Contains(Path.GetExtension(target)) && len is > 0 and <= 64_000)
            {
                item.FullContent = PathUtil.ReadTextWithDetectedEncoding(target);
                item.Excerpt = PathUtil.SafeSlice(string.Join(" ", item.FullContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), 160);
            }
        }
        catch { }
    }
}
