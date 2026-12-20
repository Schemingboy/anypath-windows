using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using AnyPath.Core;
using AnyPath.Interop;

namespace AnyPath.Capture;

public static class ObsidianCapture
{
    // The expression is constant. Neither note text nor file names become executable code.
    private const string Query = """
        (()=>{const v=app.workspace.activeLeaf?.view,f=v?.file;
        if(v?.getViewType?.()!=='markdown'||!f||f.extension!=='md')return 'NO_EDITOR';
        const root=app.vault.adapter.basePath;
        if(!root||root.endsWith('-私密')||/^(Archive|\.trash)\//i.test(f.path)||/^(true|yes|on|1)$/i.test(String(app.metadataCache.getFileCache(f)?.frontmatter?.sensitive).trim()))return 'PROTECTED';
        const e=v.editor,doc=v.contentEl.ownerDocument,s=doc.getSelection();
        let value='',q='',line=-1,offset=-1;
        if(v.getMode()==='preview'){
          if(s&&!s.isCollapsed){
            if(s.rangeCount!==1)return 'MULTIPLE';
            const r=s.getRangeAt(0),pane=v.previewMode?.containerEl||v.contentEl;
            if(!pane.contains(r.commonAncestorContainer))return 'OUTSIDE';
            q=s.toString();
            if(!q)return 'OUTSIDE';
            value=v.data||'';
            const sections=v.previewMode?.renderer?.sections;
            const section=node=>sections?.find?.(b=>b.el?.contains(node));
            const first=section(r.startContainer),last=section(r.endContainer);
            const start=first?.start?.offset,end=last?.end?.offset;
            if(Number.isInteger(start)&&Number.isInteger(end)&&start>=0&&end<=value.length&&start<end){
              const raw=value.slice(start,end),at=raw.indexOf(q);
              if(at>=0&&raw.lastIndexOf(q)===at){
                offset=start+at;
              }else if(first===last&&raw===first.el.textContent){
                const prefix=r.cloneRange();
                prefix.selectNodeContents(first.el);
                prefix.setEnd(r.startContainer,r.startOffset);
                const exact=start+prefix.toString().length;
                if(value.startsWith(q,exact))offset=exact;
              }
              if(offset>=0)line=value.slice(0,offset).split(String.fromCharCode(10)).length-1;
            }
          }
        }else{
          if(!e)return 'NO_EDITOR';
          if(e.listSelections().length!==1)return 'MULTIPLE';
          const p=e.getCursor('from');
          q=e.getSelection();value=e.getValue();line=p.line;offset=e.posToOffset(p);
        }
        if(value.length>8388608)return 'TOO_LARGE';
        const data={File:require('path').join(root,f.path),Quote:q,Line:line,Offset:offset,Hash:require('crypto').createHash('sha256').update(value).digest('hex'),Vault:app.vault.getName()};
        return 'AP1:'+Buffer.from(JSON.stringify(data),'utf8').toString('base64')})()
        """;

    private record Selection(string File,string Quote,int Line,int Offset,string Hash,string Vault);

    public static CaptureResult? TryCapture(ForegroundApp app, bool quotePaths = false)
    {
        if (!app.ProcessName.Equals("Obsidian",StringComparison.OrdinalIgnoreCase)) return null;
        var cli = Path.ChangeExtension(app.ExePath, ".com");
        if (!File.Exists(cli)) return null;
        try
        {
            var psi = new ProcessStartInfo(cli)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("eval");
            psi.ArgumentList.Add("code="+Query.Replace("\r","").Replace("\n"," "));
            using var process=Process.Start(psi);
            if (process==null) return null;
            var stdout=process.StandardOutput.ReadToEndAsync();
            var stderr=process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(3500))
            {
                process.Kill();
                return CaptureResult.Fail("Obsidian 响应超时，请重试。");
            }
            if (!Task.WaitAll([stdout,stderr],800)) return CaptureResult.Fail("未读到完整选区。");
            var response=stdout.Result.Trim();
            if (response.Contains("PROTECTED",StringComparison.Ordinal)) return CaptureResult.Fail("受保护的笔记不捕获。");
            if (response.EndsWith("MULTIPLE",StringComparison.Ordinal)) return CaptureResult.Fail("请只选中一处文字。");
            if (response.EndsWith("TOO_LARGE",StringComparison.Ordinal)) return CaptureResult.Fail("笔记超过大小限制。");
            if (response.EndsWith("OUTSIDE",StringComparison.Ordinal)) return CaptureResult.Fail("请在当前笔记正文中选择文字。");
            int mark=response.IndexOf("AP1:",StringComparison.Ordinal);
            if (mark<0) return null;
            var data=JsonSerializer.Deserialize<Selection>(Convert.FromBase64String(response[(mark+4)..].Trim()));
            if(data==null || NativeMethods.GetForegroundWindow()!=app.Hwnd ||
               !app.Title.Contains(data.Vault,StringComparison.OrdinalIgnoreCase) ||
               !app.Title.Contains(Path.GetFileNameWithoutExtension(data.File),StringComparison.OrdinalIgnoreCase) ||
               NativeMethods.GetWindowTitle(app.Hwnd)!=app.Title)
                return CaptureResult.Fail("无法核对当前笔记，请聚焦选文后重试。");
            if (data.Quote.Length == 0)
            {
                if (!File.Exists(data.File)) return CaptureResult.Fail("当前笔记还没有本地路径。");
                return CaptureResult.Success(ResolvedResult.FromPaths([data.File], "active-document", quotePaths));
            }
            var path=NoteEvidence.Save(data.Quote,data.File,data.Offset,data.Line,data.Hash);
            return CaptureResult.Success(ResolvedResult.FromCapture(path,"captured-text",data.Quote,36));
        }
        catch (UnauthorizedAccessException) {return CaptureResult.Fail("笔记受保护或无权读取。");}
        catch (Exception e) when(e is IOException or InvalidDataException or FormatException or JsonException or System.ComponentModel.Win32Exception)
        {
            AppPaths.Log("obsidian: "+e.GetType().Name);
            return CaptureResult.Fail("未能验证 Obsidian 选区，请重试。");
        }
    }
}