using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnyPath.Core;
using AnyPath.UI;

namespace AnyPath.Web;

public sealed class BridgeCaptureRequest
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "web-element";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
}

public sealed class BridgeCaptureResponse
{
    public bool Ok { get; set; }
    public string ShortPath { get; set; } = "";
    public string CardName { get; set; } = "";
    public bool ClipboardSet { get; set; }
    public string Error { get; set; } = "";
}

public sealed class LocalServer : IDisposable
{
    private const int MaxHeaderBytes = 32_768, MaxBodyBytes = 256_000;
    private static readonly JsonSerializerOptions CompactJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly AppConfig _config;
    private readonly Func<BridgeCaptureRequest, BridgeCaptureResponse> _onCapture;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<TaskCompletionSource<long>> _sseWaiters = [];
    private TcpListener? _listener;
    private Task? _acceptTask;
    private bool _running;

    public int Port { get; private set; }
    public bool IsRunning => _running;

    public LocalServer(AppConfig config, Func<BridgeCaptureRequest, BridgeCaptureResponse> onCapture)
    {
        _config = config; _onCapture = onCapture;
    }

    private static string Appearance => Theme.IsDark ? "dark" : "light";
    private void ThemeChanged(object? sender, EventArgs e) => NotifySse();

    private void NotifySse()
    {
        var rev = HistoryStore.Revision;
        lock (_sseWaiters) { foreach (var w in _sseWaiters) w.TrySetResult(rev); _sseWaiters.Clear(); }
    }

    public bool Start()
    {
        if (_running) return true;
        try
        {
            _listener = new TcpListener(IPAddress.Loopback, _config.BridgePort);
            _listener.Start(64);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            HistoryStore.Changed += NotifySse;
            Theme.Changed += ThemeChanged;
            _running = true;
            _acceptTask = Task.Run(AcceptLoopAsync);
            AppPaths.Log($"local bridge on 127.0.0.1:{Port}");
            return true;
        }
        catch (Exception ex) { AppPaths.Log($"local bridge start: {ex.Message}"); _running = false; return false; }
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        Theme.Changed -= ThemeChanged;
        HistoryStore.Changed -= NotifySse;
        NotifySse();
        try { _cts.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _acceptTask?.Wait(400); } catch { }
        _listener = null;
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient? c = null;
            try { c = await _listener!.AcceptTcpClientAsync(_cts.Token); _ = Task.Run(() => HandleClientAsync(c)); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { break; }
            catch (Exception ex) { AppPaths.Log($"bridge accept: {ex.Message}"); try { c?.Dispose(); } catch { } }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                readCts.CancelAfter(5000);
                var (req, err) = await ReadRequestAsync(stream, readCts.Token);
                if (err > 0) { await WriteResponseAsync(stream, HttpResponse.Json(err, new { ok = false }), readCts.Token); return; }
                if (req is null) return;
                if (ValidateSecurity(req.Method, req.Headers, Port) is { } sec)
                { await WriteResponseAsync(stream, HttpResponse.Json(403, new { ok = false, error = sec }), readCts.Token); return; }
                if (req.Method == "GET" && req.Path == "/api/events") { await HandleSseAsync(stream); return; }

                using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                writeCts.CancelAfter(5000);
                await WriteResponseAsync(stream, Route(req), writeCts.Token);
            }
            catch { }
        }
    }

    private async Task HandleSseAsync(NetworkStream stream)
    {
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\n\r\n"u8.ToArray(), _cts.Token);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"data: {HistoryStore.Revision}\n\n"), _cts.Token);
        await stream.FlushAsync(_cts.Token);
        while (!_cts.IsCancellationRequested)
        {
            var w = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_sseWaiters) _sseWaiters.Add(w);
            var done = await Task.WhenAny(w.Task, Task.Delay(25_000, _cts.Token));
            if (_cts.IsCancellationRequested) break;
            if (done == w.Task) await stream.WriteAsync(Encoding.ASCII.GetBytes($"data: {w.Task.Result}\n\n"), _cts.Token);
            else { lock (_sseWaiters) _sseWaiters.Remove(w); await stream.WriteAsync(": ping\n\n"u8.ToArray(), _cts.Token); }
            await stream.FlushAsync(_cts.Token);
        }
    }

    public static async Task<(HttpRequest? Request, int ErrorStatus)> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        var buf = new byte[MaxHeaderBytes];
        int used = 0, headerEnd = -1;
        while (used < buf.Length)
        {
            var n = await stream.ReadAsync(buf.AsMemory(used, buf.Length - used), ct);
            if (n <= 0) return (null, 0);
            used += n;
            headerEnd = buf.AsSpan(0, used).IndexOf("\r\n\r\n"u8);
            if (headerEnd >= 0) break;
        }
        if (headerEnd < 0) return (null, 431);

        var lines = Encoding.UTF8.GetString(buf, 0, headerEnd).Split("\r\n");
        var first = lines.Length > 0 ? lines[0].Split(' ') : [];
        if (first.Length < 3) return (null, 400);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1)) if (l.IndexOf(':') is > 0 and var i) headers[l[..i].Trim()] = l[(i + 1)..].Trim();

        var contentLen = 0;
        if (headers.TryGetValue("Content-Length", out var ls) && (!int.TryParse(ls, out contentLen) || contentLen < 0)) return (null, 400);
        if (contentLen > MaxBodyBytes) return (null, 413);

        var body = new byte[contentLen];
        var already = Math.Min(used - (headerEnd + 4), contentLen);
        if (already > 0) Buffer.BlockCopy(buf, headerEnd + 4, body, 0, already);
        for (var off = already; off < contentLen;)
        {
            var n = await stream.ReadAsync(body.AsMemory(off, contentLen - off), ct);
            if (n <= 0) { Array.Resize(ref body, off); break; }
            off += n;
        }
        var qi = first[1].IndexOf('?');
        return (new HttpRequest(first[0].ToUpperInvariant(), qi >= 0 ? first[1][..qi] : first[1], qi >= 0 ? first[1][(qi + 1)..] : "", headers, body), 0);
    }

    public static string? ValidateSecurity(string method, IReadOnlyDictionary<string, string> headers, int port)
    {
        if (headers.TryGetValue("Host", out var h) && !string.IsNullOrWhiteSpace(h) &&
            !(h.Trim().Equals($"127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase) || h.Trim().Equals($"localhost:{port}", StringComparison.OrdinalIgnoreCase) ||
              h.Trim().Equals($"[::1]:{port}", StringComparison.OrdinalIgnoreCase) || h.Trim().Equals($"::1:{port}", StringComparison.OrdinalIgnoreCase)))
            return "host not allowed";
        if (headers.TryGetValue("Sec-Fetch-Site", out var sfs) && sfs.Equals("cross-site", StringComparison.OrdinalIgnoreCase))
            return "cross-site request blocked";
        if (method is "POST" or "DELETE" or "OPTIONS" && headers.TryGetValue("Origin", out var o) && !string.IsNullOrWhiteSpace(o) &&
            !(o.Trim().Equals($"http://127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase) || o.Trim().Equals($"http://localhost:{port}", StringComparison.OrdinalIgnoreCase) ||
              o.Trim().Equals($"http://[::1]:{port}", StringComparison.OrdinalIgnoreCase)))
            return "origin not allowed";
        return null;
    }

    private HttpResponse Route(HttpRequest req)
    {
        if (req.Method == "OPTIONS") return HttpResponse.Empty(204);
        if (req.Method == "GET" && req.Path is "/" or "/index.html") return HttpResponse.Bytes(200, LoadIndex(), "text/html; charset=utf-8");
        if (req.Method == "GET" && req.Path == "/health") return HttpResponse.Json(200, new { ok = true, service = "anypath-windows", port = Port });
        if (req.Method == "GET" && req.Path == "/config") return HttpResponse.Json(200, new { hotkey_spec = _config.HotkeySpec, hotkey_label = _config.HotkeyLabel, bridge_port = Port });
        if (req.Method == "GET" && req.Path == "/api/items")
        {
            var p = ParseQuery(req.Query);
            var limit = Math.Clamp(_config.MaxHistory, 1, 200);
            var all = HistoryStore.ListEnrichedItems(limit, "all", "");
            var filtered = HistoryStore.FilterItems(all, limit, p.GetValueOrDefault("category", "all"), p.GetValueOrDefault("q", ""));
            foreach (var it in filtered) it.FullContent = "";
            return HttpResponse.Json(200, new { ok = true, theme = Appearance, hotkey_label = _config.HotkeyLabel, revision = HistoryStore.Revision, counts = HistoryStore.Counts(all), items = filtered });
        }
        if (req.Method == "GET" && req.Path.StartsWith("/api/item/", StringComparison.Ordinal))
        {
            var it = HistoryStore.ResolveItemRef(Uri.UnescapeDataString(req.Path[10..]));
            return it is null ? HttpResponse.Json(404, new { ok = false, error = "not found" }) : HttpResponse.Json(200, new { ok = true, item = it });
        }
        if (req.Method == "GET" && req.Path.StartsWith("/api/media/", StringComparison.Ordinal))
        {
            var it = HistoryStore.ResolveItemRef(Uri.UnescapeDataString(req.Path[11..]));
            if (it is null || it.ImagePath.Length == 0 || !File.Exists(it.ImagePath)) return HttpResponse.Empty(404);
            try { return HttpResponse.Bytes(200, File.ReadAllBytes(it.ImagePath), ContentTypeFor(it.ImagePath)); } catch { return HttpResponse.Empty(500); }
        }
        if (req.Method == "POST" && req.Path == "/capture")
        {
            try
            {
                var payload = JsonSerializer.Deserialize<BridgeCaptureRequest>(req.Body);
                if (payload is null || string.IsNullOrWhiteSpace(payload.Text)) return HttpResponse.Json(400, new { ok = false });
                var r = _onCapture(payload);
                return HttpResponse.Json(200, new { ok = r.Ok, short_path = r.ShortPath, card_name = r.CardName, clipboard_set = r.ClipboardSet, error = r.Error });
            }
            catch { return HttpResponse.Json(400, new { ok = false }); }
        }
        if (req.Method == "POST" && req.Path == "/api/clear") { HistoryStore.ClearAllRecords(); return HttpResponse.Json(200, new { ok = true }); }
        if (req.Method == "POST" && req.Path.StartsWith("/api/copy/", StringComparison.Ordinal))
        {
            var it = HistoryStore.ResolveItemRef(Uri.UnescapeDataString(req.Path[10..]));
            if (it is null) return HttpResponse.Json(404, new { ok = false, error = "not found" });
            var target = PathUtil.FirstNonEmpty(it.ShortPath, it.RealPath);
            if (req.Body.Length > 0) try { using var doc = JsonDocument.Parse(req.Body); if (doc.RootElement.TryGetProperty("mode", out var mp) && mp.GetString() == "content" && it.FullContent.Length > 0) target = it.FullContent; } catch { }
            return HttpResponse.Json(200, new { ok = ClipboardService.SetPlainText(target) });
        }
        if (req.Method == "POST" && req.Path.StartsWith("/api/reveal/", StringComparison.Ordinal))
        {
            var it = HistoryStore.ResolveItemRef(Uri.UnescapeDataString(req.Path[12..]));
            if (it is null) return HttpResponse.Json(404, new { ok = false, error = "not found" });
            var t = PathUtil.FirstNonEmpty(it.RealPath, it.CardPath);
            if (File.Exists(t)) { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{t}\"") { UseShellExecute = true }); return HttpResponse.Json(200, new { ok = true }); }
            if (Directory.Exists(t)) { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{t}\"") { UseShellExecute = true }); return HttpResponse.Json(200, new { ok = true }); }
            return HttpResponse.Json(404, new { ok = false, error = "missing" });
        }
        if (req.Method == "DELETE" && req.Path.StartsWith("/api/item/", StringComparison.Ordinal))
            return HttpResponse.Json(HistoryStore.DeleteRecordById(Uri.UnescapeDataString(req.Path[10..])) ? 200 : 404, new { ok = true });
        return HttpResponse.Json(404, new { ok = false, error = "not found" });
    }

    private static Dictionary<string, string> ParseQuery(string q) => q.Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.IndexOf('=') is >= 0 and var i ? (Uri.UnescapeDataString(p[..i]), Uri.UnescapeDataString(p[(i + 1)..].Replace('+', ' '))) : (Uri.UnescapeDataString(p), ""))
        .GroupBy(x => x.Item1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Item2, StringComparer.OrdinalIgnoreCase);

    private static byte[] LoadIndex()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AnyPath.Web.index.html");
        if (s is null) return "AnyPath UI missing"u8.ToArray();
        using var reader = new StreamReader(s, Encoding.UTF8);
        return Encoding.UTF8.GetBytes(reader.ReadToEnd().Replace("data-theme=\"system\"", $"data-theme=\"{Appearance}\""));
    }

    private static string ContentTypeFor(string p) => Path.GetExtension(p).ToLowerInvariant() switch
    { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", ".bmp" => "image/bmp", ".svg" => "image/svg+xml", ".tif" or ".tiff" => "image/tiff", _ => "application/octet-stream" };

    private static async Task WriteResponseAsync(NetworkStream stream, HttpResponse r, CancellationToken ct)
    {
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {r.Status} {StatusText(r.Status)}\r\nContent-Length: {r.Body.Length}\r\nContent-Type: {r.ContentType}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        var packet = new byte[head.Length + r.Body.Length];
        Buffer.BlockCopy(head, 0, packet, 0, head.Length);
        if (r.Body.Length > 0) Buffer.BlockCopy(r.Body, 0, packet, head.Length, r.Body.Length);
        await stream.WriteAsync(packet, ct);
        await stream.FlushAsync(ct);
    }

    public static string StatusText(int s) => s switch { 200 => "OK", 204 => "No Content", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 413 => "Payload Too Large", 431 => "Request Header Fields Too Large", 500 => "Internal Server Error", _ => "OK" };
    public void Dispose() { Stop(); _cts.Dispose(); }

    public sealed record HttpRequest(string Method, string Path, string Query, Dictionary<string, string> Headers, byte[] Body);
    internal sealed record HttpResponse(int Status, byte[] Body, string ContentType)
    {
        public static HttpResponse Bytes(int s, byte[] b, string ct) => new(s, b, ct);
        public static HttpResponse Json(int s, object v) => new(s, JsonSerializer.SerializeToUtf8Bytes(v, CompactJson), "application/json; charset=utf-8");
        public static HttpResponse Empty(int s) => new(s, [], "text/plain; charset=utf-8");
    }
}
