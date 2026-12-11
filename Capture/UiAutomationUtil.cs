using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace AnyPath.Capture;

public static class UiAutomationUtil
{
    private static readonly Regex ReactAutoIdRe = new(@"^:r[0-9a-z]+:$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static T Safe<T>(Func<T> fn, T fb) { try { return fn(); } catch { return fb; } }

    public static T WithTimeout<T>(Func<T> action, int timeoutMs, T fallback)
    {
        try { var t = Task.Run(action); return t.Wait(timeoutMs) ? t.Result : fallback; }
        catch { return fallback; }
    }

    public static AutomationElement? ElementAtPoint(int x, int y) => Safe(() => AutomationElement.FromPoint(new System.Windows.Point(x, y)), (AutomationElement?)null);
    public static AutomationElement? FromHandle(IntPtr hwnd) => Safe(() => AutomationElement.FromHandle(hwnd), (AutomationElement?)null);
    public static string Name(AutomationElement? e) => Safe(() => e?.Current.Name ?? "", "");
    public static string AutomationId(AutomationElement? e) => Safe(() => e?.Current.AutomationId ?? "", "");
    public static string ClassName(AutomationElement? e) => Safe(() => e?.Current.ClassName ?? "", "");
    public static string HelpText(AutomationElement? e) => Safe(() => e?.Current.HelpText ?? "", "");
    public static string ControlTypeName(AutomationElement? e) => Safe(() => e?.Current.ControlType.ProgrammaticName.Replace("ControlType.", "") ?? "", "");
    public static int ProcessId(AutomationElement? e) => Safe(() => e?.Current.ProcessId ?? 0, 0);
    public static System.Windows.Rect Bounds(AutomationElement? e) => Safe(() => e?.Current.BoundingRectangle ?? System.Windows.Rect.Empty, System.Windows.Rect.Empty);
    public static AutomationElement? Parent(AutomationElement? e) => Safe(() => e is null ? null : TreeWalker.ControlViewWalker.GetParent(e), (AutomationElement?)null);
    public static string GetValue(AutomationElement? e) => Safe(() => e is not null && e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value ?? "" : "", "");
    public static AutomationElement? FindDocument(AutomationElement win) => FindFirst(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document), 320);

    public static AutomationElement? FindFirst(AutomationElement root, TreeScope scope, Condition cond, int timeoutMs = 400) =>
        WithTimeout(() => Safe(() => root.FindFirst(scope, cond), (AutomationElement?)null), timeoutMs, null);

    public static List<AutomationElement> FindAll(AutomationElement root, TreeScope scope, Condition cond, int max = 500, int timeoutMs = 450) =>
        WithTimeout(() => Safe(() =>
        {
            var found = root.FindAll(scope, cond);
            var list = new List<AutomationElement>(Math.Min(found.Count, max));
            for (var i = 0; i < found.Count && list.Count < max; i++) list.Add(found[i]);
            return list;
        }, new List<AutomationElement>()), timeoutMs, []);

    public sealed class SelectionInfo { public string Text { get; init; } = ""; public string CaretLine { get; init; } = ""; public AutomationElement? Container { get; init; } }

    public static SelectionInfo GetTextSelection(AutomationElement? el) => el is null ? new() : WithTimeout(() => GetTextSelectionCore(el), 340, new SelectionInfo());

    private static SelectionInfo GetTextSelectionCore(AutomationElement el)
    {
        try
        {
            var cls = ClassName(el);
            if (cls.Contains("Chrome_RenderWidgetHost", StringComparison.OrdinalIgnoreCase) || cls.Contains("RichEditD2DPT", StringComparison.OrdinalIgnoreCase) || cls.Contains("WebArea", StringComparison.OrdinalIgnoreCase)) return new();
            if (!el.TryGetCurrentPattern(TextPattern.Pattern, out var pat) || ((TextPattern)pat).GetSelection() is not { Length: > 0 } ranges) return new();
            var pieces = new List<string>(); AutomationElement? container = null;
            foreach (var r in ranges)
                try { if ((r.GetText(-1) ?? "") is { Length: > 0 } t) pieces.Add(t); container ??= r.GetEnclosingElement(); } catch { }
            var caretLine = "";
            try { var r = ranges[0]; r.ExpandToEnclosingUnit(TextUnit.Line); caretLine = (r.GetText(-1) ?? "").TrimEnd('\r', '\n'); } catch { }
            return new() { Text = string.Join("\n", pieces).Trim('\r', '\n'), CaretLine = caretLine, Container = container };
        }
        catch { return new(); }
    }

    public static List<AutomationElement> GetAncestors(AutomationElement? el, int max = 12)
    {
        var list = new List<AutomationElement>();
        for (var cur = el; cur is not null && list.Count < max; cur = Parent(cur)) list.Add(cur);
        return list;
    }

    public static string RoleLabel(AutomationElement? el) => ControlTypeName(el) switch
    {
        "Button" => "button", "Hyperlink" => "link", "Text" => "text", "Image" => "img", "Edit" => "input",
        "CheckBox" => "checkbox", "RadioButton" => "radio", "ComboBox" => "select", "ListItem" => "listitem",
        "DataItem" => "dataitem", "MenuItem" => "menuitem", "TabItem" => "tab", "HeaderItem" => "heading",
        "Document" => "document", "Group" => "group", "Pane" => "pane", var t => t.ToLowerInvariant()
    };

    public static string BuildSelector(AutomationElement? el)
    {
        if (el is null || ControlTypeName(el) == "Document") return "";
        var id = AutomationId(el);
        if (IsStableId(id)) return "#" + CssEscape(id);
        var tag = RoleLabel(el);
        if (tag is "text" or "pane" or "group" or "document") return "";
        var classes = ClassName(el).Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Where(c => c.Length is > 0 and <= 40 && c.IndexOfAny([':', '[', '/']) < 0).Take(2).Select(c => "." + CssEscape(c)).ToList();
        if (classes.Count > 0) return tag + string.Concat(classes);
        var name = Name(el).Trim();
        return name.Length > 0 ? $"{tag}[aria-label=\"{name.Replace("\"", "\\\"")}\"]" : tag;
    }

    public static string BuildLocator(AutomationElement? el)
    {
        if (el is null) return "";
        var parts = new List<string> { $"role={RoleLabel(el)}" };
        if (AutomationId(el) is { Length: > 0 } id) parts.Add($"id={id}");
        if (Name(el).Trim() is { Length: > 0 } name) parts.Add($"name=\"{name.Replace("\"", "'")}\"");
        return string.Join("; ", parts);
    }

    public static string BuildApproximateXPath(AutomationElement? el)
    {
        if (el is null || ControlTypeName(el) == "Document") return "";
        if (AutomationId(el) is var id && IsStableId(id)) return $"//*[@id=\"{id.Replace("\"", "'")}\"]";
        if (Name(el).Trim() is not { Length: > 0 } name) return "";
        var html = RoleLabel(el) switch { "link" => "a", "img" => "img", "button" => "button", "input" => "input", "heading" => "h1", "listitem" => "li", "text" => "p", _ => "*" };
        return $"//{html}[normalize-space(.)=\"{name.Replace("\"", "'")}\"]";
    }

    public static bool IsStableId(string id) => id.Length is > 0 and <= 64 && !id.All(char.IsDigit) && !ReactAutoIdRe.IsMatch(id);
    private static string CssEscape(string v) => v.Replace("\\", "\\\\").Replace(" ", "\\ ").Replace("#", "\\#").Replace(".", "\\.");
}
