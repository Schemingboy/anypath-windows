using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using AnyPath.Interop;

namespace AnyPath.Core;

public static class ClipboardService
{
    private static readonly Regex ImgSrcRe = new(@"<(?:img|video|audio|source)\b[^>]*\bsrc\s*=\s*[""'](?<u>[^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AHrefRe = new(@"<a\b[^>]*\bhref\s*=\s*[""'](?<u>[^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MediaLinkRe = new(@"\.(png|jpe?g|gif|webp|svg|mp4|webm|mov|m3u8|mp3|wav|flac|pdf)(\?|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly uint HtmlFormatId = NativeMethods.RegisterClipboardFormat("HTML Format");

    public static string LastPlainText { get; private set; } = "";
    public static IntPtr OwnerHwnd { get; set; }
    public static uint Sequence => NativeMethods.GetClipboardSequenceNumber();
    private static bool IsSta => Thread.CurrentThread.GetApartmentState() == ApartmentState.STA;

    public static void Initialize() { try { var p = Path.Combine(AppPaths.DataRoot, "last-output.txt"); if (File.Exists(p)) LastPlainText = File.ReadAllText(p); } catch { } }

    private static void Remember(string text)
    {
        LastPlainText = text;
        try { Directory.CreateDirectory(AppPaths.DataRoot); File.WriteAllText(Path.Combine(AppPaths.DataRoot, "last-output.txt"), text); } catch { }
    }

    private static bool TryWithClipboard<T>(Func<T> fn, out T res, int retries = 4)
    {
        res = default!;
        for (var i = 0; i < retries; i++)
        {
            if (NativeMethods.OpenClipboard(OwnerHwnd)) { try { res = fn(); return true; } finally { NativeMethods.CloseClipboard(); } }
            if (i + 1 < retries) Thread.Sleep(15 + i * 15);
        }
        return false;
    }

    public static string ReadText()
    {
        if (TryWithClipboard(() =>
        {
            var d = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
            if (d == IntPtr.Zero) return "";
            var ptr = NativeMethods.GlobalLock(d);
            if (ptr == IntPtr.Zero) return "";
            try
            {
                var max = (int)Math.Min((long)NativeMethods.GlobalSize(d) / 2, 4_000_000);
                if (max <= 0) return "";
                var s = Marshal.PtrToStringUni(ptr, max);
                return s.IndexOf('\0') is >= 0 and var nul ? s[..nul] : s;
            }
            finally { NativeMethods.GlobalUnlock(d); }
        }, out var t) && t.Length > 0) return t;
        if (IsSta) try { if (Clipboard.ContainsText()) return Clipboard.GetText() ?? ""; } catch { }
        return "";
    }

    public static List<string> ReadFileDropList()
    {
        if (TryWithClipboard(() =>
        {
            var list = new List<string>();
            if (!NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP)) return list;
            var d = NativeMethods.GetClipboardData(NativeMethods.CF_HDROP);
            if (d == IntPtr.Zero) return list;
            var count = NativeMethods.DragQueryFile(d, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count; i++)
            {
                var sb = new StringBuilder((int)NativeMethods.DragQueryFile(d, i, null, 0) + 2);
                if (NativeMethods.DragQueryFile(d, i, sb, (uint)sb.Capacity) > 0) list.Add(sb.ToString());
            }
            return list;
        }, out var r) && r.Count > 0) return r;
        if (IsSta) try { if (Clipboard.ContainsFileDropList()) return Clipboard.GetFileDropList().Cast<string>().Where(p => !string.IsNullOrWhiteSpace(p)).ToList(); } catch { }
        return [];
    }

    public static string ReadHtml()
    {
        if (HtmlFormatId != 0 && TryWithClipboard(() =>
        {
            if (!NativeMethods.IsClipboardFormatAvailable(HtmlFormatId)) return "";
            var d = NativeMethods.GetClipboardData(HtmlFormatId);
            if (d == IntPtr.Zero) return "";
            var ptr = NativeMethods.GlobalLock(d);
            if (ptr == IntPtr.Zero) return "";
            try
            {
                var size = (long)NativeMethods.GlobalSize(d);
                if (size is <= 0 or > 8_000_000) return "";
                var bytes = new byte[size]; Marshal.Copy(ptr, bytes, 0, bytes.Length);
                var end = Array.IndexOf(bytes, (byte)0);
                return Encoding.UTF8.GetString(bytes, 0, end >= 0 ? end : bytes.Length);
            }
            finally { NativeMethods.GlobalUnlock(d); }
        }, out var h) && h.Length > 0) return h;
        return "";
    }

    public static bool HasImage() { if (!IsSta) return false; try { return Clipboard.ContainsImage(); } catch { return false; } }

    public static byte[]? ReadImagePng()
    {
        if (!IsSta) return null;
        try
        {
            if (!Clipboard.ContainsImage() || Clipboard.GetImage() is not { } src) return null;
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream(); enc.Save(ms); return ms.ToArray();
        }
        catch { return null; }
    }

    public static bool SetPlainText(string text)
    {
        var value = text ?? "";
        if (TryWithClipboard(() =>
        {
            if (!NativeMethods.EmptyClipboard()) return false;
            var mem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)((value.Length + 1) * 2));
            if (mem == IntPtr.Zero) return false;
            try
            {
                var ptr = NativeMethods.GlobalLock(mem);
                if (ptr == IntPtr.Zero) return false;
                try { var chars = value.ToCharArray(); Marshal.Copy(chars, 0, ptr, chars.Length); Marshal.WriteInt16(ptr, chars.Length * 2, 0); }
                finally { NativeMethods.GlobalUnlock(mem); }
                if (NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, mem) == IntPtr.Zero) return false;
                mem = IntPtr.Zero; Remember(value); return true;
            }
            finally { if (mem != IntPtr.Zero) NativeMethods.GlobalFree(mem); }
        }, out var ok, retries: 6) && ok) return true;

        if (IsSta)
            for (var i = 0; i < 3; i++)
                try { var d = new DataObject(); d.SetData(DataFormats.UnicodeText, value); Clipboard.SetDataObject(d, true); Remember(value); return true; }
                catch { Thread.Sleep(30 + i * 20); }
        AppPaths.Log("clipboard write failed");
        return false;
    }

    public static List<string> ExtractMediaUrlsFromHtml(string html, string? baseUrl = null)
    {
        var res = new List<string>();
        if (string.IsNullOrWhiteSpace(html)) return res;
        void Add(string raw)
        {
            var r = ResolveUrl(raw, baseUrl);
            if (r.Length > 0 && !res.Contains(r, StringComparer.OrdinalIgnoreCase)) res.Add(r);
        }
        foreach (Match m in ImgSrcRe.Matches(html)) Add(m.Groups["u"].Value);
        foreach (Match m in AHrefRe.Matches(html)) if (MediaLinkRe.IsMatch(m.Groups["u"].Value)) Add(m.Groups["u"].Value);
        return res;
    }

    private static string ResolveUrl(string raw, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return "";
        if (raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return PathUtil.NormalizeFileUri(raw) ?? "";
        if (Uri.TryCreate(raw, UriKind.Absolute, out var abs)) return abs.Scheme is "http" or "https" ? abs.ToString() : "";
        return !string.IsNullOrWhiteSpace(baseUrl) && Uri.TryCreate(baseUrl, UriKind.Absolute, out var b) && Uri.TryCreate(b, raw, out var c) ? c.ToString() : "";
    }
}
