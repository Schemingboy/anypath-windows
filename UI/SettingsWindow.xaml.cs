using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.UI;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _draft, _current;
    private readonly HotkeyManager? _hotkey;
    private HotkeyAction? _recordingAction;
    private bool _loading = true;

    public SettingsWindow(AppConfig config, HotkeyManager? hotkey)
    {
        InitializeComponent();
        _current = config;
        _draft = config.Clone(); _hotkey = hotkey;
        SyncThemeSelection();
        QuotePathsCheck.IsChecked = _draft.QuotePathsWithSpaces;
        NotificationsCheck.IsChecked = _draft.EnableNotifications;
        BrowserPickerCheck.IsChecked = _draft.EnableBrowserPicker;
        LaunchAtLoginCheck.IsEnabled = hotkey != null;
        LaunchAtLoginCheck.IsChecked = hotkey != null && StartupManager.IsEnabled();
        if (hotkey == null) FooterStatus.Text = "预览 · 不会改动个人设置";
        MaxHistoryBox.Text = _draft.MaxHistory.ToString();
        BridgeText.Text = $"http://{_draft.BridgeHost}:{_draft.BridgePort}/";
        RefreshHotkeyLabels();
        _loading = false;
        Theme.Changed += OnThemeChanged;
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) => Focus();
    }

    private void OnThemeChanged(object? s, EventArgs e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);

    private void SyncThemeSelection()
    {
        var option = _draft.ThemeMode switch { "light" => ThemeLight, "dark" => ThemeDark, _ => ThemeSystem };
        option.IsChecked = true;
    }

    private void ThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not System.Windows.Controls.RadioButton { Tag: string mode } || _draft.ThemeMode == mode) return;
        // A color choice must not re-register global shortcuts or touch the startup setting.
        var previous = _current.ThemeMode;
        _current.ThemeMode = mode;
        if (_hotkey != null && !_current.Save())
        {
            _current.ThemeMode = previous;
            SyncThemeSelection();
            FooterStatus.Text = "主题保存失败，已还原";
            return;
        }
        _draft.ThemeMode = mode;
        Theme.Select(mode);
        FooterStatus.Text = _hotkey == null ? "预览 · 本次有效" : "已保存外观主题";
    }

    private void RefreshHotkeyLabels()
    {
        HotkeyText.Text = _draft.HotkeyLabel;
        HistoryHotkeyText.Text = _draft.HistoryHotkeyLabel;
        ShelfHotkeyText.Text = _draft.ShelfHotkeyLabel;
        RecordCaptureBtn.Content = _recordingAction == HotkeyAction.Capture ? "等待按键…" : "录制";
        RecordHistoryBtn.Content = _recordingAction == HotkeyAction.History ? "等待按键…" : "录制";
        RecordShelfBtn.Content = _recordingAction == HotkeyAction.Shelf ? "等待按键…" : "录制";
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_recordingAction is null)
        {
            if (e.Key == Key.Escape) { if (!e.IsRepeat) Close_Click(this, e); e.Handled = true; return; }
            if (e.Key == Key.Enter && MaxHistoryBox.IsKeyboardFocusWithin) { CommitMaxHistory(); e.Handled = true; return; }
            base.OnPreviewKeyDown(e);
            return;
        }
        e.Handled = true;
        if (e.Key == Key.Escape) { StopRecording("已取消录制"); return; }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!Shortcut.TryFromKeyEvent(key, Keyboard.Modifiers, out var sc, out var err) || sc is null) { ShowRecordStatus(err); return; }
        var target = _recordingAction.Value;
        var prev = _draft.Clone();
        ApplyDraftHotkey(target, sc.Spec);
        _recordingAction = null;
        if (!CommitDraft($"已更新为 {sc.Label}"))
        {
            _draft.CopyFrom(prev);
            _hotkey?.CancelRecording();
            RefreshHotkeyLabels();
            ShowRecordStatus($"{sc.Label} 已被占用，请换一个组合键");
            return;
        }
        RefreshHotkeyLabels();
        ShowRecordStatus($"已更新为 {sc.Label}");
    }

    private void ApplyDraftHotkey(HotkeyAction action, string? spec)
    {
        if (action == HotkeyAction.Capture && spec is not null) _draft.ApplyShortcut(spec);
        else if (action == HotkeyAction.History) _draft.ApplyHistoryShortcut(spec);
        else if (action == HotkeyAction.Shelf) _draft.ApplyShelfShortcut(spec);
    }

    private void RecordButton_Click(object s, RoutedEventArgs e)
    {
        if (s is not System.Windows.Controls.Button { Tag: string tag } || !Enum.TryParse<HotkeyAction>(tag, out var action)) return;
        if (_recordingAction is null) _hotkey?.BeginRecording();
        _recordingAction = action;
        RefreshHotkeyLabels();
        ShowRecordStatus("请按组合键，Esc 取消");
        Focus(); Keyboard.Focus(this);
    }

    private void ResetButton_Click(object s, RoutedEventArgs e)
    {
        if (_recordingAction is not null) { _recordingAction = null; _hotkey?.CancelRecording(); }
        _draft.ApplyShortcut("alt+2");
        if (CommitDraft("已恢复默认 Alt+2")) ShowRecordStatus("已恢复默认 Alt+2");
        RefreshHotkeyLabels();
    }

    private void ClearHotkey_Click(object s, RoutedEventArgs e)
    {
        if (s is not System.Windows.Controls.Button { Tag: string tag } || !Enum.TryParse<HotkeyAction>(tag, out var action)) return;
        if (_recordingAction is not null) { _recordingAction = null; _hotkey?.CancelRecording(); }
        ApplyDraftHotkey(action, null);
        CommitDraft("已清除快捷键");
        ShowRecordStatus("");
        RefreshHotkeyLabels();
    }

    private void StopRecording(string msg)
    {
        _recordingAction = null;
        _hotkey?.CancelRecording();
        RefreshHotkeyLabels();
        ShowRecordStatus(msg);
    }

    private void ShowRecordStatus(string msg)
    {
        RecordStatus.Text = msg;
        RecordStatus.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ToggleChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        _draft.QuotePathsWithSpaces = QuotePathsCheck.IsChecked == true;
        _draft.EnableNotifications = NotificationsCheck.IsChecked == true;
        _draft.EnableBrowserPicker = BrowserPickerCheck.IsChecked == true;
        _draft.LaunchAtLogin = LaunchAtLoginCheck.IsChecked == true;
        CommitDraft("已自动保存");
    }

    private void MaxHistoryBox_LostFocus(object s, RoutedEventArgs e) { if (!_loading) CommitMaxHistory(); }

    private void CommitMaxHistory()
    {
        if (!int.TryParse(MaxHistoryBox.Text.Trim(), out var max) || max is < 1 or > 200)
        {
            FooterStatus.Text = "历史条数需要是 1-200 的整数";
            MaxHistoryBox.Text = _draft.MaxHistory.ToString();
            return;
        }
        if (max == _draft.MaxHistory && max == _draft.MaxVisibleHistory) return;
        _draft.MaxHistory = max;
        _draft.MaxVisibleHistory = max;
        CommitDraft($"已保留最近 {max} 条历史");
    }

    private bool CommitDraft(string okMessage)
    {
        var ok = App.CurrentApp?.ApplySettings(_draft, silent: true) == true;
        FooterStatus.Text = ok ? _hotkey == null ? "预览 · 未写入个人设置" : okMessage : "保存失败，请检查提示。";
        return ok;
    }

    private void Close_Click(object s, RoutedEventArgs e)
    {
        if (_recordingAction is not null) StopRecording("已取消录制。");
        CommitMaxHistory();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        Theme.Changed -= OnThemeChanged;
        if (_recordingAction is not null) _hotkey?.CancelRecording();
        base.OnClosed(e);
        App.CurrentApp?.OnSettingsClosed();
    }

    private void Header_MouseLeftButtonDown(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } }
    private void OpenPanel_Click(object s, RoutedEventArgs e) => App.CurrentApp?.OpenHistoryPanel();
    private void OpenCaptures_Click(object s, RoutedEventArgs e) => App.CurrentApp?.OpenCapturesFolder();
}
