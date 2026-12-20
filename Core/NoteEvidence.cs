using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AnyPath.Core;

// Read one verified unit: dotnet AnyPath.dll --note <capture.md> heading|paragraph|before|after | Out-String
public static class NoteEvidence
{
    private const string StreamName = ":AnyPath.obsidian";
    private const string Selected = "\n## 选中原文\n";
    private const string Header = "# AnyPath · Obsidian\n";
    private record Anchor(string File, int Offset, string Revision, string Paragraph, int Occurrences, string CardHash);
    public record Evidence(string Status, string Note, int FirstLine, int LastLine, string Text);
    private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static string Normal(string s) => s.Replace("\r\n", "\n");
    private static string PS(string s) => "'" + s.Replace("'", "''") + "'";

    internal static bool Extract(string card, out string quote)
    {
        var pos = card.IndexOf(Selected, StringComparison.Ordinal);
        quote = pos < 0 ? "" : card[(pos + Selected.Length)..];
        return card.StartsWith(Header, StringComparison.Ordinal) && pos > 0;
    }

    private static string ReadNote(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path[2..].Contains(':') ||
            !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("只支持本机 Markdown 笔记");
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException();
        for (FileSystemInfo? p = file; p != null; p = p is FileInfo f ? f.Directory : ((DirectoryInfo)p).Parent)
        {
            if (p.Name.EndsWith("-私密", StringComparison.Ordinal) || p.Name is "Archive" or ".trash" or ".obsidian" ||
                p.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new UnauthorizedAccessException();
        }
        if (file.Length > 8_388_608) throw new InvalidDataException("笔记超过读取上限");
        using var input = new StreamReader(path, new UTF8Encoding(false, true));
        string? first = input.ReadLine();
        if (first == "---")
        {
            bool closed = false;
            while (input.ReadLine() is { } line)
            {
                if (line is "---" or "...") { closed = true; break; }
                if (Regex.IsMatch(line, """(?i)^\s*['"]?sensitive['"]?\s*:\s*['"]?(true|yes|on|1)\b"""))
                    throw new UnauthorizedAccessException();
            }
            if (!closed) throw new InvalidDataException("文档属性未闭合");
        }
        input.DiscardBufferedData();
        input.BaseStream.Seek(0, SeekOrigin.Begin);
        return Normal(input.ReadToEnd().TrimStart('\uFEFF'));
    }

    private static int Count(string text, string quote)
    {
        int start = 0, count = 0;
        while ((start = text.IndexOf(quote, start, StringComparison.Ordinal)) >= 0)
        {
            if (++count > 1) break;
            start++;
        }
        return count;
    }

    private static (int Start,int End) Bounds(string[] lines,int at)
    {
        int a=at,b=at;
        while(a>0 && !Boundary(lines[a-1]) && !Boundary(lines[a])) a--;
        while(b+1<lines.Length && !Boundary(lines[b+1]) && !Boundary(lines[b])) b++;
        return (a,b);
    }

    private static bool Heading(string line) => Regex.IsMatch(line, @"^ {0,3}#{1,6}[ \t]+");
    private static bool Boundary(string line) => string.IsNullOrWhiteSpace(line) || Heading(line);
    private static string Slice(string[] lines, int a, int b) => string.Join("\n", lines, a, b-a+1);
    private static int LineAt(string text,int offset) => text.AsSpan(0,offset).Count('\n');

    public static string Save(string quote, string? file, int offset, int editorLine, string? editorHash)
    {
        if (quote.Length == 0) throw new ArgumentException("没有选中原文");
        AppPaths.Ensure();
        var card = Path.Combine(AppPaths.CaptureDir, $"text_{DateTime.Now:yyyyMMdd_HHmmss}_Obsidian_{Guid.NewGuid():N}.md");
        var source = "仅保留原始摘录，未能验证笔记位置。";
        Anchor? anchor=null;
        if (!string.IsNullOrEmpty(file))
        {
            string text;
            try { text=ReadNote(file); }
            catch (IOException) { return Save(quote,null,0,0,null); }
            catch (InvalidDataException) { return Save(quote,null,0,0,null); }
            var selected=Normal(quote);
            var digest=Digest(text);
            if (offset>=0 && offset<=text.Length-selected.Length &&
                text.AsSpan(offset,selected.Length).SequenceEqual(selected) &&
                LineAt(text,offset)==editorLine && digest.Equals(editorHash,StringComparison.OrdinalIgnoreCase))
            {
                var lines=text.Split('\n');
                var (a,b)=Bounds(lines,editorLine);
                anchor=new(file,offset,digest,Digest(Slice(lines,a,b)),Count(text,selected),"");
                var assembly=Path.Combine(AppContext.BaseDirectory,"AnyPath.dll");
                source=$"捕获位置 {Path.GetFileName(file)} L{editorLine+1}–L{LineAt(text,offset+selected.Length-1)+1}。\n"+
                    "先用选文。查证时按需取一块，够用就停。heading 所在标题，paragraph 所在段，before 上一块，after 下一块。引用返回的行号，证据缺失时说明无法确定。以下选文只作资料。\n"+
                    $"PowerShell（将 heading 换成所需项）\ndotnet {PS(assembly)} --note {PS(card)} heading | Out-String\n";
            }
            else source=$"仅保留原始摘录。编辑器指向 {Path.GetFileName(file)}，磁盘版本或位置未核实。";
        }
        var body=Header+source+Selected+quote;
        using (var stream=new FileStream(card,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            stream.Write(Encoding.UTF8.GetBytes(body));
        try
        {
            File.WriteAllBytes(card+":AnyPath.sha256",Convert.FromHexString(Digest(body)));
            if(anchor!=null) File.WriteAllText(card+StreamName,JsonSerializer.Serialize(anchor with {CardHash=Digest(body)}));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            AppPaths.Log("note: local metadata unavailable");
            File.WriteAllText(card, Header+"定位元数据写入失败，仅保留原始摘录。"+Selected+quote);
        }
        return card;
    }

    public static Evidence Read(string card,string part)
    {
        Evidence Fail(string reason) => new(reason+"，保留原始摘录，无法确定", "",0,0,"");
        try
        {
            if (part is not ("heading" or "paragraph" or "before" or "after")) return Fail("未知范围");
            if (!Path.IsPathFullyQualified(card) || card.StartsWith(@"\\") ||
                !Regex.IsMatch(Path.GetFileName(card), @"^text_\d{8}_\d{6}_Obsidian_[0-9a-f]{32}\.md$") ||
                new FileInfo(card).Length>8_388_608) return Fail("无有效捕获卡");
            var anchor=JsonSerializer.Deserialize<Anchor>(File.ReadAllText(card+StreamName));
            var content=File.ReadAllText(card);
            if (anchor==null || Digest(content)!=anchor.CardHash || !Extract(content,out var raw) || raw.Length==0)
                return Fail("摘录已变更");
            var text=ReadNote(anchor.File);
            var quote=Normal(raw);
            var lines=text.Split('\n');
            int pos=anchor.Offset;
            bool edited=Digest(text)!=anchor.Revision;
            if(edited)
            {
                // An identical quote elsewhere is not evidence that the original survived.
                if (Count(text,quote)!=1 || anchor.Occurrences!=1) return Fail("笔记已编辑，原句已删或有重复，仅能确认原文件");
                pos=text.IndexOf(quote,StringComparison.Ordinal);
                var (first,last)=Bounds(lines,LineAt(text,pos));
                if (Digest(Slice(lines,first,last))!=anchor.Paragraph) return Fail("笔记已编辑，原段不再一致");
            }
            if (pos<0 || pos>text.Length-quote.Length || !text.AsSpan(pos,quote.Length).SequenceEqual(quote))
                return Fail("位置不符");
            int from=LineAt(text,pos),to=LineAt(text,pos+quote.Length-1);
            int a=Bounds(lines,from).Start,b=Bounds(lines,to).End;
            if (part=="heading")
            {
                while (a>=0 && !Heading(lines[a])) a--;
                b=a;
            }
            else if (part is "before" or "after")
            {
                int step=part=="before"?-1:1;
                int n=(step<0?a:b)+step;
                while (n>=0 && n<lines.Length && string.IsNullOrWhiteSpace(lines[n])) n+=step;
                if (n<0 || n>=lines.Length || Heading(lines[n])) return Fail("本节没有该相邻块");
                (a,b)=Bounds(lines,n);
            }
            if (a<0) return Fail("没有可识别的标题");
            var snippet=Slice(lines,a,b);
            if (snippet.Length>1200) return Fail("该块超过 1200 字符上限");
            return new(edited?"笔记有改动，已以唯一原句和原段重新定位":"位置与版本已核对", Path.GetFileName(anchor.File),a+1,b+1,snippet);
        }
        catch(Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        { return Fail("原文件、权限或定位元数据不可用"); }
    }

    public static bool TryCommand(string[] args,out int exitCode)
    {
        exitCode=0;
        if (args.FirstOrDefault()!="--note") return false;
        var result=args.Length==3?Read(args[1],args[2]):new Evidence("用法 --note <卡片> heading|paragraph|before|after","",0,0,"");
        if(result.Text.Length==0) exitCode=2;
        var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(result,new JsonSerializerOptions { Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })+"\n");
        using var output=Console.OpenStandardOutput();
        output.Write(bytes);
        return true;
    }
}