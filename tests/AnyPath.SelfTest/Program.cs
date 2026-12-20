using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Windows.Input;
using AnyPath.Capture;
using AnyPath.Core;
using AnyPath.Web;

var testRoot = Path.Combine(Path.GetTempPath(), "AnyPath.SelfTest-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("ANYPATH_DATA_ROOT", Path.Combine(testRoot, "data"));
Environment.SetEnvironmentVariable("ANYPATH_CONFIG_ROOT", Path.Combine(testRoot, "config"));
var failures = new List<string>();
var checks = 0;

void Check(bool cond, string name, string? detail = null) { checks++; if (!cond) failures.Add(detail is null ? name : $"{name}: {detail}"); }
void Eq<T>(T actual, T expected, string name) { checks++; if (!EqualityComparer<T>.Default.Equals(actual, expected)) failures.Add($"{name}: expected [{expected}], got [{actual}]"); }

Console.WriteLine("AnyPath self-test (functional + formal invariant verification)");

// === I1 & I2: Shortcut domain completeness, round-trip, Ctrl+F, NumPad bijection ===
var hotkey = Shortcut.Parse("ctrl+2");
Eq(hotkey.Label, "Ctrl+2", "shortcut label");
Eq(hotkey.VirtualKey, 0x32u, "shortcut VK");
Eq(hotkey.Spec, "ctrl+2", "shortcut spec");
Eq(Shortcut.Parse("alt+shift+c").Label, "Alt+Shift+C", "shifted label");
Eq(Shortcut.Parse("f6").Label, "F6", "function key label");
try { Shortcut.Parse("2"); Check(false, "I2 plain key rejected"); } catch { checks++; }

// Exhaustive check over all a-z (including CE-1a: ctrl+f!), 0-9, f1-f24, num0-num9
var allLettersOk = true;
for (var c = 'a'; c <= 'z'; c++)
{
    var s = Shortcut.Parse($"ctrl+{c}");
    var rt = Shortcut.Parse(s.Spec);
    if (rt != s || s.Spec != $"ctrl+{c}" || s.Label != $"Ctrl+{char.ToUpperInvariant(c)}") allLettersOk = false;
}
Check(allLettersOk, "I1 exhaustive a-z parse & round-trip (incl. ctrl+f)");
for (var n = 1; n <= 24; n++) Eq(Shortcut.Parse($"f{n}").Label, $"F{n}", $"I1/I2 f{n}");
Check(Shortcut.TryFromKeyEvent(Key.NumPad0, ModifierKeys.Control, out var num0, out _) && num0?.Spec == "ctrl+num0", "I1 CE-1b numpad bijection");
Eq(Shortcut.Parse("ctrl+num0"), num0, "I1 num0 parse == TryFromKeyEvent");

// === I4, I5, I6, I8: Paths, Line Anchors, Containment, Surrogates, Concurrency ===
Eq(PathUtil.NormalizeFileUri("file:///C:/Users/Test/My%20File.txt"), @"C:\Users\Test\My File.txt", "file URI");
Eq(PathUtil.NormalizeFileUri("file://server/share/My%20File.txt"), @"\\server\share\My File.txt", "UNC URI");
Check(PathUtil.FormatPaths([@"C:\a\demo.mp4", @"C:\a\my video (1).mp4"], true).Contains("\"C:\\a\\my video (1).mp4\""), "path quoting");

// CE-4: reversed line anchor normalization
var revAnchor = PathUtil.ExtractLineAnchor(@"C:\foo.cs#L10-L5");
Eq(revAnchor.Start, 5, "I4 CE-4 reversed anchor start");
Eq(revAnchor.End, 10, "I4 CE-4 reversed anchor end");
Eq(revAnchor.Anchor, "#L5-L10", "I4 CE-4 anchor matches normalized range");

// I5: directory containment prevents sibling prefix & traversal
Check(PathUtil.IsInsideDirectory(@"C:\cap\a.md", @"C:\cap"), "I5 inside dir");
Check(!PathUtil.IsInsideDirectory(@"C:\cap2\a.md", @"C:\cap"), "I5 sibling prefix rejected");
Check(!PathUtil.IsInsideDirectory(@"C:\cap\..\evil.md", @"C:\cap"), "I5 parent traversal rejected");
Check(!PathUtil.IsInsideDirectory(@"C:\cap", @"C:\cap"), "I5 self dir rejected");

// CE-6a: UTF-16 surrogate pair safety
var emojiStr = "12345678901234567890123😀tail";
var slug = PathUtil.CleanSlug(emojiStr, 24);
Check(!char.IsHighSurrogate(slug[^1]) && !char.IsLowSurrogate(slug[0]), "I6 CE-6a CleanSlug no lone surrogate", slug);

var temp = Path.Combine(testRoot, "tmp");
Directory.CreateDirectory(temp);
var code = Path.Combine(temp, "demo.py");
File.WriteAllText(code, "import os\n\ndef add(a, b):\n    return a + b\n\nprint(add(1, 2))\n");
var range = PathUtil.FindLineRangeInFile(code, "def add(a, b):\n    return a + b");
Eq(range, (3, 4), "multi-line anchor");
Eq(PathUtil.FormatFileWithLines(code, range), code + "#L3-L4", "anchor format");

// CE-8: classic CR-only line endings
var crFile = Path.Combine(temp, "cr.txt");
File.WriteAllText(crFile, "line1\rline2\rline3\rline4");
Eq(PathUtil.FindLineRangeInFile(crFile, "line2\rline3"), (2, 3), "I8 CE-8 CR-only line endings");

// === I20: Text context ===
var chat = new[]
{
    new UiTextItem("消息1：明天开会"), new UiTextItem("消息2：几点开始？"), new UiTextItem("消息2：几点开始？"),
    new UiTextItem("消息3：下午三点在会议室A"), new UiTextItem("消息4：收到，我会带上方案"), new UiTextItem("消息5：顺便把PPT也发群里")
};
var context = TextContextExtractor.SliceSurroundingContext(chat, "下午三点在会议室A", 12, 15);
var idxBefore = context.IndexOf("[Text] 消息2：几点开始？");
var idxSel = context.IndexOf("[Selected] 消息3：下午三点在会议室A");
var idxAfter = context.IndexOf("[Text] 消息4：收到，我会带上方案");
Check(idxBefore >= 0 && idxSel > idxBefore && idxAfter > idxSel, "I20 chronological before < selected < after", string.Join(" | ", context));
Eq(TextContextExtractor.SliceSurroundingContext(chat, "完全不存在的另一段话").Count, 0, "unmatched context is empty");
var clippedContext = TextContextExtractor.SliceSurroundingContext(
    [new UiTextItem("前面的上下文"), new UiTextItem("选中的核心句子"), new UiTextItem("后面的上下文")],
    "选中的核心句子", 600, 600, 40, 20);
Check(clippedContext.Contains(TextContextExtractor.ContextTruncationMarker), "I20 truncation marker is explicit", string.Join(" | ", clippedContext));

// === I21: Chat card parsing ===
var card = ChatFileResolver.ParseFileCard(["产品经理", "架构设计方案.pdf", "2.5M"]);
Check(card is not null && card.Value.Names.Contains("架构设计方案.pdf"), "chat card parsed");
Check(ChatFileResolver.ParseFileCard(["archive.zip", "12.4 MB 未下载"]) is null, "unfinished card ignored (inline)");
Check(ChatFileResolver.ParseFileCard(["archive.zip", "12.4 MB", "未下载"]) is null, "I21 CE-21a separate status node ignored");
var dlDir = Path.Combine(temp, "dl"); Directory.CreateDirectory(dlDir);
File.WriteAllBytes(Path.Combine(dlDir, "README"), new byte[1024]);
Check(ChatFileResolver.FindDownloadedFile(["README.pdf"], 1024, 1024, [dlDir]) is null, "I21 CE-21b extensionless file ignored");

// === I22 & I23: Browser text fragment & schemeless URL ===
Eq(BrowserCapture.BuildTextFragmentUrl("https://example.com/a", "hello world"), "https://example.com/a#:~:text=hello%20world", "text fragment");
var cjkEmoji = "一二三四五六七八九十十一二😀十五六七八九十廿一二三四五六七八九十卅一二三四五六七八九十卌一二三四五六七八九十";
var fragEmoji = BrowserCapture.BuildTextFragmentUrl("https://example.com/b", cjkEmoji);
Check(fragEmoji.StartsWith("https://example.com/b#:~:text=") && Uri.TryCreate(fragEmoji, UriKind.Absolute, out _), "I22 CE-22 surrogate-safe text fragment", fragEmoji);
Eq(BrowserCapture.NormalizeBrowserUrl("github.com/m1kasaz/anypath"), "https://github.com/m1kasaz/anypath", "I23 CE-23a schemeless https");
Eq(BrowserCapture.NormalizeBrowserUrl("localhost:17321/api"), "http://localhost:17321/api", "I23 CE-23a schemeless localhost");

// === I6, I7, I9, I10, I11, I12: Capture storage, concurrency, metadata, dedup, enrich, ref ===
var capDir = Path.Combine(temp, "captures"); Directory.CreateDirectory(capDir);
var textFile = PathUtil.SaveCapturedText("一段聊天选中文本", "WeChat", "产品群 | 讨论 --> Q4", null, capDir);
var parsedMeta = HistoryStore.ExtractSelectedText(File.ReadAllText(textFile));
Eq(parsedMeta.AppName, "WeChat", "I7 CE-7a/b app parsed with | and -->");
Check(parsedMeta.WindowTitle.Contains("产品群") && parsedMeta.Selected == "一段聊天选中文本", "I7 CE-7a/b window & selected intact", parsedMeta.Selected);
var exactText = "  保留选中文本两端  ";
var exactFile = PathUtil.SaveCapturedText(exactText, "App", "Win", ["[Context truncated]"], capDir, TextCaptureOrigin.FromClipboard());
Check(File.ReadAllText(exactFile).Contains($"## Selected\n\n{exactText}\n\n## Surrounding Context", StringComparison.Ordinal), "I7 selected text keeps exact characters");
Check(File.ReadAllText(exactFile).Contains("Method: clipboard-selection | Locator: unresolved | Context: selected-only", StringComparison.Ordinal), "I7 capture origin states locator limits");

// CE-6b: 8 concurrent capture writes produce 8 distinct files
var concurrentPaths = new string[8];
Parallel.For(0, 8, i => concurrentPaths[i] = PathUtil.SaveCapturedText($"concurrent-{i}", "App", "Win", null, capDir));
Eq(concurrentPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count(), 8, "I6 CE-6b concurrent unique capture paths");

// I9: unique IDs under tight loop
Eq(Enumerable.Range(0, 500).Select(_ => HistoryStore.NextId()).Distinct().Count(), 500, "I9 unique monotonic IDs");

var imageFile = PathUtil.SaveCapturedImageBytes([0x89, 0x50, 0x4E, 0x47], "png", "WeChat", capDir);
var webFile = PathUtil.SaveWebCapture("[Web Element Path]\nURL: https://example.com\nTitle: Example\nSelector: #main", "Example", capDir);
var hist = Path.Combine(temp, "history.json");
var video = Path.Combine(temp, "demo.mp4"); File.WriteAllBytes(video, [1, 2, 3]);
HistoryStore.SaveRawRecords(
[
    new HistoryRecord { Id = "web", Label = "Example", Text = webFile, Source = "web-element", Timestamp = "2026-12-11 10:00:00", CardPaths = [webFile], OriginalPaths = [webFile] },
    new HistoryRecord { Id = "text", Label = "微信", Text = textFile, Source = "captured-text", Timestamp = "2026-12-11 10:01:00", CardPaths = [textFile], OriginalPaths = [textFile] },
    new HistoryRecord { Id = "image", Label = "image", Text = imageFile, Source = "captured-image", Timestamp = "2026-12-11 10:02:00", CardPaths = [imageFile], OriginalPaths = [imageFile] },
    new HistoryRecord { Id = "video", Label = "demo.mp4", Text = video, Source = "explorer", Timestamp = "2026-12-11 10:03:00", CardPaths = [video], OriginalPaths = [video] }
], hist);
var items = HistoryStore.ListEnrichedItems(10, "all", "", hist);
Eq(items.Count, 4, "history count");
Eq(items[0].Category, "web", "history web category");
Eq(items[1].Category, "text", "history text category");
Eq(items[2].Category, "image", "history image category");
Eq(items[3].Category, "media", "history media category");
Eq(HistoryStore.ListEnrichedItems(10, "all", "example.com", hist).Count, 1, "history search");

// CE-11a: stale out-of-range line anchor does not crash EnrichRecord
var staleEnriched = HistoryStore.EnrichRecord(new HistoryRecord { Id = "s1", Text = code + "#L500-L510", Source = "active-document" }, 1);
Eq(staleEnriched.LineStart, 500, "I11 CE-11a stale anchor no crash");

// CE-11b: quoted multi-file record text parses paths
var quotedMulti = HistoryStore.EnrichRecord(new HistoryRecord { Id = "q1", Text = $"\"{code}\"\n\"{video}\"", Source = "explorer" }, 1);
Eq(quotedMulti.OriginalPaths.Count, 2, "I11 CE-11b quoted multi-path parsed");

// CE-12a/b: ResolveItemRef totality & no fuzzy hijack on ap-* IDs
Check(HistoryStore.ResolveItemRef("#99999999999999999999", hist) is null, "I12 CE-12a overflow ref returns null");
Check(HistoryStore.ResolveItemRef("ap-nonexistent", hist) is null, "I12 CE-12b missing ap-* id returns null");

// I10: dedup + maxHistory <= 0 + eviction cleanup
var otherText = PathUtil.SaveCapturedText("一段聊天选中文本", "WeChat", "另一个窗口", null, capDir);
var linked = new LinkedList<HistoryRecord>();
linked.AddFirst(new HistoryRecord { Id = "old", Label = "old", Text = textFile, Source = "captured-text", Timestamp = "1" });
var obsolete = HistoryStore.DeduplicateHistoryInsert(linked, new HistoryRecord { Id = "new", Label = "new", Text = otherText, Source = "captured-text", Timestamp = "2" }, 20, capDir);
Eq(linked.Count, 1, "dedup count");
Eq(linked.First!.Value.Id, "new", "dedup keeps newest");
Check(obsolete.Contains(textFile), "dedup marks old capture");
var negList = new LinkedList<HistoryRecord>();
negList.AddFirst(new HistoryRecord { Id = "a", Text = webFile, Source = "web-page" });
var evicted = HistoryStore.DeduplicateHistoryInsert(negList, new HistoryRecord { Id = "b", Text = otherText, Source = "captured-text" }, -5, capDir);
Eq(negList.Count, 1, "I10 CE-10a negative maxHistory clamped to 1");
Check(evicted.Contains(webFile), "I10 CE-10b evicted capture file marked obsolete");

// === I25: LocalServer UTF-8 framing, security headers, 403 status text, live HTTP ===
var utf8Body = Encoding.UTF8.GetBytes("{\"text\":\"你好世界\",\"label\":\"测试\"}");
var rawReq = Encoding.UTF8.GetBytes($"POST /capture HTTP/1.1\r\nHost: 127.0.0.1:17321\r\nX-Note: 中文头部\r\nContent-Length: {utf8Body.Length}\r\n\r\n").Concat(utf8Body).ToArray();
using (var ms = new MemoryStream(rawReq))
{
    var (parsedReq, errCode) = await LocalServer.ReadRequestAsync(ms, CancellationToken.None);
    Eq(errCode, 0, "I25 CE-25a UTF-8 header parse ok");
    Eq(Encoding.UTF8.GetString(parsedReq!.Body), "{\"text\":\"你好世界\",\"label\":\"测试\"}", "I25 CE-25a body byte-accurate");
}
Eq(LocalServer.StatusText(403), "Forbidden", "I25 403 status text");
Check(LocalServer.ValidateSecurity("GET", new Dictionary<string, string> { ["Host"] = "evil.example:17321" }, 17321) is not null, "I25 evil host blocked");
Check(LocalServer.ValidateSecurity("GET", new Dictionary<string, string> { ["Host"] = "127.0.0.1:17321", ["Sec-Fetch-Site"] = "cross-site" }, 17321) is not null, "I25 CE-25c cross-site GET blocked");
Check(LocalServer.ValidateSecurity("POST", new Dictionary<string, string> { ["Host"] = "127.0.0.1:17321", ["Origin"] = "https://evil.example" }, 17321) is not null, "I25 evil origin blocked");
Check(LocalServer.ValidateSecurity("GET", new Dictionary<string, string> { ["Host"] = "127.0.0.1:17321", ["Sec-Fetch-Site"] = "same-origin" }, 17321) is null, "I25 same-origin allowed");

var prefix = new string('x', 2100);
var left = PathUtil.SaveCapturedText(prefix + "a", "Editor", "A", null, capDir);
var right = PathUtil.SaveCapturedText(prefix + "b", "Editor", "B", null, capDir);
Check(HistoryStore.CapturedTextSignature(left) != HistoryStore.CapturedTextSignature(right), "different suffixes survive dedup");
var manual = Path.Combine(dlDir, "README.pdf");
File.WriteAllText(manual, "mine");
Check(ChatFileResolver.FindDownloadedFile(["README.pdf"], 1000000, 1000000, [dlDir]) is null, "reject wrong size exact name");
PathUtil.PruneCaptureDir(dlDir, 0);
Check(File.Exists(manual), "preserve personal files");
var retired = PathUtil.SaveCapturedText("expired", "Test", "A");
var edited = PathUtil.SaveCapturedText("edited", "Test", "B");
File.AppendAllText(edited, "personal changes");
var active = PathUtil.SaveCapturedText("active", "Test", "C");
HistoryStore.SaveRawRecords([new HistoryRecord { Id = "live", Text = active }]);
PathUtil.PruneCaptureDir(keep: 0);
Check(!File.Exists(retired), "remove owned obsolete snapshot on NTFS");
Check(File.Exists(edited) && File.Exists(active), "preserve edited and referenced snapshots");
var rev = HistoryStore.Revision;
Check(HistoryStore.DeleteRecordById("live") && HistoryStore.Revision == rev + 1, "notify deletion");
Directory.CreateDirectory(AppPaths.ConfigFile);
Check(!new AppConfig().Save(), "report blocked configuration write");
Directory.Delete(AppPaths.ConfigFile);
Check(new AppConfig { MaxHistory = 33 }.Save() && AppConfig.Load().MaxHistory == 33, "persist configuration");
Check(ChatFileResolver.FindDownloadedFile(["README.pdf"], 4, 4, [dlDir]) == manual, "accept matching attachment");
var second = Directory.CreateDirectory(Path.Combine(dlDir, "other")).FullName;
File.WriteAllText(Path.Combine(second, "README.pdf"), "also");
Check(ChatFileResolver.FindDownloadedFile(["README.pdf"], 4, 4, [dlDir]) is null, "ambiguous attachment must not auto-copy");
var repeated = Path.Combine(second, "README.md");
File.WriteAllText(repeated, "common line\nunique line\ncommon line");
Check(PathUtil.FindLineRangeInFile(repeated, "common line") is null, "no guessed first occurrence");
var choices = EditorDocumentResolver.ResolveCandidates([repeated], "common line", true);
Check(choices?.Choices.Count == 2 && choices.Choices.Last().FormattedText.Contains("#L3"), "offer distinct lines");
var same = Path.Combine(dlDir, "README.md");
File.WriteAllText(same, "common line\nother");
Check(EditorDocumentResolver.ResolveCandidates([same, repeated], "unique line", false)?.Result?.FormattedText == repeated+"#L2", "unique selection beats newer file");
Check(EditorDocumentResolver.ResolveCandidates([same, repeated], "", false)?.Choices.Count == 2, "same name needs choice");
Check(EditorDocumentResolver.ResolveCandidates([same], "other", false, false)?.Choices.Count == 1, "incomplete search requires confirmation");
Check(ChatFileResolver.FindCandidates(["README.pdf"], 4, 4, true, [dlDir])?.Choices.Count == 2, "two paths for matching attachments");
var shelf = new ContextShelf { Active = true };
Check(shelf.Add("explorer", PathUtil.FormatPaths([same, repeated], true), "") == 2, "split multi-file capture");
Eq(shelf.Add("explorer", same.ToUpperInvariant(), ""), 0, "ignore duplicate path");
Eq(shelf.Add("active-document", repeated + "#L2", ""), 1, "preserve line references");
Eq(shelf.Add("clipboard-file-url", "https://example.org/blog", ""), 1, "accept URL");
shelf.Move(3,0);
Check(shelf.Preview(true).StartsWith("https://") && shelf.Preview(false).Contains("## 4. 文档"), "reorder and preview");
Check(!shelf.Copy(false, _ => false) && shelf.Active, "failed copy stays active");
string clipboard = "";
Check(shelf.Copy(false, value => { clipboard = value; return true; }) && clipboard == shelf.Preview(false) && !shelf.Active, "copy preview exactly then pause");
shelf.Add("explorer", Path.Combine(temp, "missing.pdf"), "");
Check(!shelf.Copy(true, _ => throw new Exception("unexpected write")), "reject missing material");
shelf.Remove(4);
Eq(shelf.Items.Count, 4, "remove invalid item");
shelf.Clear();
Check(!shelf.Copy(true, _ => true), "empty shelf cannot copy");
Eq(shelf.Add("captured-text", otherText, "selected"), 1, "collect selected text");
Eq(shelf.Add("captured-text", textFile, "selected"), 0, "deduplicate identical selected text");
HistoryStore.SaveRawRecords(
[
    new HistoryRecord { Id = "preview-1", Label = "what is UI design cover photo", Text = PathUtil.SaveWebCapture("[Web Element Path]\nURL: https://figma.com/resource-library/what-is-ui-design/\nTitle: What is UI Design? | Figma\nText: what is UI design cover photo", "Figma"), Source = "web-element", Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
    new HistoryRecord { Id = "preview-2", Label = "README.md#L2", Text = repeated + "#L2", Source = "active-document", Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), OriginalPaths = [repeated] },
    new HistoryRecord { Id = "preview-3", Label = "missing.pdf", Text = Path.Combine(temp, "missing.pdf"), Source = "explorer", Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), OriginalPaths = [Path.Combine(temp, "missing.pdf")] }
]);
ShelfChecks.Run(Check, choices!);
Check(choices!.Choices[1].Context.Contains("unique line"), "preview neighboring line");
var retained = PathUtil.SaveCapturedText("keep during collection", "App", "Win");
shelf.Add("captured-text", retained, "keep");
HistoryStore.ProtectedPaths = () => shelf.ProtectedPaths;
PathUtil.PruneCaptureDir(keep: 0);
Check(File.Exists(retained), "keep collected files after history eviction");
HistoryStore.ProtectedPaths = null;


// === P1: CopySafe denylist, tab title cleanup, left-monitor picker pill, clipboard snapshot ===
Check(CaptureCoordinator.IsCopySafe(new ForegroundApp { ProcessName = "ChatGPT" }), "P1 ChatGPT copy-safe");
Check(CaptureCoordinator.IsCopySafe(new ForegroundApp { ProcessName = "Antigravity" }), "P1 Antigravity copy-safe");
Check(!CaptureCoordinator.IsCopySafe(new ForegroundApp { ProcessName = "WindowsTerminal" }), "P1 terminal never auto-copied");
Check(!CaptureCoordinator.IsCopySafe(new ForegroundApp { ProcessName = "wezterm-gui" }), "P1 wezterm-gui never auto-copied");
Check(!CaptureCoordinator.IsCopySafe(new ForegroundApp { ProcessName = "AnyPath", ProcessId = (uint)Environment.ProcessId }), "P1 own process excluded");
Eq(BrowserCapture.CleanTabTitle("Acoustic Phonetics Studio - 内存用量 - 131 MB - 星愿浏览器"), "Acoustic Phonetics Studio", "P1 strip memory saver + twinkstar suffix");
Eq(BrowserCapture.CleanTabTitle("Docs - Memory usage - 84.2 MB - Google Chrome"), "Docs", "P1 strip English memory usage suffix");
var leftBrowser = new AnyPath.Interop.RECT { Left = -1920, Top = 0, Right = 0, Bottom = 1080 };
var leftEl = new AnyPath.Interop.RECT { Left = -1197, Top = 181, Right = -222, Bottom = 670 };
var pill = BrowserElementPicker.ComputePillBounds(leftEl, leftBrowser);
Check(pill.Width > 0 && pill.Left >= leftBrowser.Left + 8 && pill.Right <= leftBrowser.Right - 8, "P1 negative-X monitor pill has positive width inside monitor", $"{pill.Left},{pill.Top},{pill.Width}x{pill.Height}");

var webElFile = PathUtil.SaveWebCapture("[Web Element Path]\nURL: https://figma.com/resource-library/what-is-ui-design/\nTitle: What is UI Design? | Figma\nText: what is UI design cover photo", "What is UI Design?", capDir);
var webElRes = ResolvedResult.FromCapture(webElFile, "web-element", "what is UI design cover photo");
Check(!webElRes.Summary.Contains("web_2026"), "P3 Summary excludes internal capture filename", webElRes.Summary);
var webElEnriched = HistoryStore.EnrichRecord(new HistoryRecord { Id = "w-el", Label = webElRes.Summary, Text = webElFile, Source = "web-element" }, 1);
Eq(webElEnriched.Title, "what is UI design cover photo", "P3 web-element prioritizes element text over page title");
Check(webElEnriched.Subtitle.Contains("figma.com") && webElEnriched.Subtitle.Contains("What is UI Design"), "P3 web-element subtitle includes domain and page title", webElEnriched.Subtitle);

// Live LocalServer smoke test (ephemeral port)
var srvCfg = new AppConfig { BridgePort = 0 };
using (var srv = new LocalServer(srvCfg, req => new BridgeCaptureResponse { Ok = true, ShortPath = "ok", CardName = "ok.md", ClipboardSet = true }))
{
    // TcpListener(Loopback, 0) allocates an ephemeral port; test directly via Start()
    srvCfg.BridgePort = 0;
    Check(srv.Start() && srv.Port > 0, "live server start");
    using var tcp = new TcpClient("127.0.0.1", srv.Port);
    await using var ns = tcp.GetStream();
    var reqBytes = Encoding.ASCII.GetBytes($"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{srv.Port}\r\n\r\n");
    await ns.WriteAsync(reqBytes);
    using var reader = new StreamReader(ns, Encoding.UTF8);
    var respText = await reader.ReadToEndAsync();
    Check(respText.Contains("200 OK") && respText.Contains("anypath-windows"), "live /health 200 OK", respText);
}

// One URL, two views, one repeated quote. The original node decides what was selected.
{
    Check(WebVisual.SingleInSection(3, 6, [1, 4, 8]), "same section visual only");
    Check(!WebVisual.SingleInSection(3, 6, [1, 4, 6, 8]), "do not guess between two pictures");
    Check(!WebVisual.SingleInSection(3, 6, [2, 7]), "no adjacent section fallback");
    var origin = new WebEvidence.Origin(0, 0, 0, "address", "doc");
    var quote = "  same text  ";
    List<WebEvidence.Block> blocks = [
        new("heading", "A"), new("paragraph", quote),
        new("heading", "B"), new("paragraph", quote, true), new("paragraph", "42/100")];
    var binding = WebEvidence.Bind(origin, blocks, quote)!;
    var paired = WebEvidence.Save(quote, "https://example.org/path", "Sample", binding with { Picture = new byte[] { 1, 2, 3 } });
    var picture = Path.ChangeExtension(paired, ".png");
    Eq(WebEvidence.Read(paired, "image", false).Text, picture, "paired visual snapshot");
    Eq(WebEvidence.Read(paired, "image", true).Text, "", "snapshot is not live");
    File.AppendAllText(picture, "changed");
    Eq(WebEvidence.Read(paired, "image", false).Text, "", "tampered visual rejected");
    var path = WebEvidence.Save(quote, "https://example.org/path?q=private#token", "Sample", binding);
    string body = File.ReadAllText(path);
    Check(body.EndsWith(quote) && !body.Contains("42/100"), "web selection only");
    Check(!body.Contains("private") && body.Contains("https://example.org/path"), "web redact query");
    Eq(WebEvidence.Read(path,"heading",false).Text,"B","duplicate selected heading");
    Eq(WebEvidence.Read(Path.GetFileName(path),"heading",false).Text,"B","short reference in capture directory");
    Eq(WebEvidence.Read(path,"after",false).Text,"42/100","web proof on demand");
    Eq(WebEvidence.Read(path,"before",false).Text,"","web section boundary");
    Eq(WebEvidence.Read(path,"row",false).Text,"","web missing row");
    Eq(WebEvidence.Resolve(binding,"heading","card",true,null).Text,"","closed browser");
    blocks.Insert(0,new("paragraph","intro"));
    var moved = WebEvidence.Resolve(binding,"paragraph","card",true,blocks);
    Check(moved.Status.Contains("重新定位") && moved.Block == 5, "web move");
    blocks[^1] = new("paragraph","other basis");
    Eq(WebEvidence.Resolve(binding,"after","card",true,blocks).Text,"","do not replace missing evidence");
    blocks.RemoveAt(4);
    Eq(WebEvidence.Resolve(binding,"heading","card",true,blocks).Text,"","never bind surviving quote to another product");
    blocks.Add(new("paragraph",quote));
    blocks.Add(new("paragraph",quote));
    Eq(WebEvidence.Resolve(binding,"paragraph","card",true,blocks).Text,"","new ambiguous pair");
    Check(WebEvidence.Bind(origin,blocks,quote)==null, "missing UIA selection");
    var row = WebEvidence.Bind(origin,[new("row","blue | 27",true),new("row","red | 31")],"27")!;
    Eq(WebEvidence.Resolve(row,"row","card",false,null).Text,"blue | 27","selected row only");
    var longQuote = new string('文', 1500);
    var raw = WebEvidence.Save(longQuote, "", "Sample", null);
    Check(File.ReadAllText(raw).EndsWith(longQuote) && !File.ReadAllText(raw).Contains("--web"),"long unverified excerpt");
    File.AppendAllText(path, "!");
    Eq(WebEvidence.Read(path,"heading",false).Text,"","modified web card");
}

// Verify exact editor coordinates against actual local files, including edits and duplicate matches.
{
    var folder = Path.Combine(testRoot, "evidence");
    Directory.CreateDirectory(folder);
    var notePath = Path.Combine(folder, "a.md");
    var protectedVault = Path.Combine(folder, "Example-私密");
    Directory.CreateDirectory(protectedVault);
    var protectedNote = Path.Combine(protectedVault, "a.md");
    File.WriteAllText(protectedNote, "Synthetic");
    bool blocked = false;
    try { NoteEvidence.Save("Synthetic", protectedNote, 0, 0, Fingerprint("Synthetic")); }
    catch (UnauthorizedAccessException) { blocked = true; }
    Check(blocked, "private vault suffix protected");
    var legacy = System.Text.Json.JsonSerializer.Deserialize<AppConfig>("""{"hotkey_spec":"alt+4","history_hotkey_spec":"alt+e","shelf_hotkey_spec":"alt+3"}""")!;
    legacy.Normalize();
    Eq(legacy.Shortcut.Spec, "alt+4", "upgrade keeps capture hotkey");
    Eq(legacy.ThemeMode, "system", "upgrade follows system by default");
    var original = "# First\n\n  token  \n\n# Second\n\n  token  \n\n42 of 50.";
    static string Fingerprint(string s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    File.WriteAllText(notePath,original.Replace("\n","\r\n"));
    var noteCard = NoteEvidence.Save("  token  ",notePath,original.LastIndexOf("  token  ",StringComparison.Ordinal),6,Fingerprint(original));
    Eq(HistoryStore.ExtractSelectedText(File.ReadAllText(noteCard)).Selected,"  token  ","note whitespace");
    Eq(NoteEvidence.Read(noteCard,"heading").Text,"# Second","exact duplicate location");
    Eq(NoteEvidence.Read(noteCard,"paragraph").FirstLine,7,"note line");
    Eq(NoteEvidence.Read(noteCard,"after").Text,"42 of 50.","next in section");
    Eq(NoteEvidence.Read(noteCard,"before").Text,"","stop at boundary");
    File.WriteAllText(notePath,"# First\n\n  token  ");
    Eq(NoteEvidence.Read(noteCard,"heading").Text,"","never move onto surviving duplicate");
    var unique = "# Proof\n\nUnique\n\nBasis";
    File.WriteAllText(notePath,unique);
    var u = NoteEvidence.Save("Unique",notePath,9,2,Fingerprint(unique));
    File.WriteAllText(notePath,"Intro\n\n"+unique);
    Eq(NoteEvidence.Read(u,"after").FirstLine,7,"unique paragraph after edit");
    Check(NoteEvidence.Read(u,"heading").Status.Contains("改动"),"edited flag");
    File.WriteAllText(notePath,unique.Replace("Basis",""));
    Eq(NoteEvidence.Read(u,"after").Text,"","deleted evidence");
    File.WriteAllText(notePath,"---\nsensitive: true\n---\n"+unique);
    Eq(NoteEvidence.Read(u,"heading").Text,"","sensitive on reread");
    File.Move(notePath,notePath+".moved");
    Eq(NoteEvidence.Read(u,"heading").Text,"","moved file");
    Eq(HistoryStore.ExtractSelectedText(File.ReadAllText(u)).Selected,"Unique","excerpt survives move");
    var lost = NoteEvidence.Save("Missing",notePath,0,0,"");
    Check(File.ReadAllText(lost).EndsWith("Missing") && !File.ReadAllText(lost).Contains("--note"),"missing at capture");
    File.WriteAllText(notePath,unique);
    var pending = NoteEvidence.Save("New",notePath,9,2,"unsaved");
    Check(!File.ReadAllText(pending).Contains("--note"),"unsaved edit unverified");
    File.AppendAllText(u,"!");
    Eq(NoteEvidence.Read(u,"paragraph").Text,"","modified quote card");
}

try { Directory.Delete(testRoot, true); } catch { }

Console.WriteLine($"checks={checks} failures={failures.Count}");
if (failures.Count > 0)
{
    foreach (var f in failures) Console.WriteLine("FAIL " + f);
    Environment.ExitCode = 1;
}
else Console.WriteLine("RESULT: PASS");
