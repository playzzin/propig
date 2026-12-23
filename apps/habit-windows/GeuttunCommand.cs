using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace ProPig.Habits;

// Only the WPF process knows IDs, local paths, permissions and live window state.
// Rust receives labels and single-request indices over stdin, never process arguments.
internal sealed record GeuttunCommand(string Kind,string Title,string Profile,string Id,string Signature,string? Alias=null)
{
    internal const string EngineName="geuttun-core.exe";
    private static readonly UTF8Encoding Utf8=new(false,true);
    internal static string? BundledHash=>typeof(GeuttunCommand).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a=>a.Key=="GeuttunCoreSha256")?.Value;
    internal static string Bundled=>Path.Combine(AppContext.BaseDirectory,EngineName);

    internal static GeuttunCommand[] Catalog(QuickLauncherStore store,LauncherState state,LauncherPreferences prefs)
    {
        var library=store.LinkedDeck;
        var deck=library.Read();
        return state.Groups.Where(g=>g.Items.Count>0).Select(g=>new GeuttunCommand(
            g.Workspace==null?"group":"workspace",g.Name,state.ActiveProfileId,g.Id,LauncherWorkspace.Signature(g),
            prefs.VoiceNames?.GetValueOrDefault(state.ActiveProfileId+"/"+g.Id)))
            .Concat(deck.Pages.Where(p=>!p.IsGroup).Select(p=>new GeuttunCommand("page",p.Name,
                library.ActiveProfile(deck),p.Id,deck.ActivePageId))).ToArray();
    }

    internal static async Task<string> Communicate(string file,string expectedHash,string input,CancellationToken cancel)
    {
        if(!File.Exists(file) || new FileInfo(file).Length>8*1024*1024) throw new FileNotFoundException();
        await using var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        var hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel));
        if(!hash.Equals(expectedHash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        cancel.ThrowIfCancellationRequested();
        using var child=new Process { StartInfo=new(file) { UseShellExecute=false, CreateNoWindow=true,
            WorkingDirectory=Path.GetDirectoryName(file)!,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=Utf8,StandardOutputEncoding=Utf8 } };
        if(!child.Start()) throw new InvalidOperationException();
        try
        {
            await child.StandardInput.WriteAsync(input.AsMemory(),cancel);
            child.StandardInput.Close();
            var buffer=new char[128];
            int size=await child.StandardOutput.ReadBlockAsync(buffer.AsMemory(),cancel);
            if(size is 0 or >=128) throw new InvalidDataException();
            await child.WaitForExitAsync(cancel);
            if(child.ExitCode!=0) throw new InvalidDataException();
            return new string(buffer,0,size).TrimEnd('\r','\n');
        }
        finally
        {
            if(!child.HasExited) child.Kill();
        }
    }

    internal static async Task<(GeuttunCommand? Match,string Message)> Interpret(string text,GeuttunCommand[] choices,
        CancellationToken cancel,Func<string,CancellationToken,Task<string>>? transport=null,int timeoutMs=2000)
    {
        if(text.Length is 0 or >96 || text.Any(char.IsControl)) return (null,"한 줄로 입력하세요.");
        var nonce=Guid.NewGuid().ToString("N");
        var request=new StringBuilder(nonce).Append('\n').Append(text).Append('\n');
        for(int i=0;i<choices.Length;i++)
        {
            var choice=choices[i];
            foreach(string? label in new[]{choice.Title,choice.Alias})
                if(!string.IsNullOrWhiteSpace(label) && !label.Any(char.IsControl))
                    request.Append(choice.Kind).Append('\t').Append(i).Append('\t').Append(label).Append('\n');
        }
        if(Utf8.GetByteCount(request.ToString())>32768) return (null,"명령 목록이 너무 큽니다.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(timeoutMs);
        try
        {
            var data=request.ToString();
            var response=await (transport!=null?transport(data,stop.Token):
                Communicate(Bundled,BundledHash??"",data,stop.Token)).WaitAsync(stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if(response.Split('\t') is not [var id,var kind,var slot] || id!=nonce ||
                !int.TryParse(slot,System.Globalization.NumberStyles.None,null,out int index)) throw new InvalidDataException();
            return kind switch
            {
                "undo" when index==0=>(new("undo","방금 배치 되돌리기","","",""),"실행 전 배치를 확인하세요."),
                "workspace" or "group" or "page" when (uint)index<choices.Length && choices[index].Kind==kind =>
                    (choices[index],"실행 대상을 확인하세요."),
                "ambiguous"=>(null,"이름이 겹칩니다. 고유한 별칭을 사용하세요."),
                "unknown"=>(null,"현재 프로필에서 찾을 수 없습니다."),
                _=>throw new InvalidDataException()
            };
        }
        catch(OperationCanceledException) {return (null,cancel.IsCancellationRequested?"명령을 취소했습니다.":"해석 시간 초과 · 버튼으로 직접 실행하세요.");}
        catch(Exception e) when(WorkspaceRestore.Recoverable(e))
        {return (null,"명령 엔진을 확인할 수 없습니다. 버튼으로 직접 실행하세요.");}
    }
}

internal sealed partial class HabitApp
{
    internal void ShowCommandPage(QuickLauncherStore store,GeuttunCommand command)
    {
        LinkReady(store,false);
        var library=store.LinkedDeck;
        var deck=library.Read();
        if(command.Kind!="page" || library.ActiveProfile(deck)!=command.Profile || deck.ActivePageId!=command.Signature ||
            !deck.Pages.Any(p=>p.Id==command.Id && p.Name==command.Title && !p.IsGroup))
            throw new InvalidOperationException("프로필이 바뀌었습니다. 다시 찾아 주세요.");
        if(deck.ActivePageId!=command.Id) library.SelectCommandPage(command);
        FindOrOpen(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL));
        LinkReady(store,true);
    }
}
internal sealed partial class GeuttunDeckStore
{
    internal void SelectCommandPage(GeuttunCommand command)=>Load(state=>
    {
        if(ActiveProfile(state)!=command.Profile || state.ActivePageId!=command.Signature ||
            !state.Pages.Any(p=>p.Id==command.Id && p.Name==command.Title && !p.IsGroup))
            throw new InvalidOperationException(Changed);
        state.ActivePageId=command.Id;
    },snapshotWhileEditing:false);
}
