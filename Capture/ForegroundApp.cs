using System.Diagnostics;
using System.IO;
using AnyPath.Interop;

namespace AnyPath.Capture;

public sealed class ForegroundApp
{
    public IntPtr Hwnd { get; init; }
    public uint ProcessId { get; init; }
    public string ProcessName { get; init; } = "";
    public string ExePath { get; init; } = "";
    public string Title { get; init; } = "";
    public string ClassName { get; init; } = "";
    public RECT Bounds { get; init; }
    public string CommandLine { get; init; } = "";
    public bool IsExplorer => ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
    public bool IsOwnProcess => ProcessId == (uint)Environment.ProcessId;

    public static ForegroundApp? Get()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        var pid = 0u;
        if (hwnd != IntPtr.Zero) NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
        if (uint.TryParse(Environment.GetEnvironmentVariable("ANYPATH_TARGET_PID"), out var forcedPid))
            try { using var p = Process.GetProcessById((int)forcedPid); if (p.MainWindowHandle != IntPtr.Zero) { hwnd = p.MainWindowHandle; pid = forcedPid; } } catch { }
        if (hwnd == IntPtr.Zero || pid == 0) return null;

        string name = "", exe = "";
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; try { exe = p.MainModule?.FileName ?? ""; } catch { } } catch { }
        NativeMethods.GetWindowRect(hwnd, out var bounds);
        return new() { Hwnd = hwnd, ProcessId = pid, ProcessName = name, ExePath = exe, Title = NativeMethods.GetWindowTitle(hwnd), ClassName = NativeMethods.GetWindowClass(hwnd), Bounds = bounds, CommandLine = ProcessCommandLine.TryGet(pid) ?? "" };
    }

    public string? WorkingDirectory
    {
        get
        {
            try
            {
                foreach (var a in CommandLineArguments.Split(CommandLine)) if (Directory.Exists(a)) return Path.GetFullPath(a);
                return string.IsNullOrWhiteSpace(ExePath) ? null : Path.GetDirectoryName(ExePath);
            }
            catch { return null; }
        }
    }
}

public static class CommandLineArguments
{
    public static List<string> Split(string cmd)
    {
        var res = new List<string>();
        if (string.IsNullOrWhiteSpace(cmd)) return res;
        var sb = new System.Text.StringBuilder();
        var q = false;
        foreach (var c in cmd)
        {
            if (c == '"') q = !q;
            else if (char.IsWhiteSpace(c) && !q) { if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); } }
            else sb.Append(c);
        }
        if (sb.Length > 0) res.Add(sb.ToString());
        return res;
    }
}
