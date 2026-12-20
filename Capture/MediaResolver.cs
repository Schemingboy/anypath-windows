using System.IO;
using System.Text.RegularExpressions;
using AnyPath.Core;

namespace AnyPath.Capture;

public static class MediaResolver
{
    private static readonly HashSet<string> MediaPlayers = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "potplayer", "potplayermini64", "mpc-hc", "mpc-hc64", "mpc-be", "mpv", "wmplayer",
        "musicbee", "foobar2000", "aimp", "spotify", "quicktime", "iina", "kmplayer", "gomplayer"
    };
    private static readonly Regex FileNameRe = new(
        @"(?<name>[^\\/:*?""<>|\r\n]+\.(?:mp4|mov|mkv|avi|webm|m4v|flv|mp3|wav|m4a|flac|aac|wma|opus))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly HashSet<string> EmptySkip = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsMediaPlayer(ForegroundApp app) =>
        MediaPlayers.Contains(app.ProcessName) ||
        app.ClassName.Contains("VLC", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileNameWithoutExtension(app.ExePath).Contains("VLC", StringComparison.OrdinalIgnoreCase);

    public static CaptureResult? Capture(ForegroundApp app, bool quoteSpaces)
    {
        var names = FileNameRe.Matches(app.Title).Select(m => m.Groups["name"].Value.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var opened = OpenFileHandleResolver.GetOpenFiles(app.ProcessId)
            .Where(p => HistoryStore.MediaExts.Contains(Path.GetExtension(p))).ToList();
        var verified = opened.Where(p => names.Contains(Path.GetFileName(p))).ToList();
        if (verified.Count > 0) return Choose(verified, true, quoteSpaces);

        var paths = new HashSet<string>(opened, StringComparer.OrdinalIgnoreCase);
        foreach (var p in CommandLineArguments.Split(app.CommandLine).Skip(1))
            if (Path.IsPathFullyQualified(p) && File.Exists(p) && HistoryStore.MediaExts.Contains(Path.GetExtension(p)))
                paths.Add(p);
        if (names.Count > 0)
        {
            paths.RemoveWhere(p => !names.Contains(Path.GetFileName(p)));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] roots = [app.WorkingDirectory ?? "", Path.Combine(home, "Videos"), Path.Combine(home, "Music"),
                Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.Desktop)];
            PathUtil.WalkFiles(roots, EmptySkip, 800, 5000, p =>
            {
                if (names.Contains(Path.GetFileName(p))) paths.Add(p);
                return paths.Count < 12;
            });
        }
        return paths.Count == 0 ? null : Choose(paths, false, quoteSpaces);
    }

    private static CaptureResult Choose(IEnumerable<string> paths, bool verified, bool quote)
        => CaptureResult.Decide(paths.Select(p => ResolvedResult.FromPaths([p], "active-media", quote)).ToList(),
            verified ? "播放窗口标题与打开的文件匹配" : "无法确认当前播放项", !verified);
}
