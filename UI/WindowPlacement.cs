using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.UI;

// Screen coordinates stay in physical pixels. Only the preferred size crosses monitors in DIPs.
internal readonly record struct ScreenBox(int X, int Y, int Width, int Height)
{
    internal POINT Center => new(X + Width / 2, Y + Height / 2);
    internal static ScreenBox Read(Window window)
    {
        if (!NativeMethods.GetWindowRect(new WindowInteropHelper(window).Handle, out var r))
            throw new InvalidOperationException("无法读取窗口位置。");
        return new(r.Left, r.Top, r.Width, r.Height);
    }

    internal ScreenBox Fit(ScreenBox area)
    {
        int w = Math.Min(Width, area.Width), h = Math.Min(Height, area.Height);
        return new(Math.Clamp(X, area.X, area.X + area.Width - w),
            Math.Clamp(Y, area.Y, area.Y + area.Height - h), w, h);
    }

    internal ScreenBox Expand(ScreenBox area, bool fromShelf, bool center)
    {
        int w = Math.Min(Width, area.Width / 2), h = Math.Min(Height, area.Height);
        return new ScreenBox(center ? area.X + (area.Width - 2 * w) / 2 : X - (fromShelf ? w : 0),
            center ? area.Y + (area.Height - h) / 2 : Y, 2 * w, h).Fit(area);
    }

    internal ScreenBox Half(bool right) => this with { X = X + (right ? Width / 2 : 0), Width = Width / 2 };
}

internal readonly record struct MonitorArea(ScreenBox Work, double Scale)
{
    internal int Px(double dip) => (int)Math.Round(dip * Scale);
    internal static POINT Cursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        return pt;
    }

    internal static MonitorArea At(POINT pt)
    {
        var (area, scale) = NativeMethods.GetMonitorWorkAreaDip(pt);
        int Px(double dip) => (int)Math.Round(dip * scale);
        return new(new ScreenBox(Px(area.X), Px(area.Y), Px(area.Width), Px(area.Height)), scale);
    }

    internal ScreenBox Near(POINT pt, Size size, bool toast = false)
    {
        int w = Px(size.Width), h = Px(size.Height);
        var x = pt.X + (toast ? Px(16) : -w / 2);
        var y = pt.Y + (toast ? Px(20) : -Px(54));
        if (toast && y + h > Work.Y + Work.Height) y = pt.Y - h - Px(16);
        return new ScreenBox(x, y, w, h).Fit(Work);
    }
}

internal sealed record WindowSize(double Width, double Height)
{
    private static string FileName => Path.Combine(AppPaths.ConfigRoot, "window-sizes.json");

    private static Dictionary<string, WindowSize> Read()
    {
        try
        {
            if (File.Exists(FileName))
                return JsonSerializer.Deserialize<Dictionary<string, WindowSize>>(File.ReadAllText(FileName)) ?? [];
        }
        catch (Exception ex) { AppPaths.Log($"window sizes: {ex.Message}"); }
        return [];
    }

    internal static Size Load(string key, Size fallback)
    {
        var saved = Read().GetValueOrDefault(key);
        return saved is { Width: >= 280 and <= 16384, Height: >= 240 and <= 16384 }
            ? new Size(saved.Width, saved.Height) : fallback;
    }

    internal void Save(string key)
    {
        try
        {
            var all = Read();
            all[key] = this;
            var temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all));
            File.Move(temp, FileName, true);
        }
        catch (Exception ex) { AppPaths.Log($"save window size: {ex.Message}"); }
    }
}

internal static class WindowPlacement
{
    internal static void Place(Window window, ScreenBox box)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        // One native move/resize before Show. A monitor crossing can synchronously change the suggested bounds.
        const uint flags = NativeMethods.SWP_NOACTIVATE | 0x0004 | 0x0100; // NOZORDER | NOCOPYBITS
        for (var i = 0; i < 2; i++)
        {
            if (!NativeMethods.SetWindowPos(handle, IntPtr.Zero, box.X, box.Y, box.Width, box.Height, flags))
                throw new System.ComponentModel.Win32Exception();
            if (ScreenBox.Read(window) == box) break;
        }
        window.UpdateLayout();
    }

    internal static void Prepare(Window window, string key, Window? source = null, POINT? origin = null)
    {
        var anchor = source is { IsVisible: true } ? ScreenBox.Read(source).Center : origin ?? MonitorArea.Cursor();
        var area = MonitorArea.At(anchor);
        var size = WindowSize.Load(key, new(window.Width, window.Height));
        var target = area.Near(anchor, size);
        if (source is { IsVisible: true })
            target = (target with { Y = anchor.Y - target.Height / 2 }).Fit(area.Work);
        window.MinWidth = Math.Min(window.MinWidth, area.Work.Width / area.Scale);
        window.MinHeight = Math.Min(window.MinHeight, area.Work.Height / area.Scale);
        Observe(window, () => key, () => 1, () => KeepVisible(window));
        Place(window, target);
    }

    internal static void KeepVisible(Window window)
    {
        if (!window.IsVisible || window.WindowState != WindowState.Normal) return;
        var box = ScreenBox.Read(window);
        var fit = box.Fit(MonitorArea.At(box.Center).Work);
        if (fit != box) Place(window, fit);
    }

    internal static void Observe(Window window, Func<string> key, Func<int> panes, Action refit)
    {
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            bool userSizing = false;
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr handle, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                switch (msg)
                {
                    case 0x0214: // WM_SIZING excludes display changes, pair transitions and ordinary moves.
                        userSizing = true;
                        break;
                    case 0x0232: // WM_EXITSIZEMOVE
                        if (userSizing && window.WindowState == WindowState.Normal)
                        {
                            var box = ScreenBox.Read(window);
                            var scale = Math.Max(1, NativeMethods.GetDpiForWindow(handle) / 96.0);
                            new WindowSize(box.Width / scale / panes(), box.Height / scale).Save(key());
                        }
                        userSizing = false;
                        break;
                    case 0x007e: // WM_DISPLAYCHANGE
                    case 0x02e0: // WM_DPICHANGED
                    case 0x001a when wp.ToInt32() == 47: // SPI_SETWORKAREA
                        window.Dispatcher.InvokeAsync(() => { if (window.IsVisible) refit(); });
                        break;
                }
                return IntPtr.Zero;
            });
        };
    }
}
