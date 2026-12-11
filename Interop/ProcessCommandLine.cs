using System.Runtime.InteropServices;
using System.Text;

namespace AnyPath.Interop;

public static class ProcessCommandLine
{
    private const int ProcessCommandLineInformation = 60;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int StatusBufferTooSmall = unchecked((int)0xC0000023);

    public static string? TryGet(uint pid)
    {
        // Win8.1+ kernel query: works with PROCESS_QUERY_LIMITED_INFORMATION only and across WoW64.
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return null;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            var size = 1024;
            for (var i = 0; i < 3; i++)
            {
                buffer = Marshal.AllocHGlobal(size);
                var status = NativeMethods.NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, size, out var needed);
                if (status is StatusInfoLengthMismatch or StatusBufferTooSmall && needed is > 0 and <= 131_072)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = IntPtr.Zero;
                    size = needed + 64;
                    continue;
                }
                if (status != 0) return null;
                var len = Marshal.ReadInt16(buffer);
                var strPtr = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                return len > 0 && strPtr != IntPtr.Zero ? Marshal.PtrToStringUni(strPtr, len / 2) : null;
            }
            return null;
        }
        catch { return null; }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            NativeMethods.CloseHandle(handle);
        }
    }
}
