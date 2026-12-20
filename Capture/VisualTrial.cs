using System.IO;
using System.Windows.Automation;
using AnyPath.Core;
using AnyPath.Interop;
using AnyPath.UI;

namespace AnyPath.Capture;

// dotnet AnyPath.dll --visual-trial. A separate, temporary hotkey keeps normal captures text-only.
internal static class VisualTrial
{
    internal static async void Start(App app)
    {
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        var root = Path.Combine(AppPaths.DataRoot, "VisualTrial");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "captures"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("无法建立本地图文目录，请检查写入权限。", "AnyPath");
            app.Shutdown();
            return;
        }
        Environment.SetEnvironmentVariable("ANYPATH_DATA_ROOT", root);
        AppPaths.Ensure();
        using var hotkey = new HotkeyManager();
        ClipboardService.OwnerHwnd = hotkey.Handle;
        if (!hotkey.TryRegister(Shortcut.Parse("alt+5"), out var error))
        {
            ToastWindow.Show("图文试用未启动", error, true);
            await Task.Delay(3500);
            app.Shutdown();
            return;
        }
        bool busy = false;
        hotkey.Pressed += async () =>
        {
            if (busy) return;
            busy = true;
            try
            {
                var completion = new TaskCompletionSource<(string Path, string Label)?>(TaskCreationOptions.RunContinuationsAsynchronously);
                var worker = new Thread(() =>
                {
                    try { completion.SetResult(Capture()); }
                    catch (Exception error) { completion.SetException(error); }
                }) { IsBackground = true };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
                var result = await completion.Task;
                if (result == null) ToastWindow.Show("没有取到图文", "选中文字，或指向可见图片、按钮或链接。", true);
                else if (!ClipboardService.WritePlainText(result.Value.Path, false, false))
                    ToastWindow.Show("复制失败", "请重新按 Alt+5。", true);
                else ToastWindow.Show(result.Value.Label, "路径已复制，可粘贴给 Codex。");
            }
            catch (Exception e)
            {
                AppPaths.Log("trial: " + e.GetType().Name);
                ToastWindow.Show("未能保存引用", "请核对页面和本地存储状态。", true);
            }
            finally { busy = false; }
        };
        ToastWindow.Show("图文试用 · Alt+5", "选文字或指向图片，10 分钟后退出。");
        var parent = Environment.GetEnvironmentVariable("ANYPATH_TRIAL_PARENT");
        for (int second = 0; second < 600; second++)
        {
            await Task.Delay(1000);
            if (!int.TryParse(parent, out var pid)) continue;
            try { using var owner = System.Diagnostics.Process.GetProcessById(pid); if (owner.HasExited) break; }
            catch (ArgumentException) { break; }
        }
        hotkey.Unregister();
        while (busy) await Task.Delay(100);
        app.Shutdown();
    }

    private static (string Path, string Label)? Capture()
    {
        var fg = ForegroundApp.Get();
        if (fg == null || BrowserCapture.Identify(fg) == null || !NativeMethods.GetCursorPos(out var point)) return null;
        var window = UiAutomationUtil.WithTimeout(() => UiAutomationUtil.FromHandle(fg.Hwnd), 400, null);
        if (window == null) { AppPaths.Log("visual: window missing"); return null; }
        // Chromium can still be populating its accessibility provider on the first call.
        var doc = UiAutomationUtil.FindDocument(window);
        for (int i = 0; doc == null && i < 3; i++)
        {
            if (NativeMethods.GetForegroundWindow() != fg.Hwnd) return null;
            Thread.Sleep(90);
            doc = UiAutomationUtil.FindDocument(window);
        }
        if (doc == null) { AppPaths.Log("visual: document missing"); return null; }
        var url = UiAutomationUtil.WithTimeout(() => UiAutomationUtil.GetValue(doc), 300, "");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
        { AppPaths.Log("visual: no address"); return null; }
        var previous = ClipboardService.CaptureSnapshot();
        var ownSequence = previous.Sequence;
        try
        {
            var sel = BrowserCapture.GetSelectedText(window, fg.Hwnd, out var fresh);
            if (fresh) ownSequence = ClipboardService.Sequence;
            if (fg.Hwnd != NativeMethods.GetForegroundWindow()) return null;
            if (sel.Text.Length > 0)
            {
                var saved = BrowserCapture.SaveSelection(url, BrowserCapture.CleanTabTitle(fg.Title), sel, fg, true);
                var path = saved.FormattedText;
                return (path, File.Exists(Path.ChangeExtension(path, ".png")) ? "已保存选文和一张配图" : "仅保存了文字");
            }
            if (fresh) return null;
            var pointed = UiAutomationUtil.WithTimeout(() => WebVisual.Pointed(fg.Hwnd, doc, point), 1450, null);
            if (pointed == null) return null;
            var file = PathUtil.SaveCapturedImageBytes(pointed.Value.Bytes, "png", pointed.Value.Role);
            return (file, "已保存所指区域");
        }
        finally
        {
            if (fg.Hwnd == NativeMethods.GetForegroundWindow() && ownSequence != previous.Sequence && ClipboardService.Sequence == ownSequence)
                ClipboardService.RestoreSnapshot(previous);
        }
    }
}