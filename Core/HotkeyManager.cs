using System.Runtime.InteropServices;
using System.Windows.Interop;
using AnyPath.Interop;

namespace AnyPath.Core;

public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0x4150;
    private readonly HwndSource _source;
    private Shortcut? _current;
    private Shortcut? _beforeRecording;
    private bool _disposed;

    public event Action? Pressed;
    public Shortcut? Current => _current;
    public bool IsActive => _current is not null;
    public IntPtr Handle => _source.Handle;

    public HotkeyManager()
    {
        _source = new HwndSource(new HwndSourceParameters("AnyPath.HotkeySink") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(WndProc);
    }

    public bool TryRegister(Shortcut shortcut, out string error)
    {
        error = "";
        var previous = _current;
        Unregister();
        if (NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, shortcut.RegisterModifiers, shortcut.VirtualKey))
        {
            _current = shortcut;
            return true;
        }
        var code = Marshal.GetLastWin32Error();
        if (previous is not null &&
            NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, previous.RegisterModifiers, previous.VirtualKey))
            _current = previous;
        error = code == 1409
            ? $"快捷键 {shortcut.Label} 已被其他程序占用。"
            : $"无法注册 {shortcut.Label}（Win32 错误 {code}）。";
        return false;
    }

    public void BeginRecording() { _beforeRecording = _current; Unregister(); }

    public void CancelRecording()
    {
        if (_beforeRecording is null) return;
        TryRegister(_beforeRecording, out _);
        _beforeRecording = null;
    }

    public void Unregister()
    {
        if (_current is null) return;
        NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
        _current = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unregister();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
