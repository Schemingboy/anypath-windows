using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AnyPath.Core;

namespace AnyPath.Capture;

public static class EditorDocumentResolver
{
    private static readonly Regex FileNameRe = new(@"(?<name>[^\\/:*?""<>|\r\n]+\.(?:[a-zA-Z][a-zA-Z0-9]{0,7}))", RegexOptions.Compiled);
    private static readonly Regex PathRe = new(@"(?<path>(?:[a-zA-Z]:[\\/]|\\\\)[^""'<>|\r\n*?]{2,500})", RegexOptions.Compiled);
    private static readonly HashSet<string> EditorProcs = new(StringComparer.OrdinalIgnoreCase) { "code", "code - insiders", "cursor", "windsurf", "vscodium", "notepad", "notepad++", "sublime_text", "obsidian", "typora", "zettlr", "logseq", "winword", "excel", "powerpnt", "acrord32", "acrobat", "foxitpdfreader", "foxitreader", "devenv", "idea64", "pycharm64", "webstorm64", "goland64", "rider64", "clion64", "studio64", "eclipse", "kate", "geany", "zed", "helix", "nvim-qt", "gvim" };
    private static readonly HashSet<string> EditorSuffixes = new(StringComparer.OrdinalIgnoreCase) { "Visual Studio Code", "Visual Studio Code - Insiders", "Cursor", "Windsurf", "VSCodium", "Notepad", "Notepad++", "Sublime Text", "Obsidian", "Typora", "Zettlr", "Logseq", "Microsoft Word", "Word", "Microsoft Excel", "Excel", "Microsoft PowerPoint", "PowerPoint", "Adobe Acrobat", "Acrobat", "Foxit PDF", "Foxit Reader", "PDF-XChange Editor", "IntelliJ IDEA", "PyCharm", "WebStorm", "GoLand", "Rider", "CLion", "Android Studio", "Eclipse", "Visual Studio", "TextPad", "UltraEdit", "Kate", "Geany" };
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", ".next", "dist", "build", "bin", "obj", ".venv", "venv", "__pycache__", ".idea", "target", "out", ".cache", ".gradle", ".nuget", "packages", "coverage", ".turbo" };

    public static string? FindDocumentPath(ForegroundApp app, string? selectedText, System.Windows.Automation.AutomationElement? focused = null)
    {
        var args = CommandLineArguments.Split(app.CommandLine);
        if (FindDirectPath(app.Title) is { } direct) return direct;
        foreach (var arg in args.Skip(1))
        {
            var c = PathUtil.UnquotePath(arg);
            if (File.Exists(c) && Path.GetExtension(c).ToLowerInvariant() is not (".exe" or ".dll" or ".lnk")) return Path.GetFullPath(c);
            if (c.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && PathUtil.NormalizeFileUri(c) is { } p && File.Exists(p)) return p;
        }
        if (focused is not null)
            foreach (var el in UiAutomationUtil.GetAncestors(focused, 5))
                foreach (var v in new[] { UiAutomationUtil.Name(el), UiAutomationUtil.HelpText(el) })
                    if (!string.IsNullOrWhiteSpace(v)) { if (File.Exists(v)) return v; if (FindDirectPath(v) is { } dp) return dp; }

        var fileName = ExtractFileName(app.Title);
        if (fileName is null) return null;
        if (FindRecentShortcut(fileName) is { } recent) return recent;
        if (!EditorProcs.Contains(app.ProcessName) && !EditorSuffixes.Any(s => app.Title.Contains(s, StringComparison.OrdinalIgnoreCase))) return null;

        var roots = new List<string> { app.WorkingDirectory ?? "" };
        roots.AddRange(args.Skip(1).Select(PathUtil.UnquotePath).Where(Directory.Exists).Select(Path.GetFullPath));
        roots.AddRange([Environment.GetFolderPath(Environment.SpecialFolder.Desktop), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")]);

        var matches = new List<string>();
        PathUtil.WalkFiles(roots, SkipDirs, 800, 12_000, f => { if (Path.GetFileName(f).Equals(fileName, StringComparison.OrdinalIgnoreCase)) matches.Add(f); return matches.Count < 8; });
        matches = matches.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (matches.Count <= 1) return matches.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(selectedText))
            foreach (var c in matches) if (PathUtil.FindLineRangeInFile(c, selectedText) is not null) return c;
        return matches.OrderByDescending(PathUtil.SafeLastWrite).First();
    }

    public static string? ExtractFileName(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        foreach (var seg in Regex.Split(title, @"\s+[-—]\s+"))
        {
            var clean = seg.Trim().TrimStart('●', '*', '•', ' ', '[').TrimEnd(']');
            if (clean.Length > 0 && !EditorSuffixes.Contains(clean) && FileNameRe.Match(clean) is { Success: true } m)
                return m.Groups["name"].Value;
        }
        return FileNameRe.Match(title) is { Success: true } any ? any.Groups["name"].Value : null;
    }

    private static string? FindRecentShortcut(string fileName)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Recent");
            if (!Directory.Exists(dir)) return null;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var cands = Directory.EnumerateFiles(dir, "*.lnk").Where(p =>
            {
                var n = Path.GetFileNameWithoutExtension(p);
                return n.Equals(fileName, StringComparison.OrdinalIgnoreCase) || n.Equals(stem, StringComparison.OrdinalIgnoreCase) ||
                       n.StartsWith(stem + " ", StringComparison.OrdinalIgnoreCase) || n.StartsWith(stem + "(", StringComparison.OrdinalIgnoreCase);
            }).OrderByDescending(PathUtil.SafeLastWrite).Take(6).ToList();
            if (cands.Count == 0 || Type.GetTypeFromProgID("WScript.Shell") is not { } t) return null;
            dynamic shell = Activator.CreateInstance(t)!;
            try
            {
                foreach (var lnk in cands)
                    try
                    {
                        var target = (string?)shell.CreateShortcut(lnk).TargetPath;
                        if (!string.IsNullOrWhiteSpace(target) && File.Exists(target) && Path.GetFileName(target).Equals(fileName, StringComparison.OrdinalIgnoreCase))
                            return target;
                    }
                    catch { }
            }
            finally { try { Marshal.FinalReleaseComObject(shell); } catch { } }
        }
        catch { }
        return null;
    }

    private static string? FindDirectPath(string text) =>
        PathRe.Matches(text).Select(m => m.Groups["path"].Value.Trim()).FirstOrDefault(File.Exists);
}
