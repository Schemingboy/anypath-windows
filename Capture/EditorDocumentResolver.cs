using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AnyPath.Core;

namespace AnyPath.Capture;

public static class EditorDocumentResolver
{
    private static readonly Regex FileNameRe = new(@"(?<name>[^\\/:*?""<>|\r\n]+\.(?:[a-zA-Z][a-zA-Z0-9]{0,7}))$", RegexOptions.Compiled);
    private static readonly Regex PathRe = new(@"(?<path>(?:[a-zA-Z]:[\\/]|\\\\)[^""'<>|\r\n*?]{2,500})", RegexOptions.Compiled);
    private static readonly HashSet<string> EditorProcs = new(StringComparer.OrdinalIgnoreCase) { "code", "code - insiders", "cursor", "windsurf", "vscodium", "notepad", "notepad++", "sublime_text", "obsidian", "typora", "zettlr", "logseq", "winword", "excel", "powerpnt", "acrord32", "acrobat", "foxitpdfreader", "foxitreader", "devenv", "idea64", "pycharm64", "webstorm64", "goland64", "rider64", "clion64", "studio64", "eclipse", "kate", "geany", "zed", "helix", "nvim-qt", "gvim" };
    private static readonly HashSet<string> EditorSuffixes = new(StringComparer.OrdinalIgnoreCase) { "Visual Studio Code", "Visual Studio Code - Insiders", "Cursor", "Windsurf", "VSCodium", "Notepad", "Notepad++", "Sublime Text", "Obsidian", "Typora", "Zettlr", "Logseq", "Microsoft Word", "Word", "Microsoft Excel", "Excel", "Microsoft PowerPoint", "PowerPoint", "Adobe Acrobat", "Acrobat", "Foxit PDF", "Foxit Reader", "PDF-XChange Editor", "IntelliJ IDEA", "PyCharm", "WebStorm", "GoLand", "Rider", "CLion", "Android Studio", "Eclipse", "Visual Studio", "TextPad", "UltraEdit", "Kate", "Geany" };
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", ".next", "dist", "build", "bin", "obj", ".venv", "venv", "__pycache__", ".idea", "target", "out", ".cache", ".gradle", ".nuget", "packages", "coverage", ".turbo" };

    public static CaptureResult? Resolve(ForegroundApp app, string? selectedText, bool quote)
    {
        if (!EditorProcs.Contains(app.ProcessName) && !EditorSuffixes.Any(s => app.Title.EndsWith(s, StringComparison.OrdinalIgnoreCase))) return null;
        var direct = FindDirectPath(app.Title) ?? Regex.Split(app.Title, @"\s+[-—]\s+")
            .Select(s => s.Trim().TrimStart('*', '●', ' ')).FirstOrDefault(s => Path.IsPathFullyQualified(s) && File.Exists(s));
        if (direct != null) return ResolveCandidates([direct], selectedText, quote, direct: true);
        var name = ExtractFileName(app.Title);
        if (name is null) return null;
        var args = CommandLineArguments.Split(app.CommandLine).Skip(1).Select(a => PathUtil.NormalizeFileUri(a) ?? a).ToList();
        var files = args.Where(f => Path.IsPathFullyQualified(f) && File.Exists(f) && Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        files.AddRange(RecentShortcuts(name));
        var roots = new List<string> { app.WorkingDirectory ?? "" };
        roots.AddRange(args.Where(Directory.Exists).Select(Path.GetFullPath));
        roots.AddRange([Environment.GetFolderPath(Environment.SpecialFolder.Desktop), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")]);
        var complete = PathUtil.WalkFiles(roots, SkipDirs, 800, 12_000, f =>
        {
            if (Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) files.Add(f);
            return files.Count < 16;
        });
        return ResolveCandidates(files, selectedText, quote, complete);
    }

    public static CaptureResult? ResolveCandidates(IEnumerable<string> files, string? snippet, bool quote, bool complete = true, bool direct = false)
    {
        var paths = files.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToList();
        if (paths.Count == 0) return null;
        List<ResolvedResult> options = [];
        void Add(string file, (int Start, int End)? range, string context = "")
        {
            var reference = PathUtil.FormatFileWithLines(file, range);
            options.Add(new ResolvedResult { Paths = [reference], Source = "active-document",
                DisplayLabel = Path.GetFileName(reference), Context = context, FormattedText = PathUtil.FormatPaths([reference], quote),
                OriginalPaths = [file], CardPaths = [file] });
        }
        if (!string.IsNullOrWhiteSpace(snippet))
            foreach (var file in paths)
            {
                var hits = PathUtil.FindLineRanges(file, snippet);
                string[] lines = [];
                if (hits.Count > 1 || hits.Count == 1 && paths.Count > 1)
                {
                    try { lines = PathUtil.ReadTextWithDetectedEncoding(file).Replace("\r\n", "\n").Replace('\r','\n').Split('\n'); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                }
                foreach (var hit in hits)
                {
                    var nearby = new[] { hit.Start - 1, hit.Start, hit.End + 1 }.Where(i => i > 0 && i <= lines.Length)
                        .Select(i => $"{(i == hit.Start ? "›" : " ")} {i}  {PathUtil.Shorten(lines[i-1].Trim(), 72)}");
                    Add(file, hit, string.Join("\n", nearby));
                }
            }
        var matched = options.Count > 0;
        if (!matched) foreach (var file in paths) Add(file, null);
        var uncertain = !complete || (!direct && (!matched || snippet!.Trim().Length < 4));
        var reason = !complete ? "搜索未完成，请核对路径" : matched ? "选中文字匹配" :
            direct ? "窗口提供完整路径" : "仅文件名匹配，未定位到选文";
        return CaptureResult.Decide(options, reason, uncertain);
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

    private static List<string> RecentShortcuts(string fileName)
    {
        List<string> matches = [];
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Recent");
            if (!Directory.Exists(dir)) return matches;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var cands = Directory.EnumerateFiles(dir, "*.lnk").Where(p =>
            {
                var n = Path.GetFileNameWithoutExtension(p);
                return n.Equals(fileName, StringComparison.OrdinalIgnoreCase) || n.Equals(stem, StringComparison.OrdinalIgnoreCase) ||
                       n.StartsWith(stem + " ", StringComparison.OrdinalIgnoreCase) || n.StartsWith(stem + "(", StringComparison.OrdinalIgnoreCase);
            }).OrderByDescending(PathUtil.SafeLastWrite).Take(6).ToList();
            if (cands.Count == 0 || Type.GetTypeFromProgID("WScript.Shell") is not { } t) return matches;
            dynamic shell = Activator.CreateInstance(t)!;
            try
            {
                foreach (var lnk in cands)
                    try
                    {
                        var target = (string?)shell.CreateShortcut(lnk).TargetPath;
                        if (!string.IsNullOrWhiteSpace(target) && File.Exists(target) && Path.GetFileName(target).Equals(fileName, StringComparison.OrdinalIgnoreCase))
                            matches.Add(target);
                    }
                    catch { }
            }
            finally { try { Marshal.FinalReleaseComObject(shell); } catch { } }
        }
        catch { }
        return matches;
    }

    private static string? FindDirectPath(string text) =>
        PathRe.Matches(text).Select(m => m.Groups["path"].Value.Trim()).FirstOrDefault(File.Exists);
}
