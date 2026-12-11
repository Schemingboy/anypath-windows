using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public static class OpenFileHandleResolver
{
    private const int SystemExtendedHandleInformation = 64;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    public static List<string> GetOpenFiles(uint pid, int timeoutMs = 800)
    {
        var results = new List<string>();
        var deadline = Environment.TickCount64 + timeoutMs;
        var buffer = IntPtr.Zero;
        var srcProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_DUP_HANDLE | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (srcProc == IntPtr.Zero) return results;

        try
        {
            var size = 2 * 1024 * 1024;
            var status = 0;
            while (size <= 256 * 1024 * 1024)
            {
                buffer = Marshal.AllocHGlobal(size);
                status = NativeMethods.NtQuerySystemInformation(SystemExtendedHandleInformation, buffer, size, out var needed);
                if (status == StatusInfoLengthMismatch)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = IntPtr.Zero;
                    size = Math.Max(needed, size * 2);
                    continue;
                }
                break;
            }
            if (status != 0 || buffer == IntPtr.Zero) return results;

            var count = Marshal.ReadIntPtr(buffer).ToInt64();
            var self = NativeMethods.GetCurrentProcess();
            var stride = Marshal.SizeOf<SYSTEM_HANDLE_TABLE_ENTRY_INFO_EX>();
            var basePtr = IntPtr.Add(buffer, IntPtr.Size * 2);
            var sb = new StringBuilder(2048);

            for (long i = 0; i < count && Environment.TickCount64 < deadline; i++)
            {
                var entry = Marshal.PtrToStructure<SYSTEM_HANDLE_TABLE_ENTRY_INFO_EX>(IntPtr.Add(basePtr, checked((int)(i * stride))));
                if (entry.UniqueProcessId.ToInt64() != pid) continue;
                // Skip access masks characteristic of blocking synchronous pipes that deadlock GetFinalPathNameByHandle.
                if (entry.GrantedAccess is 0x0012019F or 0x001A019F or 0x00120189) continue;

                var dup = IntPtr.Zero;
                try
                {
                    if (!NativeMethods.DuplicateHandle(srcProc, entry.HandleValue, self, out dup, 0, false, NativeMethods.DUPLICATE_SAME_ACCESS))
                        continue;
                    if (NativeMethods.GetFileType(dup) != NativeMethods.FILE_TYPE_DISK) continue;
                    sb.Clear();
                    var len = NativeMethods.GetFinalPathNameByHandle(dup, sb, (uint)sb.Capacity, 0);
                    if (len == 0 || len >= sb.Capacity) continue;
                    var path = NormalizeDevicePath(sb.ToString());
                    if (path.Length > 0 && File.Exists(path) && !results.Contains(path, StringComparer.OrdinalIgnoreCase))
                        results.Add(path);
                }
                catch { }
                finally { if (dup != IntPtr.Zero) NativeMethods.CloseHandle(dup); }
            }
        }
        catch (Exception ex) { AppPaths.Log($"open handle enumeration failed: {ex.Message}"); }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            NativeMethods.CloseHandle(srcProc);
        }
        return results.OrderByDescending(PathUtil.SafeLastWrite).ToList();
    }

    public static string? FindOpenMedia(uint pid, int timeoutMs = 900) =>
        GetOpenFiles(pid, timeoutMs).FirstOrDefault(p => HistoryStore.MediaExts.Contains(Path.GetExtension(p)));

    private static string NormalizeDevicePath(string p) =>
        p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + p[8..] :
        p.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase) ? p[4..] : p;
}
