using System.Text.RegularExpressions;
using System.Windows.Input;

namespace AnyPath.Core;

[Flags]
public enum HotkeyModifiers : uint { None = 0, Alt = 1, Control = 2, Shift = 4, Win = 8, NoRepeat = 0x4000 }

public sealed record Shortcut(string Spec, string Label, uint VirtualKey, HotkeyModifiers Modifiers)
{
    private static readonly (uint Vk, string Spec, string Label, string[] Aliases)[] KeyTable = BuildKeyTable();
    private static readonly Dictionary<string, (uint Vk, string Spec, string Label)> ByAlias = KeyTable
        .SelectMany(k => k.Aliases.Prepend(k.Spec).Select(a => (a, (k.Vk, k.Spec, k.Label))))
        .ToDictionary(x => x.a, x => x.Item2, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<uint, (string Spec, string Label)> ByVk = KeyTable.ToDictionary(k => k.Vk, k => (k.Spec, k.Label));

    public static Shortcut Default { get; } = Parse("alt+2");
    public static Shortcut DefaultHistory { get; } = Parse("alt+e");
    public static Shortcut DefaultShelf { get; } = Parse("alt+3");
    public uint RegisterModifiers => (uint)(Modifiers | HotkeyModifiers.NoRepeat);

    private static (uint, string, string, string[])[] BuildKeyTable()
    {
        var list = new List<(uint, string, string, string[])>(80);
        for (var c = 'a'; c <= 'z'; c++) list.Add(((uint)char.ToUpperInvariant(c), c.ToString(), char.ToUpperInvariant(c).ToString(), []));
        for (var c = '0'; c <= '9'; c++) list.Add((c, c.ToString(), c.ToString(), []));
        for (var n = 1; n <= 24; n++) list.Add(((uint)(0x6F + n), $"f{n}", $"F{n}", []));
        for (var n = 0; n <= 9; n++) list.Add(((uint)(0x60 + n), $"num{n}", $"Num{n}", []));
        list.AddRange([
            (0x20u, "space", "Space", []), (0x09u, "tab", "Tab", []), (0x0Du, "enter", "Enter", ["return"]),
            (0x1Bu, "esc", "Esc", ["escape"]), (0x08u, "backspace", "Backspace", []), (0x2Eu, "delete", "Delete", ["del"]),
            (0x2Du, "insert", "Insert", ["ins"]), (0x24u, "home", "Home", []), (0x23u, "end", "End", []),
            (0x21u, "pageup", "PageUp", ["pgup"]), (0x22u, "pagedown", "PageDown", ["pgdn"]),
            (0x25u, "left", "Left", []), (0x26u, "up", "Up", []), (0x27u, "right", "Right", []), (0x28u, "down", "Down", []),
            (0xBDu, "-", "-", []), (0xBBu, "=", "=", []), (0xDBu, "[", "[", []), (0xDDu, "]", "]", []),
            (0xBAu, ";", ";", []), (0xDEu, "'", "'", []), (0xBCu, ",", ",", []), (0xBEu, ".", ".", []),
            (0xBFu, "/", "/", []), (0xDCu, "\\", "\\", []), (0xC0u, "`", "`", [])
        ]);
        return list.ToArray();
    }

    public static Shortcut Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("快捷键不能为空，例如 ctrl+2。");
        var text = raw.Trim().Replace("⌘", "ctrl+").Replace("⌥", "alt+").Replace("⌃", "ctrl+").Replace("⇧", "shift+");
        var mods = HotkeyModifiers.None;
        string? keyToken = null;
        foreach (var tok in Regex.Split(text, @"[\s+]+").Where(t => t.Length > 0))
        {
            switch (tok.ToLowerInvariant())
            {
                case "ctrl" or "control" or "ctl" or "cmd" or "command" or "meta": mods |= HotkeyModifiers.Control; break;
                case "alt" or "opt" or "option": mods |= HotkeyModifiers.Alt; break;
                case "shift": mods |= HotkeyModifiers.Shift; break;
                case "win" or "windows" or "super": mods |= HotkeyModifiers.Win; break;
                case var k:
                    if (keyToken is not null) throw new ArgumentException($"快捷键包含多个主键：{keyToken} 和 {tok}。");
                    keyToken = k; break;
            }
        }
        if (keyToken is null) throw new ArgumentException("缺少主键，例如 ctrl+2。");
        if (!ByAlias.TryGetValue(keyToken, out var e)) throw new ArgumentException($"不支持的按键：{keyToken}。");
        return Build(mods, e.Vk, e.Spec, e.Label);
    }

    public static bool TryFromKeyEvent(Key key, ModifierKeys modifiers, out Shortcut? shortcut, out string error)
    {
        shortcut = null; error = "";
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None)
        { error = "请再按一个主键，例如 Ctrl+2。"; return false; }
        var mods = (modifiers.HasFlag(ModifierKeys.Control) ? HotkeyModifiers.Control : 0) |
                   (modifiers.HasFlag(ModifierKeys.Alt) ? HotkeyModifiers.Alt : 0) |
                   (modifiers.HasFlag(ModifierKeys.Shift) ? HotkeyModifiers.Shift : 0) |
                   (modifiers.HasFlag(ModifierKeys.Windows) ? HotkeyModifiers.Win : 0);
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0 || !ByVk.TryGetValue(vk, out var e)) { error = "这个按键暂不支持，请换一个。"; return false; }
        if (mods == HotkeyModifiers.None && vk is < 0x70 or > 0x87) { error = "普通按键必须搭配 Ctrl / Alt / Shift / Win。"; return false; }
        shortcut = Build(mods, vk, e.Spec, e.Label);
        return true;
    }

    private static Shortcut Build(HotkeyModifiers mods, uint vk, string keySpec, string keyLabel)
    {
        if (mods == HotkeyModifiers.None && vk is < 0x70 or > 0x87)
            throw new ArgumentException("普通按键必须搭配 Ctrl / Alt / Shift / Win，例如 ctrl+2。");
        var active = new[] { (HotkeyModifiers.Control, "ctrl", "Ctrl"), (HotkeyModifiers.Alt, "alt", "Alt"), (HotkeyModifiers.Shift, "shift", "Shift"), (HotkeyModifiers.Win, "win", "Win") }
            .Where(x => mods.HasFlag(x.Item1)).ToList();
        return new Shortcut(string.Join("+", active.Select(x => x.Item2).Append(keySpec)),
            string.Join("+", active.Select(x => x.Item3).Append(keyLabel)), vk, mods);
    }
}
