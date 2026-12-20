using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using AnyPath.Interop;

namespace AnyPath.UI;

public sealed class ToastWindow : Window
{
    private static ToastWindow? _current;
    private readonly TextBlock _title, _detail, _glyph;
    private readonly Border _icon;
    private readonly DispatcherTimer _timer;
    private int _showGen;
    private bool _isProgress;

    private ToastWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
        Width = 360; SizeToContent = SizeToContent.Manual; MaxHeight = 200;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");

        _title = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _detail = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 68, Margin = new Thickness(0, 2, 0, 0) };
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _glyph = new TextBlock { Text = "✓", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _icon = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Child = _glyph, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };

        var stack = new StackPanel(); stack.Children.Add(_title); stack.Children.Add(_detail);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_icon, 0); Grid.SetColumn(stack, 1); grid.Children.Add(_icon); grid.Children.Add(stack);

        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Child = grid, Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Opacity = 0.16 } };
        border.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        Content = border;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _timer.Tick += (_, _) => HideAnimated();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => { if (IsVisible) _timer.Start(); };
        MouseLeftButtonDown += (_, _) => HideAnimated();
        Theme.Changed += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW));
            NativeMethods.ApplyWindowChrome(hwnd);
        };
    }

    public static void Show(string title, string detail, bool error = false) =>
        Application.Current?.Dispatcher.BeginInvoke(() => { _current ??= new ToastWindow(); _current.Display(title, detail, error, progress: false); });

    public static void ShowProgress(string title, string detail) =>
        Application.Current?.Dispatcher.BeginInvoke(() => { _current ??= new ToastWindow(); _current.Display(title, detail, error: false, progress: true); });

    public static void DismissProgress() =>
        Application.Current?.Dispatcher.BeginInvoke(() => { if (_current is { _isProgress: true }) _current.HideAnimated(); });

    internal static void Shutdown() { _current?.Close(); _current = null; }

    private void Display(string title, string detail, bool error, bool progress)
    {
        ++_showGen;
        _isProgress = progress;
        _title.Text = title;
        _detail.Text = detail;
        _detail.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
        _icon.SetResourceReference(Border.BackgroundProperty, error ? "DangerBrush" : "AccentSoftBrush");
        _glyph.Text = error ? "!" : progress ? "…" : "✓";
        if (error) _glyph.Foreground = Brushes.White; else _glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        var compact = !error && !progress && _detail.Visibility == Visibility.Collapsed && !App.Trial("wide-toast");
        _icon.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        var border = (Border)Content;
        border.Padding = compact ? new Thickness(12, 7, 12, 7) : new Thickness(12, 10, 12, 10);
        _timer.Interval = TimeSpan.FromSeconds(error ? 4.0 : progress ? 8.0 : compact ? 1.25 : 2.2);

        var pt = MonitorArea.Cursor();
        var area = MonitorArea.At(pt);
        border.Measure(new Size(360, MaxHeight));
        var width = compact ? Math.Max(64, Math.Ceiling(border.DesiredSize.Width) + 2) : 360;
        var size = new Size(width, Math.Ceiling(border.DesiredSize.Height) + 2);
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        WindowPlacement.Place(this, area.Near(pt, size, toast: true));
        if (!IsVisible) Show();
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _timer.Stop(); _timer.Start();
    }

    private void HideAnimated()
    {
        _timer.Stop();
        var gen = _showGen;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
        fade.Completed += (_, _) => { if (gen == _showGen) Hide(); };
        BeginAnimation(OpacityProperty, fade);
    }
}
