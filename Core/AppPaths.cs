using System.IO;

namespace AnyPath.Core;

public static class AppPaths
{
    private const long MaxLogBytes = 1_048_576;
    private static readonly object LogLock = new();
    private static string? _fallbackRoot;

    public static string DataRoot => Env("ANYPATH_DATA_ROOT") ?? _fallbackRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnyPath");
    public static string ConfigRoot => Env("ANYPATH_CONFIG_ROOT") ?? (_fallbackRoot is not null ? Path.Combine(_fallbackRoot, "config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnyPath"));
    public static string HistoryFile => Path.Combine(DataRoot, "history.json");
    public static string CaptureDir => Path.Combine(DataRoot, "captures");
    public static string ConfigFile => Path.Combine(ConfigRoot, "config.json");
    public static string LogFile => Path.Combine(DataRoot, "anypath.log");

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v && !string.IsNullOrWhiteSpace(v) ? v : null;

    public static void Ensure()
    {
        try { Directory.CreateDirectory(DataRoot); Directory.CreateDirectory(CaptureDir); Directory.CreateDirectory(ConfigRoot); return; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        foreach (var dir in new[] { Path.Combine(Path.GetTempPath(), "AnyPath"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AnyPath"), Path.Combine(AppContext.BaseDirectory, "AnyPathData") })
            try { Directory.CreateDirectory(dir); _fallbackRoot = dir; Directory.CreateDirectory(CaptureDir); Directory.CreateDirectory(ConfigRoot); return; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        throw new IOException("无法创建 AnyPath 数据目录。");
    }

    public static void Log(string message)
    {
        lock (LogLock)
            try
            {
                Ensure();
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > MaxLogBytes) File.Move(LogFile, LogFile + ".1", true);
                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch { }
    }
}
