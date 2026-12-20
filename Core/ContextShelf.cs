using System.IO;

namespace AnyPath.Core;

public sealed record ContextEntry(string Kind, string Title, string Reference, string Path, string Key)
{
    public bool Missing => !IsWeb && !File.Exists(Path) && !Directory.Exists(Path);
    public bool IsWeb => Uri.TryCreate(Path, UriKind.Absolute, out var url) && url.Scheme is "https" or "http";
}

public sealed class ContextShelf
{
    private readonly List<ContextEntry> _items = [];
    private volatile string[] _protected = [];
    public string[] ProtectedPaths => _protected;
    public IReadOnlyList<ContextEntry> Items => _items;
    public bool Active { get; set; }
    public bool Contains(string source, string formatted)
    {
        foreach (var reference in formatted.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var unquoted = PathUtil.UnquotePath(reference);
            var url = Uri.TryCreate(unquoted, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";
            var path = url ? unquoted : HistoryStore.ExpandPath(unquoted);
            var key = url ? unquoted : unquoted.ToUpperInvariant();
            if (source == "captured-text" && HistoryStore.CapturedTextSignature(path) is { Length: > 0 } text)
                key = "text:" + text;
            if (!_items.Any(item => item.Key == key)) return false;
        }
        return !string.IsNullOrWhiteSpace(formatted);
    }
    public string Preview(bool plain) => string.Join(plain ? "\r\n" : "\r\n\r\n",
        Items.Select((e, i) => plain ? e.Reference : $"## {i + 1}. {e.Kind}\r\n{e.Reference}"));

    public int Add(string source, string formatted, string title)
    {
        var before = _items.Count;
        foreach (var reference in formatted.Split(['\r','\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var unquoted = PathUtil.UnquotePath(reference);
            var url = Uri.TryCreate(unquoted, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";
            var path = url ? unquoted : HistoryStore.ExpandPath(unquoted);
            var key = url ? unquoted : unquoted.ToUpperInvariant();
            var kind = source switch
            {
                "captured-text" => "选中文字", "active-document" => "文档", "chat-file" => "聊天附件",
                "captured-image" => "图片", "active-media" => "音视频",
                _ when source.StartsWith("web-") => "网页卡片",
                _ when url => "参考链接", _ when Directory.Exists(path) => "目录", _ => "文件"
            };
            if (source == "captured-text" && HistoryStore.CapturedTextSignature(path) is { Length: > 0 } text)
                key = "text:" + text;
            if (_items.Any(item => item.Key == key)) continue;
            var label = source == "captured-text" || source.StartsWith("web-") ? title : url ? uri!.Host : PathUtil.SafeName(unquoted);
            _items.Add(new(kind, label, reference, path, key));
        }
        _protected = _items.Select(e => e.Path).ToArray();
        return _items.Count - before;
    }

    public void Move(int from, int to)
    {
        if (from < 0 || to < 0 || from >= _items.Count || to >= _items.Count) return;
        var entry = _items[from];
        _items.RemoveAt(from);
        _items.Insert(to, entry);
    }

    public void Remove(int index)
    {
        if (index >= 0 && index < _items.Count) _items.RemoveAt(index);
        _protected = _items.Select(e => e.Path).ToArray();
    }
    public void Clear() { _items.Clear(); _protected = []; }

    public bool Copy(bool plain, Func<string,bool> write)
    {
        if (_items.Count == 0 || _items.Any(x => x.Missing) || !write(Preview(plain))) return false;
        Active = false;
        return true;
    }
}
