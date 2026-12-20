using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using AnyPath.Interop;
using Rect = System.Windows.Rect;

namespace AnyPath.Capture;

// Opt-in trial. An image is a candidate in the selected section, never proof of a claim by itself.
internal sealed class WebVisual
{
    private readonly List<(int At, AutomationElement Node)> _pictures = [];
    private AutomationElement? _choice;
    private bool _decided;

    internal void Add(int at, AutomationElement node)
    {
        if (node.Cached.BoundingRectangle is { Width: >= 90, Height: >= 55 })
            _pictures.Add((at, node));
    }

    internal static bool SingleInSection(int start, int end, IEnumerable<int> images) =>
        images.Count(i => i > start && i <= end) == 1;

    // Called in post-order. The first enclosing group with a heading owns this decision.
    internal void Complete(int start, int firstPicture, List<Core.WebEvidence.Block> blocks)
    {
        if (_decided || blocks.Count <= start) return;
        int selected = blocks.FindIndex(start, b => b.Selected);
        if (selected < 0) return;
        int h = blocks.FindLastIndex(selected, b => b.Kind == "heading");
        if (h < start) return;
        _decided = true;
        int next = blocks.FindIndex(selected + 1, b => b.Kind == "heading");
        int end = next < 0 ? blocks.Count : next;
        var local = _pictures.Skip(firstPicture);
        if (SingleInSection(h, end, local.Select(p => p.At)))
            _choice = local.Single(p => p.At > h && p.At <= end).Node;
    }

    internal int Count => _pictures.Count;
    internal byte[]? Read(IntPtr hwnd, AutomationElement doc) =>
        _choice == null ? Skip("no image") : Crop(hwnd, doc, _choice, _choice.Cached.BoundingRectangle);

    internal static (string Role, byte[] Bytes)? Pointed(IntPtr hwnd, AutomationElement doc, POINT point)
    {
        var nodes = UiAutomationUtil.GetAncestors(UiAutomationUtil.ElementAtPoint(point.X, point.Y), 32);
        if (!nodes.Any(n => Automation.Compare(n, doc)))
        {
            if (!doc.Current.BoundingRectangle.Contains(point.X, point.Y)) return null;
            var roles = new OrCondition(new[] { ControlType.Button, ControlType.Image, ControlType.Hyperlink }
                .Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
            var matches = UiAutomationUtil.FindAll(doc, TreeScope.Descendants, roles, 300)
                .Where(n => UiAutomationUtil.Bounds(n).Contains(point.X, point.Y)).Take(2).ToList();
            if (matches.Count != 1) return null;
            nodes = matches;
        }
        foreach (var node in nodes)
        {
            if (node.Current.IsPassword || node.Current.ControlType == ControlType.Edit) break;
            var role = UiAutomationUtil.RoleLabel(node);
            if (role is "img" or "button" or "link")
            {
                var pixels = Crop(hwnd, doc, node, node.Current.BoundingRectangle);
                return pixels == null ? null : (role, pixels);
            }
        }
        return null;
    }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);

    // Compare the browser's own rendering to the screen so other windows cannot enter the saved crop.
    private static byte[]? Skip(string reason)
    {
        Core.AppPaths.Log("visual: " + reason);
        return null;
    }

    private static byte[]? Crop(IntPtr hwnd, AutomationElement doc, AutomationElement node, Rect bounds)
    {
        if (bounds.IsEmpty || bounds.Width < 12 || bounds.Height < 12 || bounds.Width * bounds.Height > 2_000_000 ||
            !doc.Current.BoundingRectangle.Contains(bounds) || !NativeMethods.GetWindowRect(hwnd, out var window) ||
            window.Width <= 0 || window.Height <= 0 || (long)window.Width * window.Height > 16_000_000 ||
            !new Rect(window.Left, window.Top, window.Width, window.Height).Contains(bounds)) return Skip("outside");
        int x = (int)Math.Ceiling(bounds.Left), y = (int)Math.Ceiling(bounds.Top);
        int w = (int)Math.Floor(bounds.Right) - x, h = (int)Math.Floor(bounds.Bottom) - y;
        bool Stable() => NativeMethods.GetForegroundWindow() == hwnd && !node.Current.IsOffscreen &&
            node.Current.BoundingRectangle == bounds && !node.Current.IsPassword;
        if (!Stable()) return null;
        foreach (double u in new[] { .1, .5, .9 })
        foreach (double v in new[] { .1, .5, .9 })
        {
            var sample = new POINT(x + (int)(u*w), y + (int)(v*h));
            if (GetAncestor(WindowFromPoint(sample), 2) != hwnd) return Skip("occluded");
            var hit = UiAutomationUtil.ElementAtPoint(sample.X, sample.Y);
            // Chromium can return a host window or document instead of the leaf control.
            if (hit == null || (UiAutomationUtil.RoleLabel(hit) is not ("window" or "pane" or "document") &&
                !UiAutomationUtil.GetAncestors(hit, 5).Any(n => Automation.Compare(n, node)))) return Skip("hit");
        }
        using var browser = new Bitmap(window.Width, window.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(browser))
        {
            var dc = g.GetHdc();
            try { if (!PrintWindow(hwnd, dc, 2)) return Skip("print"); }
            finally { g.ReleaseHdc(dc); }
        }
        using var local = browser.Clone(new Rectangle(x - window.Left, y - window.Top, w, h), PixelFormat.Format24bppRgb);
        using var screen = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(screen)) g.CopyFromScreen(x, y, 0, 0, screen.Size);
        if (!Stable()) return null;
        using var a = new MemoryStream();
        using var b = new MemoryStream();
        local.Save(a, ImageFormat.Png);
        screen.Save(b, ImageFormat.Png);
        if (!a.GetBuffer().AsSpan(0, (int)a.Length).SequenceEqual(b.GetBuffer().AsSpan(0, (int)b.Length))) return Skip("mismatch");
        return a.ToArray();
    }
}