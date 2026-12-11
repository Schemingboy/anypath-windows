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

    private ToastWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
        Width = 380; SizeToContent = SizeToContent.Height; MaxHeight = 220;

        _title = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _detail = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 78, Margin = new Thickness(0, 3, 0, 0) };
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _glyph = new TextBlock { Text = "✓", FontSize = 15, FontWeight = FontWeights.Bold, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = _glyph, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };

        var stack = new StackPanel(); stack.Children.Add(_title); stack.Children.Add(_detail);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_icon, 0); Grid.SetColumn(stack, 1); grid.Children.Add(_icon); grid.Children.Add(stack);

        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 12), Child = grid, Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 4, Opacity = 0.25 } };
        border.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        Content = border;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        _timer.Tick += (_, _) => HideAnimated();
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
        Application.Current?.Dispatcher.BeginInvoke(() => { _current ??= new ToastWindow(); _current.Display(title, detail, error); });

    private void Display(string title, string detail, bool error)
    {
        ++_showGen;
        _title.Text = title; _detail.Text = detail;
        _icon.SetResourceReference(Border.BackgroundProperty, error ? "DangerBrush" : "AccentSoftBrush");
        _glyph.Text = error ? "!" : "✓";
        if (error) _glyph.Foreground = Brushes.White; else _glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        _timer.Interval = TimeSpan.FromSeconds(error ? 4.0 : 2.4);

        if (!IsVisible) Show();
        UpdateLayout();
        NativeMethods.GetCursorPos(out var pt);
        var (area, _) = NativeMethods.GetMonitorWorkAreaDip(pt);
        Left = area.Right - Width - 18;
        var targetTop = area.Bottom - (ActualHeight > 0 ? ActualHeight : 90) - 18;
        BeginAnimation(OpacityProperty, null); BeginAnimation(TopProperty, null);
        Opacity = 0; Top = targetTop + 10;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        BeginAnimation(TopProperty, new DoubleAnimation(targetTop, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _timer.Stop(); _timer.Start();
    }

    private void HideAnimated()
    {
        _timer.Stop();
        var gen = _showGen;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130));
        fade.Completed += (_, _) => { if (gen == _showGen) Hide(); };
        BeginAnimation(OpacityProperty, fade);
    }
}
