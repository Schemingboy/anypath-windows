using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnyPath.Core;

public sealed class AppConfig
{
    [JsonPropertyName("hotkey_spec")] public string HotkeySpec { get; set; } = "alt+2";
    [JsonPropertyName("hotkey_vk")] public uint HotkeyVirtualKey { get; set; } = 0x32;
    [JsonPropertyName("hotkey_modifiers")] public string[] HotkeyModifierNames { get; set; } = ["alt"];
    [JsonPropertyName("hotkey_label")] public string HotkeyLabel { get; set; } = "Alt+2";
    [JsonPropertyName("history_hotkey_spec")] public string HistoryHotkeySpec { get; set; } = "alt+e";
    [JsonPropertyName("shelf_hotkey_spec")] public string ShelfHotkeySpec { get; set; } = "alt+3";
    [JsonPropertyName("bridge_host")] public string BridgeHost { get; set; } = "127.0.0.1";
    [JsonPropertyName("bridge_port")] public int BridgePort { get; set; } = 17321;
    [JsonPropertyName("max_history")] public int MaxHistory { get; set; } = 20;
    [JsonPropertyName("max_visible_history")] public int MaxVisibleHistory { get; set; } = 20;
    [JsonPropertyName("quote_paths_with_spaces")] public bool QuotePathsWithSpaces { get; set; }
    [JsonPropertyName("enable_notifications")] public bool EnableNotifications { get; set; } = true;
    [JsonPropertyName("enable_browser_picker")] public bool EnableBrowserPicker { get; set; } = true;
    [JsonPropertyName("launch_at_login")] public bool LaunchAtLogin { get; set; }
    [JsonPropertyName("theme_mode")] public string ThemeMode { get; set; } = "system";
    [JsonPropertyName("shelf_pinned")] public bool ShelfPinned { get; set; }
    [JsonIgnore] public Shortcut Shortcut { get; private set; } = Shortcut.Default;
    [JsonIgnore] public Shortcut? HistoryShortcut { get; private set; } = Shortcut.DefaultHistory;
    [JsonIgnore] public Shortcut? ShelfShortcut { get; private set; } = Shortcut.DefaultShelf;
    [JsonIgnore] public string HistoryHotkeyLabel => HistoryShortcut?.Label ?? "未设置";
    [JsonIgnore] public string ShelfHotkeyLabel => ShelfShortcut?.Label ?? "未设置";

    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static AppConfig Load()
    {
        AppConfig? cfg = null;
        try { if (File.Exists(AppPaths.ConfigFile)) cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile), JsonOptions); }
        catch (Exception ex) { AppPaths.Log($"config load: {ex.Message}"); }
        cfg ??= new AppConfig();
        cfg.Normalize();
        return cfg;
    }

    public void Normalize()
    {
        ThemeMode = ThemeMode is "dark" or "light" ? ThemeMode : "system";
        BridgeHost = string.IsNullOrWhiteSpace(BridgeHost) ? "127.0.0.1" : BridgeHost.Trim();
        if (BridgePort is < 1 or > 65535) BridgePort = 17321;
        MaxHistory = Math.Clamp(MaxHistory, 1, 200);
        MaxVisibleHistory = Math.Clamp(MaxVisibleHistory, 1, 200);
        try { Shortcut = Shortcut.Parse(string.IsNullOrWhiteSpace(HotkeySpec) ? "alt+2" : HotkeySpec); }
        catch { Shortcut = Shortcut.Default; }
        HistoryShortcut = ParseOptional(HistoryHotkeySpec);
        ShelfShortcut = ParseOptional(ShelfHotkeySpec);
        SyncShortcutFields();
    }

    private static Shortcut? ParseOptional(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return null;
        try { return Shortcut.Parse(spec); }
        catch { return null; }
    }

    public Shortcut ApplyShortcut(string spec) { Shortcut = Shortcut.Parse(spec); SyncShortcutFields(); return Shortcut; }
    public Shortcut? ApplyHistoryShortcut(string? spec) { HistoryShortcut = ParseOptional(spec); SyncShortcutFields(); return HistoryShortcut; }
    public Shortcut? ApplyShelfShortcut(string? spec) { ShelfShortcut = ParseOptional(spec); SyncShortcutFields(); return ShelfShortcut; }

    private void SyncShortcutFields()
    {
        HotkeySpec = Shortcut.Spec; HotkeyLabel = Shortcut.Label; HotkeyVirtualKey = Shortcut.VirtualKey;
        var m = Shortcut.Modifiers;
        HotkeyModifierNames = new[] { (HotkeyModifiers.Control, "control"), (HotkeyModifiers.Alt, "alt"), (HotkeyModifiers.Shift, "shift"), (HotkeyModifiers.Win, "win") }
            .Where(x => m.HasFlag(x.Item1)).Select(x => x.Item2).ToArray();
        HistoryHotkeySpec = HistoryShortcut?.Spec ?? "";
        ShelfHotkeySpec = ShelfShortcut?.Spec ?? "";
    }

    public bool Save()
    {
        try
        {
            AppPaths.Ensure();
            var tmp = AppPaths.ConfigFile + $".tmp.{Environment.ProcessId}.{Guid.NewGuid():N}";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, AppPaths.ConfigFile, true);
            return true;
        }
        catch (Exception ex) { AppPaths.Log($"config save: {ex.Message}"); return false; }
    }

    public void CopyFrom(AppConfig o)
    {
        HotkeySpec = o.HotkeySpec; HistoryHotkeySpec = o.HistoryHotkeySpec; ShelfHotkeySpec = o.ShelfHotkeySpec;
        BridgeHost = o.BridgeHost; BridgePort = o.BridgePort; MaxHistory = o.MaxHistory; MaxVisibleHistory = o.MaxVisibleHistory;
        QuotePathsWithSpaces = o.QuotePathsWithSpaces; EnableNotifications = o.EnableNotifications; EnableBrowserPicker = o.EnableBrowserPicker;
        ThemeMode = o.ThemeMode;
        LaunchAtLogin = o.LaunchAtLogin; ShelfPinned = o.ShelfPinned;
        Normalize();
    }

    public AppConfig Clone() { var c = new AppConfig(); c.CopyFrom(this); return c; }
}
