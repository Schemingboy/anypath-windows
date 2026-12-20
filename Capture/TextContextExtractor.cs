using System.Text.RegularExpressions;
using System.Windows.Automation;
using AnyPath.Core;

namespace AnyPath.Capture;

public sealed record UiTextItem(string Text, string Role = "Text", int BlockId = 0);

public static class TextContextExtractor
{
    public const string ContextTruncationMarker = "[Context truncated]";
    private static readonly HashSet<string> SkipRoles = ["Button", "PopUpButton", "MenuButton", "CheckBox", "RadioButton", "MenuItem", "MenuBar", "Menu", "ToolBar", "Tab", "TabItem", "ScrollBar", "Image", "Splitter", "ListMarker", "ProgressBar"];
    private static readonly Regex MetaRe = new(@"^(?:\d{4}[/-]\d{1,2}[/-]\d{1,2}(?:\s+\d{1,2}:\d{2}(?::\d{2})?)?|\d{1,2}[/-]\d{1,2}\s+\d{1,2}:\d{2}(?::\d{2})?|\d{1,2}:\d{2}(?::\d{2})?|just now|\d+\s*[smhdw]\s+ago|yesterday|today|刚刚|\d+分钟前|\d+小时前|You said|Agent said|Thought for .+|Thinking.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FileRe = new(@"^(?:[^\n]{1,160}\.(?:mp4|mov|mkv|avi|webm|mp3|wav|m4a|flac|png|jpe?g|gif|webp|pdf|md|txt|py|js|ts|tsx|jsx|json|zip|docx?|xlsx?|pptx?|cs|ps1|html?)|\d+(?:\.\d+)?\s*(?:B|KB|MB|GB|TB)(?:\s*(?:已发送|已接收|已下载|sent|received))?|\d+\s+files?\s+changed)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NoiseRe = new(@"^(?:Message input|Ask anything,?\s*@.*|(?:Search|搜索)[…. ]*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex HttpLinkRe = new(@"^https?://\S+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SizeLeadRe = new(@"^\d+(?:\.\d+)?\s*(?:B|KB|MB|GB|TB)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AnchorSplitRe = new(@"[\s→>|:：,，。;；]+", RegexOptions.Compiled);

    public static List<string> Extract(int pid, string selectedText, double timeoutSec = 0.55)
    {
        if (pid <= 0 || string.IsNullOrWhiteSpace(selectedText)) return [];
        var deadline = Environment.TickCount64 + (long)(timeoutSec * 1000);
        try
        {
            if (AutomationElement.FocusedElement is { } focused)
            {
                var anc = UiAutomationUtil.GetAncestors(focused, 8);
                foreach (var a in anc.Skip(1).Take(5).Where(e => UiAutomationUtil.ControlTypeName(e) is "ScrollArea" or "List" or "Document" or "Pane" or "Group"))
                    if (TrySubtree(a, selectedText, 1000, 180, deadline) is { Count: > 0 } hit) return hit;
                if (anc.FirstOrDefault(e => UiAutomationUtil.ControlTypeName(e) == "Window") is { } win &&
                    TrySubtree(win, selectedText, 2200, 300, deadline) is { Count: > 0 } wHit) return wHit;
            }
            foreach (var w in UiAutomationUtil.FindAll(AutomationElement.RootElement, TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, pid), 8))
                if (TrySubtree(w, selectedText, 1800, 260, deadline) is { Count: > 0 } hit) return hit;
        }
        catch (Exception ex) { AppPaths.Log($"UIA context: {ex.Message}"); }
        return [];
    }

    private static List<string> TrySubtree(AutomationElement root, string sel, int maxNodes, int maxTexts, long deadline)
    {
        foreach (var rev in new[] { true, false })
        {
            if (Environment.TickCount64 >= deadline) break;
            var hit = SliceSurroundingContext(CollectTexts(root, maxNodes, maxTexts, deadline, rev), sel);
            if (hit.Count > 0) return hit;
        }
        return [];
    }

    public static List<UiTextItem> CollectTexts(AutomationElement root, int maxNodes = 1600, int maxTexts = 260, long deadline = long.MaxValue, bool reverseOrder = false)
    {
        var items = new List<UiTextItem>();
        var stack = new Stack<(AutomationElement El, int Block)>();
        stack.Push((root, 0));
        for (int visited = 0, nextBlock = 1; stack.Count > 0 && visited < maxNodes && items.Count < maxTexts && Environment.TickCount64 < deadline; visited++)
        {
            var (node, block) = stack.Pop();
            var role = UiAutomationUtil.ControlTypeName(node);
            if (SkipRoles.Contains(role)) continue;
            var children = UiAutomationUtil.FindAll(node, TreeScope.Children, Condition.TrueCondition, 160);
            var effBlock = role is "HeaderItem" or "ListItem" or "DataItem" or "Group" or "List" ? nextBlock++ : block;

            if (role is "Text" or "Hyperlink" or "Edit" or "Document" or "HeaderItem" or "ListItem" or "DataItem" or "Group" or "Pane" or "Custom" || children.Count == 0)
            {
                var raw = role is "Edit" or "Document" ? UiAutomationUtil.GetValue(node) : "";
                if (raw.Length < 2) raw = UiAutomationUtil.Name(node);
                if (raw.Length < 2) raw = UiAutomationUtil.HelpText(node);
                if ((raw = raw.Trim()).Length >= 2) items.Add(new UiTextItem(raw, role.Length == 0 ? "Text" : role, effBlock));
            }
            if (children.Count == 0) continue;
            var win = reverseOrder ? children.TakeLast(120).ToList() : children.Take(120).ToList();
            if (reverseOrder) for (var i = 0; i < win.Count; i++) stack.Push((win[i], effBlock));
            else for (var i = win.Count - 1; i >= 0; i--) stack.Push((win[i], effBlock));
        }
        if (reverseOrder) items.Reverse();
        return items;
    }

    public static string ClassifyTag(string text, string role) =>
        role is "HeaderItem" or "Heading" ? "Heading" :
        role == "Hyperlink" || HttpLinkRe.IsMatch(text.Trim()) ? "Link" :
        MetaRe.IsMatch(text.Trim()) ? "Meta" :
        FileRe.IsMatch(text.Trim()) ? "File" : "Text";

    private static string JoinPieces(string l, string r) =>
        l.Length == 0 ? r : r.Length == 0 ? l :
        (l[^1] > 127 && r[0] > 127) || "。，、：；！？）)]”.,:;!?".Contains(r[0]) || "（([“/".Contains(l[^1]) ? l + r : l + " " + r;

    private static List<(string Tag, string Text)> GroupTaggedItems(List<UiTextItem> items, int maxLen = 380)
    {
        var rows = new List<(string Tag, string Text, int Block)>();
        foreach (var it in items)
        {
            string tag = ClassifyTag(it.Text, it.Role), piece = it.Text.Trim();
            if (piece.Length == 0) continue;
            if (rows.Count > 0)
            {
                var p = rows[^1];
                if (it.BlockId != 0 && it.BlockId == p.Block && p.Tag is "Text" or "Heading" or "Link" && tag is "Text" or "Link" && p.Text.Length + piece.Length + 1 <= maxLen)
                { rows[^1] = (p.Tag, JoinPieces(p.Text, piece), p.Block); continue; }
                if (p.Tag == tag && tag is "Meta" or "File" && p.Text.Length + piece.Length <= (tag == "Meta" ? 80 : 140))
                { rows[^1] = (tag, $"{p.Text} · {piece}", it.BlockId); continue; }
                if (tag == "File" && p.Tag == "Text" && p.Text.Length <= 24 && p.Text[^1] is not ('。' or '！' or '？') && !SizeLeadRe.IsMatch(piece))
                { rows[^1] = ("File", JoinPieces(p.Text, piece), it.BlockId); continue; }
            }
            rows.Add((tag, piece, it.BlockId));
        }
        return rows.Select(r => (r.Tag, r.Text)).ToList();
    }

    public static List<string> SliceSurroundingContext(IReadOnlyList<UiTextItem> orderedTexts, string selectedText,
        int beforeChars = 600, int afterChars = 600, int maxSideNodes = 40, int maxTotalChars = 3200)
    {
        var selected = string.Join(" ", (selectedText ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        var selectedCompact = Regex.Replace(selected, @"\s+", "");
        if (selected.Length == 0) return [];

        var expanded = new List<UiTextItem>();
        var synBlock = 100_000;
        foreach (var it in orderedTexts)
        {
            if (it.Text.Contains('\n') && (it.Role is "Edit" or "Document" || it.Text.Length > 180))
                expanded.AddRange(it.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length >= 2).Select(l => new UiTextItem(l, "Text", ++synBlock)));
            else expanded.Add(it);
        }

        var deduped = new List<UiTextItem>();
        foreach (var it in expanded)
        {
            var c = string.Join(" ", it.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
            var keepMatch = c.Contains(selected, StringComparison.Ordinal) || (selected.Length >= 4 && selected.Contains(c, StringComparison.Ordinal));
            if (c.Length < 2 || (!keepMatch && (NoiseRe.IsMatch(c) || (c.Length <= 4 && c.All(char.IsDigit))))) continue;
            if (c.Length > 2000) c = PathUtil.SafeSlice(c, 1997) + "...";
            if (deduped.Count > 0)
            {
                var prev = deduped[^1];
                if (c == prev.Text || prev.Text.Contains(c, StringComparison.Ordinal)) continue;
                if (c.Contains(prev.Text, StringComparison.Ordinal) && c.Length - prev.Text.Length <= 40) { deduped[^1] = new(c, it.Role, it.BlockId); continue; }
            }
            deduped.Add(new(c, it.Role, it.BlockId));
        }
        if (deduped.Count <= 1) return [];

        int hitStart = -1, hitEnd = -1;
        var compact = deduped.Select(i => Regex.Replace(i.Text, @"\s+", "")).ToList();
        if (selectedCompact.Length >= 4)
        {
            var full = PathUtil.SafeSlice(selectedCompact, 120);
            for (var i = compact.Count - 1; i >= 0 && hitStart == -1; i--)
            {
                var acc = "";
                for (var j = i; j < Math.Min(compact.Count, i + 14); j++)
                {
                    acc += compact[j];
                    if (acc.Contains(full, StringComparison.Ordinal)) { hitStart = i; hitEnd = j; break; }
                    if (acc.Length > full.Length + 240) break;
                }
            }
        }
        if (hitStart == -1)
        {
            var anchors = new[] { PathUtil.SafeSlice(selected, 40), PathUtil.SafeSlice(selected, 16), PathUtil.SafeSliceEnd(selected, 16) }
                .Concat(AnchorSplitRe.Split(selected).Select(c => c.Trim()).Where(c => c.Length >= 4).OrderByDescending(c => c.Length).Take(2))
                .Where(a => a.Length >= 4).Distinct();
            foreach (var a in anchors)
            {
                for (var i = deduped.Count - 1; i >= 0; i--)
                    if (deduped[i].Text.Contains(a, StringComparison.Ordinal) || (deduped[i].Text.Length >= 6 && selected.Contains(deduped[i].Text, StringComparison.Ordinal)))
                    { hitStart = hitEnd = i; break; }
                if (hitStart != -1) break;
            }
        }
        if (hitStart == -1) return [];

        if (deduped[hitStart].BlockId != 0) while (hitStart > 0 && deduped[hitStart - 1].BlockId == deduped[hitStart].BlockId) hitStart--;
        if (deduped[hitEnd].BlockId != 0) while (hitEnd + 1 < deduped.Count && deduped[hitEnd + 1].BlockId == deduped[hitEnd].BlockId) hitEnd++;

        List<UiTextItem> Side(IEnumerable<UiTextItem> seq, int limit)
        {
            var list = new List<UiTextItem>(); var len = 0;
            foreach (var it in seq)
            {
                var t = it.Text.Length <= 360 ? it.Text : PathUtil.SafeSlice(it.Text, 357) + "...";
                if (list.Count > 0 && len + t.Length > limit) break;
                list.Add(new(t, it.Role, it.BlockId)); len += t.Length;
            }
            return list;
        }
        var before = Side(Enumerable.Range(0, Math.Min(hitStart, maxSideNodes)).Select(k => deduped[hitStart - 1 - k]), beforeChars);
        before.Reverse();
        var after = Side(Enumerable.Range(hitEnd + 1, Math.Min(deduped.Count - hitEnd - 1, maxSideNodes)).Select(k => deduped[k]), afterChars);
        if (before.Count == 0 && after.Count == 0) return [];

        var selSpan = "";
        for (var i = hitStart; i <= hitEnd; i++) selSpan = JoinPieces(selSpan, deduped[i].Text);
        if (selSpan.Length > 2000) selSpan = PathUtil.SafeSlice(selSpan, 1997) + "...";

        var result = new List<string>(); var total = 0; var truncated = false;
        foreach (var entry in GroupTaggedItems(before).Select(r => $"[{r.Tag}] {r.Text}").Append($"[Selected] {selSpan}").Concat(GroupTaggedItems(after).Select(r => $"[{r.Tag}] {r.Text}")))
        {
            if (!entry.StartsWith("[Selected]", StringComparison.Ordinal) && total + entry.Length > maxTotalChars && result.Count > 0)
            {
                truncated = true;
                continue;
            }
            result.Add(entry); total += entry.Length;
        }
        if (truncated) result.Add(ContextTruncationMarker);
        return result;
    }
}
