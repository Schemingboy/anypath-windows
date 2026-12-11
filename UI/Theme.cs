using System.Windows.Media;
using Microsoft.Win32;

namespace AnyPath.UI;

public static class Theme
{
    private static readonly (string Key, string Dark, string Light)[] Palette =
    [
        ("BgBrush", "#0B1120", "#F8FAFC"), ("SurfaceBrush", "#111827", "#FFFFFF"), ("SurfaceAltBrush", "#1E293B", "#F1F5F9"),
        ("BorderBrush", "#1F2937", "#E2E8F0"), ("TextBrush", "#F1F5F9", "#0F172A"), ("MutedBrush", "#94A3B8", "#64748B"),
        ("AccentBrush", "#38BDF8", "#0284C7"), ("AccentSoftBrush", "#082F49", "#E0F2FE"), ("AccentTextBrush", "#7DD3FC", "#0369A1"),
        ("DangerBrush", "#F87171", "#DC2626"), ("CodeBrush", "#0F172A", "#F1F5F9"), ("HoverBrush", "#1E293B", "#F1F5F9"), ("ShadowBrush", "#000000", "#0F172A")
    ];

    public static bool IsDark { get; private set; }
    public static event EventHandler? Changed;

    public static void Initialize() { IsDark = ReadIsDark(); Apply(); SystemEvents.UserPreferenceChanged += OnPrefChanged; }
    public static void Shutdown() => SystemEvents.UserPreferenceChanged -= OnPrefChanged;

    private static void OnPrefChanged(object? s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color) Application.Current?.Dispatcher.BeginInvoke(Refresh);
    }

    public static void Refresh()
    {
        var dark = ReadIsDark();
        if (dark == IsDark) return;
        IsDark = dark; Apply(); Changed?.Invoke(null, EventArgs.Empty);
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
