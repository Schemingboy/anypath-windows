using System.IO;
using Microsoft.Win32;

namespace AnyPath.Core;

public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AnyPath";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string v && v.Length > 0;
        }
        catch { return false; }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return false;
            if (!enabled) { key.DeleteValue(ValueName, false); return true; }
            var exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0) return false;
            if (Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                var asm = System.Reflection.Assembly.GetEntryAssembly()?.Location ?? "";
                if (asm.Length == 0) return false;
                key.SetValue(ValueName, $"\"{exe}\" \"{asm}\" --tray");
            }
            else key.SetValue(ValueName, $"\"{exe}\" --tray");
            return true;
        }
        catch (Exception ex) { AppPaths.Log($"startup registry failed: {ex.Message}"); return false; }
    }
}
