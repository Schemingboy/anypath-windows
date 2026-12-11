using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public static class ExplorerCapture
{
    public static ResolvedResult? Capture(ForegroundApp app, bool quoteSpaces) =>
        GetSelectedPaths(app.Hwnd) is { Count: > 0 } p ? ResolvedResult.FromPaths(p, "explorer", quoteSpaces) : null;

    private static List<string> GetSelectedPaths(IntPtr hwnd)
    {
        var result = new List<string>();
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is { } type)
            {
                dynamic shell = Activator.CreateInstance(type)!, windows = shell.Windows();
                var target = hwnd.ToInt64();
                for (var i = 0; i < (int)windows.Count; i++)
                {
                    dynamic? win = null;
                    try
                    {
                        win = windows.Item(i);
                        if (Convert.ToInt64(win.HWND) != target) continue;
                        dynamic doc = win.Document, selected = doc.SelectedItems();
                        for (var j = 0; j < (int)selected.Count; j++)
                            if ((string?)selected.Item(j).Path is { Length: > 0 } p && !result.Contains(p, StringComparer.OrdinalIgnoreCase)) result.Add(p);
                        if (result.Count == 0 && (string?)doc.Folder.Self.Path is { Length: > 0 } folder) result.Add(folder);
                        break;
                    }
                    catch { }
                    finally { if (win is not null) try { Marshal.FinalReleaseComObject(win); } catch { } }
                }
                try { Marshal.FinalReleaseComObject(windows); } catch { }
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }
        catch (Exception ex) { AppPaths.Log($"explorer COM: {ex.Message}"); }
        return result.Count > 0 ? result : GetSelectedPathsFromUia(hwnd);
    }

    private static List<string> GetSelectedPathsFromUia(IntPtr hwnd)
    {
        var result = new List<string>();
        try
        {
            var win = UiAutomationUtil.FromHandle(hwnd);
            if (win is null) return result;
            var folder = FindAddressFolder(win) ?? FindBreadcrumbPath(win);
            var list = UiAutomationUtil.FindFirst(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "listview"))
                ?? UiAutomationUtil.FindFirst(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List));
            if (list is not null)
                foreach (var item in UiAutomationUtil.FindAll(list, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem), 600))
                    try
                    {
                        if (!item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var p) || !((SelectionItemPattern)p).Current.IsSelected) continue;
                        var name = UiAutomationUtil.Name(item);
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        var c = Path.IsPathRooted(name) && (File.Exists(name) || Directory.Exists(name)) ? name : (!string.IsNullOrWhiteSpace(folder) ? Path.Combine(folder, name) : "");
                        if (c.Length > 0 && !result.Contains(c, StringComparer.OrdinalIgnoreCase)) result.Add(c);
                    }
                    catch { }

            if (result.Count == 0 && TryCopySelection(out var copied)) result.AddRange(copied);
            if (result.Count == 0 && !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) result.Add(folder);
        }
        catch { }
        return result;
    }

    private static bool TryCopySelection(out List<string> paths)
    {
        paths = [];
        try
        {
            var seq = ClipboardService.Sequence;
            NativeMethods.SendCtrl(NativeMethods.VK_C);
            for (var i = 0; i < 18; i++)
            {
                Thread.Sleep(12);
                if (ClipboardService.Sequence == seq) continue;
                paths = ClipboardService.ReadFileDropList();
                if (paths.Count > 0) return true;
                if (PathUtil.IsDirectPathOrUrlLines(ClipboardService.ReadText()) is { } direct) { paths = direct; return true; }
                break;
            }
        }
        catch { }
        return false;
    }

    private static string? FindAddressFolder(AutomationElement win)
    {
        foreach (var e in UiAutomationUtil.FindAll(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), 20))
            foreach (var cand in new[] { UiAutomationUtil.GetValue(e), UiAutomationUtil.Name(e), UiAutomationUtil.GetValue(e).Replace('/', '\\') })
                if (Directory.Exists(cand)) return cand;
        return null;
    }

    private static string? FindBreadcrumbPath(AutomationElement win)
    {
        try
        {
            if (UiAutomationUtil.FindFirst(win, TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_BreadcrumbBar")) is not { } bar) return null;
            var parts = new List<string>(); string? drive = null;
            foreach (var c in UiAutomationUtil.FindAll(bar, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton), 24))
            {
                var n = UiAutomationUtil.Name(c).Trim();
                if (n.Length == 0 || n is "此电脑" or "This PC" or "PC") continue;
                if (Regex.Match(n, @"^([A-Za-z]):") is { Success: true } d) { drive = d.Groups[1].Value.ToUpperInvariant() + @":\"; parts.Clear(); continue; }
                parts.Add(n);
            }
            return drive is not null && parts.Aggregate(drive, Path.Combine) is var p && Directory.Exists(p) ? p : null;
        }
        catch { return null; }
    }
}
