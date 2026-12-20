using System.Windows.Media;
using Microsoft.Win32;

namespace AnyPath.UI;

public static class Theme
{
    private static readonly (string Key, string Dark, string Light)[] Palette =
    [
        ("BgBrush", "#18181B", "#F7F7F8"), ("SurfaceBrush", "#1F2024", "#FFFFFF"), ("SurfaceAltBrush", "#27282D", "#F0F1F3"),
        ("PickerBrush", "#245B8AF0", "#182A5BD7"),
        ("SegActiveBrush", "#32343D", "#FFFFFF"),
        ("BorderBrush", "#2F3138", "#E4E5E8"), ("TextBrush", "#F4F4F5", "#17181B"), ("MutedBrush", "#9A9DA6", "#62656D"),
        ("AccentBrush", "#5B8AF0", "#2A5BD7"), ("AccentFillBrush", "#2A5BD7", "#2A5BD7"), ("AccentSoftBrush", "#22304D", "#EAF0FE"), ("AccentTextBrush", "#8CB0FF", "#2A5BD7"),
        ("DangerBrush", "#F87171", "#D92D20"), ("DangerSoftBrush", "#3E1E20", "#FEECEB"), ("CodeBrush", "#15161A", "#F2F3F5"), ("HoverBrush", "#272930", "#F0F1F3"), ("ShadowBrush", "#000000", "#17181B")
    ];

    public static string Mode { get; private set; } = "system";
    public static bool IsDark { get; private set; }
    public static event EventHandler? Changed;

    public static void Initialize() { IsDark = ReadIsDark(); Apply(); SystemEvents.UserPreferenceChanged += OnPrefChanged; }
    public static void Shutdown() => SystemEvents.UserPreferenceChanged -= OnPrefChanged;

    private static void OnPrefChanged(object? s, UserPreferenceChangedEventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(Refresh);
    }

    public static void ApplyMode(bool dark)
    {
        IsDark = dark;
        Apply();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Select(string mode)
    {
        Mode = mode;
        Refresh();
    }

    public static void Refresh()
    {
        var dark = Mode switch { "dark" => true, "light" => false, _ => ReadIsDark() };
        if (dark == IsDark) return;
        ApplyMode(dark);
    }

    private static bool ReadIsDark()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is int i && i == 0; }
        catch { return false; }
    }

    private static void Apply()
    {
        if (Application.Current is null) return;
        foreach (var (key, dark, light) in Palette)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(IsDark ? dark : light));
            b.Freeze();
            Application.Current.Resources[key] = b;
        }
    }
}
