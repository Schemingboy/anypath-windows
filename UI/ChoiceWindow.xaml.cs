using System.IO;
using System.Windows;
using System.Windows.Interop;
using AnyPath.Core;
using AnyPath.Interop;
namespace AnyPath.UI;

public partial class ChoiceWindow : Window
{
    public ResolvedResult? Selected => Options.SelectedItem as ResolvedResult;
    public ChoiceWindow(CaptureResult result, bool collect)
    {
        InitializeComponent();
        Reason.Text = $"{result.Evidence} · {result.Choices.Count} 个候选";
        Accept.Content = collect ? "加入收集栏" : "复制所选";
        Options.ItemsSource = result.Choices;
        Options.SelectedIndex = 0;
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) => Theme.Changed -= OnThemeChanged;
        Loaded += (_, _) => Options.Focus();
    }
    private void OnThemeChanged(object? s, EventArgs e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle);
    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && System.Windows.Controls.ItemsControl.ContainerFromElement(Options,d) != null)
            Confirm(sender,e);
    }
    private void Confirm(object s, RoutedEventArgs e)
    {
        if (Selected is null || !Selected.OriginalPaths.All(File.Exists)) { Reason.Text = "文件已移走，请重新选择"; return; }
        DialogResult = true;
    }
}
