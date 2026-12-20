using System.Runtime.InteropServices;
using System.Windows.Interop;
using AnyPath.Interop;

namespace AnyPath.Core;

public enum HotkeyAction { Capture = 0x4150, History = 0x4151, Shelf = 0x4152 }

public sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<HotkeyAction, Shortcut> _registered = [];
    private Dictionary<HotkeyAction, Shortcut>? _beforeRecording;
    private bool _disposed;

    public event Action? Pressed;
    public event Action<HotkeyAction>? ActionPressed;
    public Shortcut? Current => _registered.GetValueOrDefault(HotkeyAction.Capture);
    public Shortcut? GetShortcut(HotkeyAction action) => _registered.GetValueOrDefault(action);
    public bool IsActive => _registered.ContainsKey(HotkeyAction.Capture);
    public IntPtr Handle => _source.Handle;

    public HotkeyManager()
    {
        _source = new HwndSource(new HwndSourceParameters("AnyPath.HotkeySink") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(WndProc);
    }

    public bool TryRegister(Shortcut shortcut, out string error) => TryRegister(HotkeyAction.Capture, shortcut, out error);

    public bool TryRegister(HotkeyAction action, Shortcut? shortcut, out string error)
    {
        error = "";
        if (shortcut is not null && _registered.Any(kv => kv.Key != action && kv.Value == shortcut))
        {
            error = $"快捷键 {shortcut.Label} 已分配给 AnyPath 的另一项功能。";
            return false;
        }
        var hadPrev = _registered.TryGetValue(action, out var previous);
        Unregister(action);
        if (shortcut is null) return true;
        if (NativeMethods.RegisterHotKey(_source.Handle, (int)action, shortcut.RegisterModifiers, shortcut.VirtualKey))
        {
            _registered[action] = shortcut;
            return true;
        }
        var code = Marshal.GetLastWin32Error();
        if (hadPrev && previous is not null &&
            NativeMethods.RegisterHotKey(_source.Handle, (int)action, previous.RegisterModifiers, previous.VirtualKey))
            _registered[action] = previous;
        error = code == 1409
            ? $"快捷键 {shortcut.Label} 已被其他程序占用。"
            : $"无法注册 {shortcut.Label}（Win32 错误 {code}）。";
        return false;
    }

    public bool TryRegisterAll(Shortcut capture, Shortcut? history, Shortcut? shelf, out List<string> errors)
    {
        errors = [];
        var snapshot = new Dictionary<HotkeyAction, Shortcut>(_registered);
        UnregisterAll();
        if (!TryRegister(HotkeyAction.Capture, capture, out var capErr))
        {
            errors.Add(capErr);
            RestoreSnapshot(snapshot);
            return false;
        }
        if (history is not null && !TryRegister(HotkeyAction.History, history, out var histErr)) errors.Add($"历史弹窗：{histErr}");
        if (shelf is not null && !TryRegister(HotkeyAction.Shelf, shelf, out var shelfErr)) errors.Add($"收集栏：{shelfErr}");
        return true;
    }

    public void BeginRecording()
    {
        _beforeRecording = new Dictionary<HotkeyAction, Shortcut>(_registered);
        UnregisterAll();
    }

    public void CancelRecording()
    {
        if (_beforeRecording is null) return;
        var prev = _beforeRecording;
        _beforeRecording = null;
        RestoreSnapshot(prev);
    }

    public void Unregister() => UnregisterAll();

    public void Unregister(HotkeyAction action)
    {
        if (!_registered.Remove(action)) return;
        NativeMethods.UnregisterHotKey(_source.Handle, (int)action);
    }

    public void UnregisterAll()
    {
        foreach (var act in _registered.Keys.ToList()) NativeMethods.UnregisterHotKey(_source.Handle, (int)act);
        _registered.Clear();
    }

    private void RestoreSnapshot(Dictionary<HotkeyAction, Shortcut> snapshot)
    {
        UnregisterAll();
        foreach (var (act, sc) in snapshot) TryRegister(act, sc, out _);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && Enum.IsDefined(typeof(HotkeyAction), wParam.ToInt32()))
        {
            var action = (HotkeyAction)wParam.ToInt32();
            handled = true;
            if (action == HotkeyAction.Capture) Pressed?.Invoke();
            ActionPressed?.Invoke(action);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
