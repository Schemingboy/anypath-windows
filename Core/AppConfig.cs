using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnyPath.Core;

public sealed class AppConfig
{
    [JsonPropertyName("hotkey_spec")] public string HotkeySpec { get; set; } = "ctrl+2";
    [JsonPropertyName("hotkey_vk")] public uint HotkeyVirtualKey { get; set; } = 0x32;
    [JsonPropertyName("hotkey_modifiers")] public string[] HotkeyModifierNames { get; set; } = ["control"];
    [JsonPropertyName("hotkey_label")] public string HotkeyLabel { get; set; } = "Ctrl+2";
    [JsonPropertyName("bridge_host")] public string BridgeHost { get; set; } = "127.0.0.1";
    [JsonPropertyName("bridge_port")] public int BridgePort { get; set; } = 17321;
    [JsonPropertyName("max_history")] public int MaxHistory { get; set; } = 20;
    [JsonPropertyName("max_visible_history")] public int MaxVisibleHistory { get; set; } = 12;
    [JsonPropertyName("quote_paths_with_spaces")] public bool QuotePathsWithSpaces { get; set; }
    [JsonPropertyName("enable_notifications")] public bool EnableNotifications { get; set; } = true;
    [JsonPropertyName("enable_browser_picker")] public bool EnableBrowserPicker { get; set; } = true;
    [JsonPropertyName("launch_at_login")] public bool LaunchAtLogin { get; set; }
    [JsonIgnore] public Shortcut Shortcut { get; private set; } = Shortcut.Default;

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
        BridgeHost = string.IsNullOrWhiteSpace(BridgeHost) ? "127.0.0.1" : BridgeHost.Trim();
        if (BridgePort is < 1 or > 65535) BridgePort = 17321;
        MaxHistory = Math.Clamp(MaxHistory, 1, 200);
        MaxVisibleHistory = Math.Clamp(MaxVisibleHistory, 1, 30);
        try { Shortcut = Shortcut.Parse(string.IsNullOrWhiteSpace(HotkeySpec) ? "ctrl+2" : HotkeySpec); }
        catch { Shortcut = Shortcut.Default; }
        SyncShortcutFields();
    }

    public Shortcut ApplyShortcut(string spec) { Shortcut = Shortcut.Parse(spec); SyncShortcutFields(); return Shortcut; }

    private void SyncShortcutFields()
    {
        HotkeySpec = Shortcut.Spec; HotkeyLabel = Shortcut.Label; HotkeyVirtualKey = Shortcut.VirtualKey;
        var m = Shortcut.Modifiers;
        HotkeyModifierNames = new[] { (HotkeyModifiers.Control, "control"), (HotkeyModifiers.Alt, "alt"), (HotkeyModifiers.Shift, "shift"), (HotkeyModifiers.Win, "win") }
            .Where(x => m.HasFlag(x.Item1)).Select(x => x.Item2).ToArray();
    }

    public void Save()
    {
        try
        {
            AppPaths.Ensure();
            var tmp = AppPaths.ConfigFile + $".tmp.{Environment.ProcessId}.{Guid.NewGuid():N}";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, AppPaths.ConfigFile, true);
        }
        catch (Exception ex) { AppPaths.Log($"config save: {ex.Message}"); }
    }

    public void CopyFrom(AppConfig o)
    {
        HotkeySpec = o.HotkeySpec; BridgeHost = o.BridgeHost; BridgePort = o.BridgePort; MaxHistory = o.MaxHistory; MaxVisibleHistory = o.MaxVisibleHistory;
        QuotePathsWithSpaces = o.QuotePathsWithSpaces; EnableNotifications = o.EnableNotifications; EnableBrowserPicker = o.EnableBrowserPicker; LaunchAtLogin = o.LaunchAtLogin;
        Normalize();
    }

    public AppConfig Clone() { var c = new AppConfig(); c.CopyFrom(this); return c; }
}
