using System.Diagnostics;
using System.Windows.Automation;
using AnyPath.Core;
using AnyPath.Interop;
using static AnyPath.Core.WebEvidence;
using Binding = AnyPath.Core.WebEvidence.Binding;

namespace AnyPath.Capture;

// Chromium's text ranges are used only for identity. The verbatim text comes from Ctrl+C.
internal static class WebSelectionReader
{
    internal static Binding? Capture(ForegroundApp app, AutomationElement? document, string quote, string copiedUrl, bool includeImage = false)
    {
        if (document == null || !Uri.TryCreate(copiedUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || uri.UserInfo.Length != 0) return null;
        return UiAutomationUtil.WithTimeout<Binding?>(() =>
        {
            using var process = Process.GetProcessById((int)app.ProcessId);
            var origin = new Origin(app.Hwnd.ToInt64(), process.Id, process.StartTime.ToFileTimeUtc(),
                                    Digest(uri.AbsoluteUri), Id(document));
            if (!Matches(document, origin) || NativeMethods.GetForegroundWindow() != app.Hwnd) return null;
            var selected = SelectedNode(document);
            if (selected == null) return null;
            var visual = includeImage ? new WebVisual() : null;
            var blocks = ReadBlocks(document, selected, visual);
            var binding = Bind(origin, blocks, quote);
            if (visual != null && binding != null)
            {
                var png = UiAutomationUtil.WithTimeout(() => visual.Read(app.Hwnd, document), 850, null);
                binding = binding with { Picture = png };
            }
            if (SelectedNode(document) != selected || !Matches(document, origin) ||
                NativeMethods.GetForegroundWindow() != app.Hwnd) return null;
            return binding;
        }, includeImage ? 2600 : 1450, null);
    }

    internal static List<Block>? Current(Origin origin) => UiAutomationUtil.WithTimeout<List<Block>?>(() =>
    {
        var hwnd = (IntPtr)origin.Window;
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid != origin.Process) return null;
        using var process = Process.GetProcessById(origin.Process);
        if (process.StartTime.ToFileTimeUtc() != origin.Start) return null;
        var window = UiAutomationUtil.FromHandle(hwnd);
        var doc = window == null ? null : UiAutomationUtil.FindDocument(window);
        if (doc == null || !Matches(doc, origin)) return null;
        var blocks = ReadBlocks(doc, null);
        var active = UiAutomationUtil.FindDocument(window!);
        return active != null && Matches(active, origin) ? blocks : null;
    }, 2200, null);

    private static bool Matches(AutomationElement doc, Origin origin) =>
        Id(doc) == origin.Document && Uri.TryCreate(UiAutomationUtil.GetValue(doc), UriKind.Absolute, out var address)
        && Digest(address.AbsoluteUri) == origin.Address;

    private static string Id(AutomationElement node) => string.Join(".", node.GetRuntimeId());

    private static string? SelectedNode(AutomationElement doc)
    {
        if (!doc.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) ||
            ((TextPattern)pattern).GetSelection() is not [var range] ||
            !range.GetBoundingRectangles().Any(r => r.Width > 0 && r.Height > 0))
            return null;
        var node = range.GetEnclosingElement();
        return node == null || node.Current.IsPassword ? null : Id(node);
    }

    // One cached tree avoids a cross-process round trip per word. Never persist this tree.
    private static List<Block> ReadBlocks(AutomationElement doc, string? selected, WebVisual? visual = null)
    {
        var request = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.RawViewCondition };
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        request.Add(AutomationElement.IsPasswordProperty);
        request.Add(AutomationElement.LocalizedControlTypeProperty);
        request.Add(AutomationElement.RuntimeIdProperty);
        if (visual != null) request.Add(AutomationElement.BoundingRectangleProperty);
        var root = doc.GetUpdatedCache(request);
        var result = new List<Block>();
        int visited = 0;
        void Walk(AutomationElement node, int depth, bool inside)
        {
            if (++visited > 15000 || depth > 70) throw new InvalidOperationException();
            var type = node.Cached.ControlType;
            if (node.Cached.IsPassword || type == ControlType.Edit || type == ControlType.ComboBox ||
                type == ControlType.Button || depth > 0 && type == ControlType.Document) return;
            if (selected != null && depth > 0)
                inside |= selected == string.Join(".", (int[])node.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty));
            var label = node.Cached.LocalizedControlType.ToLowerInvariant();
            var children = node.CachedChildren?.Cast<AutomationElement>().ToArray() ?? [];
            if (type == ControlType.Text && label is "标题" or "標題" or "heading")
                result.Add(new("heading", node.Cached.Name, inside));
            else if (type == ControlType.DataItem && label is "行" or "row" or "列")
            {
                var start = result.Count;
                foreach (var child in children) Walk(child, depth + 1, inside);
                var cells = result.GetRange(start, result.Count - start);
                result.RemoveRange(start, cells.Count);
                if (cells.Count > 0) result.Add(new("row", string.Join(" | ", cells.Select(c => c.Text)), cells.Any(c => c.Selected)));
            }
            else if (type == ControlType.Text && !string.IsNullOrWhiteSpace(node.Cached.Name))
                result.Add(new("paragraph", node.Cached.Name, inside));
            else if (type == ControlType.Image && visual != null)
                visual.Add(result.Count, node);
            else
            {
                int start = result.Count, pictures = visual?.Count ?? 0;
                foreach (var child in children) Walk(child, depth + 1, inside);
                if (type == ControlType.Group && label is not ("主要" or "main" or "导航" or "navigation"))
                    visual?.Complete(start, pictures, result);
            }
        }
        Walk(root, 0, false);
        return result;
    }
}