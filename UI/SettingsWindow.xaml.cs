using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.UI;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _draft;
    private readonly HotkeyManager _hotkey;
    private readonly Shortcut _originalShortcut;
    private bool _recording, _saved;

    public SettingsWindow(AppConfig config, HotkeyManager hotkey)
    {
        InitializeComponent();
        NativeMethods.GetCursorPos(out var pt);
        var (area, _) = NativeMethods.GetMonitorWorkAreaDip(pt);
        Height = MaxHeight = Math.Max(480, Math.Min(640, area.Height - 40));
        _draft = config.Clone(); _hotkey = hotkey; _originalShortcut = hotkey.Current ?? _draft.Shortcut;
        QuotePathsCheck.IsChecked = _draft.QuotePathsWithSpaces;
        NotificationsCheck.IsChecked = _draft.EnableNotifications;
        BrowserPickerCheck.IsChecked = _draft.EnableBrowserPicker;
        LaunchAtLoginCheck.IsChecked = StartupManager.IsEnabled();
        MaxHistoryBox.Text = _draft.MaxHistory.ToString();
        HotkeyText.Text = _draft.HotkeyLabel;
        BridgeText.Text = $"http://{_draft.BridgeHost}:{_draft.BridgePort}/";
        Theme.Changed += OnThemeChanged;
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) => { Left = area.Left + Math.Max(0, (area.Width - ActualWidth) / 2); Top = area.Top + 24; Focus(); };
    }

    private void OnThemeChanged(object? s, EventArgs e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_recording) { if (e.Key == Key.Escape) { Cancel_Click(this, e); e.Handled = true; return; } base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        if (e.Key == Key.Escape) { StopRecording("已取消录制，保留原快捷键。"); return; }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!Shortcut.TryFromKeyEvent(key, Keyboard.Modifiers, out var sc, out var err) || sc is null) { RecordStatus.Text = err; return; }
        if (!_hotkey.TryRegister(sc, out err)) { RecordStatus.Text = err + " 请换一个组合键。"; return; }
        _draft.ApplyShortcut(sc.Spec); HotkeyText.Text = sc.Label; RecordButton.Content = "重新录制";
        RecordStatus.Text = $"已录制 {sc.Label}，点击保存生效。"; FooterStatus.Text = "快捷键已临时切换，取消会还原。";
        _recording = false;
    }

    private void RecordButton_Click(object s, RoutedEventArgs e)
    {
        _hotkey.BeginRecording(); _recording = true;
        RecordButton.Content = "等待按键…"; RecordStatus.Text = "请按下新的组合键；按 Esc 取消。";
        Focus(); Keyboard.Focus(this);
    }

    private void ResetButton_Click(object s, RoutedEventArgs e)
    {
        _recording = false; _draft.ApplyShortcut("ctrl+2");
        HotkeyText.Text = _draft.HotkeyLabel; RecordButton.Content = "录制快捷键";
        RecordStatus.Text = "已恢复默认 Ctrl+2，点击保存生效。"; FooterStatus.Text = "尚未保存。";
        _hotkey.TryRegister(_draft.Shortcut, out _);
    }

    private void StopRecording(string msg)
    {
        _recording = false; RecordButton.Content = "录制快捷键"; RecordStatus.Text = msg;
        _hotkey.TryRegister(_originalShortcut, out _); _draft.ApplyShortcut(_originalShortcut.Spec); HotkeyText.Text = _originalShortcut.Label;
    }

    private void Save_Click(object s, RoutedEventArgs e)
    {
        if (_recording) StopRecording("已自动取消录制。");
        if (!int.TryParse(MaxHistoryBox.Text.Trim(), out var max) || max is < 1 or > 200)
        { RecordStatus.Text = "历史条数需要是 1–200 的整数。"; MaxHistoryBox.Focus(); return; }
        _draft.MaxHistory = max; _draft.QuotePathsWithSpaces = QuotePathsCheck.IsChecked == true;
        _draft.EnableNotifications = NotificationsCheck.IsChecked == true;
        _draft.EnableBrowserPicker = BrowserPickerCheck.IsChecked == true;
        _draft.LaunchAtLogin = LaunchAtLoginCheck.IsChecked == true;
        if (App.CurrentApp?.ApplySettings(_draft) == false) { RecordStatus.Text = "快捷键未生效，请换一个组合键。"; _hotkey.TryRegister(_originalShortcut, out _); return; }
        StartupManager.SetEnabled(_draft.LaunchAtLogin);
        _draft.Save(); _saved = true; Close();
    }

    private void Cancel_Click(object s, RoutedEventArgs e) { _saved = false; Close(); }

    protected override void OnClosed(EventArgs e)
    {
        Theme.Changed -= OnThemeChanged;
        if (!_saved && (_recording || _draft.Shortcut.Spec != _originalShortcut.Spec)) _hotkey.TryRegister(_originalShortcut, out _);
        base.OnClosed(e);
        App.CurrentApp?.OnSettingsClosed();
    }

    private void Header_MouseLeftButtonDown(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } }
    private void OpenPanel_Click(object s, RoutedEventArgs e) => App.CurrentApp?.OpenHistoryPanel();
    private void OpenCaptures_Click(object s, RoutedEventArgs e) => App.CurrentApp?.OpenCapturesFolder();
}
