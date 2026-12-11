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

    public static ResolvedResult? Capture(ForegroundApp app, bool quoteSpaces)
    {
        var path = FindMediaPath(app);
        return path is null ? null : ResolvedResult.FromPaths([path], "active-media", quoteSpaces);
    }

    private static string? FindMediaPath(ForegroundApp app)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new[] { app.WorkingDirectory ?? "", Path.Combine(home, "Videos"), Path.Combine(home, "Music"),
            Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.Desktop) };

        foreach (Match m in FileNameRe.Matches(app.Title))
        {
            var name = m.Groups["name"].Value.Trim();
            if (Path.IsPathRooted(name) && File.Exists(name)) return Path.GetFullPath(name);
            foreach (var r in roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var cand = Path.Combine(r, name);
                if (File.Exists(cand)) return cand;
            }
        }

        foreach (var arg in CommandLineArguments.Split(app.CommandLine).Skip(1))
        {
            var clean = PathUtil.UnquotePath(arg);
            if (File.Exists(clean) && HistoryStore.MediaExts.Contains(Path.GetExtension(clean)))
                return Path.GetFullPath(clean);
        }

        var open = OpenFileHandleResolver.FindOpenMedia(app.ProcessId);
        if (open is not null) return open;

        var titleNames = FileNameRe.Matches(app.Title).Select(m => m.Groups["name"].Value.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (titleNames.Count == 0) return null;

        string? hit = null;
        PathUtil.WalkFiles(roots.Skip(1), EmptySkip, 800, 5000, f =>
        {
            if (!titleNames.Contains(Path.GetFileName(f))) return true;
            hit = f;
            return false;
        });
        return hit;
    }
}
