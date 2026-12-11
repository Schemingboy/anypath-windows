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

try { Directory.Delete(testRoot, true); } catch { }

Console.WriteLine($"checks={checks} failures={failures.Count}");
if (failures.Count > 0)
{
    foreach (var f in failures) Console.WriteLine("FAIL " + f);
    Environment.ExitCode = 1;
}
else Console.WriteLine("RESULT: PASS");
