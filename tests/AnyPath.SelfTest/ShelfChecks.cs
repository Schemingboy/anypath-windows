using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AnyPath;
using AnyPath.Core;
using AnyPath.UI;

internal static class ShelfChecks
{
    public static void Run(Action<bool,string,string?> check, CaptureResult choice)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App(controlsOnly: true);
                app.InitializeComponent();
                CheckTrayMenu(check);
                CheckLayout(check);
                var shelf = new ContextShelf { Active = true };
                shelf.Add("explorer", Environment.CurrentDirectory, "");
                shelf.Add("active-document", Path.Combine(Environment.CurrentDirectory, "Capture", "CaptureCoordinator.cs") + "#L82-L96", "");
                shelf.Add("clipboard-file-url", "https://example.org/design", "");
                var window = new ShelfWindow(shelf, new AppConfig());
                Render(window, "shelf");
                var toggle = (Button)window.FindName("Toggle");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(!shelf.Active, "pause from WPF", null);
                var pin = (Button)window.FindName("Pin");
                pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(window.Topmost, "P2 pin toggles Topmost from WPF", null);
                check(shelf.Contains("clipboard-file-url", "https://example.org/design"), "P2 shelf Contains tracks added entry", null);
                var cfgOld = new AppConfig { HotkeySpec = "ctrl+2" };
                cfgOld.Normalize();
                check(cfgOld.HotkeySpec == "ctrl+2" && cfgOld.HistoryHotkeySpec == "alt+e" && cfgOld.ShelfHotkeySpec == "alt+3", "P2 preserve existing ctrl+2 while defaulting history/shelf", null);
                var cfgNew = new AppConfig();
                cfgNew.Normalize();
                check(cfgNew.HotkeySpec == "alt+2", "P2 fresh config defaults to alt+2", null);
                var list = (ListBox)window.FindName("Entries");
                list.SelectedIndex = 1;
                ((Button)window.FindName("Up")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(shelf.Items[0].Kind == "文档", "reorder from WPF", null);
                check(((TextBox)window.FindName("Preview")).Text == shelf.Preview(false), "WPF preview", null);
                var dialog = new ChoiceWindow(choice, true);
                ((ListBox)dialog.FindName("Options")).SelectedIndex = 1;
                Render(dialog, "choices");
                check(dialog.Selected == choice.Choices[1], "select second result from WPF", null);
                var popup = new ShelfWindow(shelf, new AppConfig(), historyOnly: true);
                check(popup.Width == 464 && popup.Height == 600 && popup.MinWidth == 380 && popup.MinHeight == 380 && popup.ResizeMode == ResizeMode.CanResize,
                    "history popup has explicit resizable bounds", null);
                check(popup.IsQuick && popup.HasHistory && !popup.History.Editing, "quick history starts without a query", null);
                popup.History.SearchBox.Text = "README";
                check(popup.History.Editing, "search keeps history on blur", null);
                popup.History.SearchBox.Clear();
                var cachedRows = popup.History.HistoryList.ItemsSource;
                popup.History.LoadItems();
                check(ReferenceEquals(cachedRows, popup.History.HistoryList.ItemsSource),
                    "reopen history without rebuilding unchanged rows", null);
                var savedHistory = HistoryStore.LoadRawRecords();
                HistoryStore.SaveRawRecords(savedHistory);
                popup.History.LoadItems();
                check(!ReferenceEquals(cachedRows, popup.History.HistoryList.ItemsSource),
                    "a history revision invalidates the cached list", null);
                Render(popup, "history");
                using var hk = new HotkeyManager();
                var settings = new SettingsWindow(new AppConfig(), hk);
                check(settings.ResizeMode == ResizeMode.CanResize, "settings can remember user resize", null);
                Render(settings, "settings");
                settings.ThemeDark.IsChecked = true;
                check(Theme.IsDark && AppConfig.Load().ThemeMode == "dark", "dark mode is persisted from the settings radio", null);
                CheckWebTheme(check);
                Render(window, "shelf-dark");
                Render(dialog, "choices-dark");
                Render(popup, "history-dark");
                Render(settings, "settings-dark");
                settings.ThemeLight.IsChecked = true;
                check(!Theme.IsDark && AppConfig.Load().ThemeMode == "light", "light overrides ambient appearance", null);
                settings.ThemeSystem.IsChecked = true;
                check(Theme.Mode == "system" && AppConfig.Load().ThemeMode == "system", "reset to system appearance", null);
                var preview = new SettingsWindow(new AppConfig(), null);
                preview.ThemeDark.IsChecked = true;
                check(Theme.IsDark && AppConfig.Load().ThemeMode == "system", "preview theme works without modifying settings", null);
                preview.ThemeSystem.IsChecked = true;
                preview.Close();
                CheckNativeWindow(check);
                if (Environment.GetEnvironmentVariable("ANYPATH_TEST_INTERACTIONS") == "1")
                    CheckVisibleInteraction(app, check);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Exception("WPF controls", error);
    }

    private static void CheckVisibleInteraction(App app, Action<bool, string, string?> check)
    {
        // Opt in because activating real windows changes the desktop foreground during this test.
        void Pump() => app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);
        app.ShowHistoryPopup(toggle: true);
        Pump();
        var host = app.Windows.OfType<ShelfWindow>().Single(w => w.IsVisible);
        var other = new Window { Width = 150, Height = 80, Title = "AnyPath SelfTest" };
        try
        {
            other.Show();
            other.Activate();
            Pump();
            check(!host.IsActive && host.IsVisible, "unfiltered history remains on external activation", null);
            app.ShowHistoryPopup(toggle: true);
            host.History.SearchBox.Text = "README";
            for (int i = 0; i < 3; i++)
            {
                app.ShowShelf(toggle: true);
                app.ShowHistoryPopup(toggle: true);
                Pump();
                check(host.IsVisible && host.HasHistory && !host.IsQuick && host.History.SearchBox.Text == "README",
                    "repeat shelf/history hotkeys keep both panes and query", i.ToString());
            }
            app.ShowSettings();
            Pump();
            var settings = app.Windows.OfType<SettingsWindow>().Single(w => w.IsVisible);
            app.ShowShelf(toggle: true);
            app.ShowHistoryPopup(toggle: true);
            Pump();
            check(host.IsVisible && settings.IsVisible, "opening either pane preserves settings", null);
            host.CloseShelf.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            check(host.IsVisible && host.IsQuick && settings.IsVisible, "right close leaves history and settings", null);
            host.History.CloseHistory.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            check(!host.IsVisible && settings.IsVisible, "last pane close never dismisses settings", null);
            settings.Close();
        }
        finally
        {
            other.Close();
            if (host.IsVisible) host.Close();
        }
    }

    private static void CheckWebTheme(Action<bool, string, string?> check)
    {
        using var server = new AnyPath.Web.LocalServer(new AppConfig { BridgePort = 0 }, _ => new());
        if (!server.Start()) throw new InvalidOperationException("test server did not start");
        using var client = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/"), Timeout = TimeSpan.FromSeconds(4)
        };
        check(client.GetStringAsync("/").GetAwaiter().GetResult().Contains("data-theme=\"dark\""),
            "web page starts in the selected appearance", null);
        Theme.Select("light");
        check(client.GetStringAsync("/api/items").GetAwaiter().GetResult().Contains("\"theme\":\"light\""),
            "live web updates carry selected appearance", null);
        Theme.Select("dark");
    }

    private static void CheckNativeWindow(Action<bool, string, string?> check)
    {
        var area = MonitorArea.At(MonitorArea.Cursor());
        var bounds = area.Work;
        var w = Math.Min(area.Px(420), bounds.Width / 2);
        var h = Math.Min(area.Px(460), bounds.Height);
        var right = new ScreenBox(bounds.X + bounds.Width - w, bounds.Y, w, h);
        var host = new ShelfWindow(new ContextShelf { Active = true }, new AppConfig());
        WindowPlacement.Place(host, right);
        var before = ScreenBox.Read(host);
        var moves = new List<ScreenBox>();
        host.SizeChanged += (_, _) => moves.Add(ScreenBox.Read(host));
        host.Expand();
        var after = ScreenBox.Read(host);
        check(after.Half(true) == before && after.Width == before.Width * 2 && host.HasHistory && !host.IsQuick,
            "hidden native HWND expands left on the same monitor", $"{before} => {after}");
        check(moves.All(box => box == after), "no intermediate resize before final bounds", string.Join(", ", moves));
        check(!host.IsVisible, "placement never implicitly shows a window", null);
        host.History.SearchBox.Text = "query";
        host.Escape();
        check(host.HasHistory && !host.IsQuick && host.History.SearchBox.Text.Length == 0,
            "first Escape clears search without closing a pane", null);
        host.Escape();
        check(!host.HasHistory && ScreenBox.Read(host) == before, "second Escape restores original shelf", null);
        host.Expand();
        host.CloseShelf.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(host.HasHistory && host.IsQuick && ScreenBox.Read(host) == after.Half(false),
            "right close keeps history in place", null);
        host.Expand();
        host.Escape();
        check(host.HasHistory && host.IsQuick, "Escape returns to history when shelf was opened last", null);
        host.Expand();
        host.History.CloseHistory.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(!host.HasHistory && !host.IsQuick, "left close keeps shelf", null);
        host.Close();
    }

    private static void CheckLayout(Action<bool, string, string?> check)
    {
        var left = new ScreenBox(-1920, 0, 1920, 1080);
        var shelf = new ScreenBox(-830, 115, 630, 720);
        var pair = shelf.Expand(left, fromShelf: true, center: false);
        check(pair.Half(true) == shelf && pair.Half(false).X == -1460, "left monitor shelf retained exactly", null);
        check(pair.Half(false).Expand(left, false, false) == pair, "expand right from history", null);
        check(shelf.Expand(left, true, true).Half(true) != shelf, "center control genuinely differs", null);
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        foreach (var work in new[] { left, new ScreenBox(120, -1520, 2560, 1439), new ScreenBox(-711, 137, 711, 610) })
        {
            var area = new MonitorArea(work, scale);
            var a = area.Near(work.Center, new Size(504, 576));
            var b = a.Expand(work, true, false);
            var half = b.Half(true);
            check(b == b.Fit(work) && half.Width == b.Half(false).Width && half.Y == a.Y &&
                half.X == Math.Max(work.X + half.Width, a.X) &&
                half.Expand(work, true, false) == b, "same-size pair stays inside work area without drift", $"{scale} {work}");
            var toast = area.Near(new(work.X + work.Width, work.Y + work.Height), new Size(350, 120), true);
            check(toast == toast.Fit(work), "toast avoids desktop edges", $"{scale} {work}");
        }
        new WindowSize(531.2, 600).Save("shelf");
        new WindowSize(420, 512).Save("history");
        check(WindowSize.Load("shelf", default) == new Size(531.2, 600) &&
            WindowSize.Load("history", default) == new Size(420, 512), "independent saved DIP sizes survive disk round trip", null);
        File.WriteAllText(Path.Combine(AppPaths.ConfigRoot, "window-sizes.json"), "{");
        check(WindowSize.Load("shelf", new Size(400, 450)) == new Size(400, 450), "damaged sizes never block startup", null);
    }

    private static void CheckTrayMenu(Action<bool, string, string?> check)
    {
        var actions = new List<string>();
        using var menu = new TrayMenu(() => actions.Add("history"), () => actions.Add("shelf"),
            () => actions.Add("panel"), () => actions.Add("settings"), () => actions.Add("quit"), () => actions.Add("trial"));
        var rows = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
        menu.SetShortcuts("Alt+E", "Alt+3");
        int normalWidth = menu.MinimumSize.Width;
        check(rows[0].ShortcutKeyDisplayString == "Alt+E" && rows[1].ShortcutKeyDisplayString == "Alt+3",
            "show registered history and shelf shortcuts", null);
        menu.SetShortcuts("Ctrl+Shift+Alt+Win+PageDown", null);
        check(menu.MinimumSize.Width > normalWidth && string.IsNullOrEmpty(rows[1].ShortcutKeyDisplayString),
            "fit long hotkeys and remove unavailable shortcuts", null);
        menu.SetShortcuts(null, null);
        check(menu.MinimumSize.Width == normalWidth && rows.All(row => row.Width == normalWidth),
            "full-width tray hit targets after shortcut changes", null);
        foreach (var row in rows) row.PerformClick();
        check(actions.SequenceEqual(["history", "shelf", "panel", "trial", "settings", "quit"]), "tray commands fire once in order", null);
    }

    private static void Render(Window window, string name)
    {
        var root = (FrameworkElement)window.Content;
        if (root is Panel panel) panel.Background = window.Background;
        var w = double.IsNaN(window.Width) || window.Width <= 0 ? 460 : window.Width;
        var h = double.IsNaN(window.Height) || window.Height <= 0 ? 520 : window.Height;
        var size = new Size(Math.Max(200, w - 32), Math.Max(200, h - 64));
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        if (Environment.GetEnvironmentVariable("ANYPATH_TEST_PREVIEWS") is not { } folder) return;
        var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(stream);
    }
}
