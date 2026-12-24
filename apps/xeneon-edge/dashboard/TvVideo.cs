using System.Diagnostics;
using System.Text.Json;
using System.Web;

namespace XeneonDashboard;

internal record TvVideo(string id,string title)
{
    internal static bool IsId(string? s)=>s is {Length:11}&&s.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
    internal static bool YouTube(Uri u)=>u.IsAbsoluteUri&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&
        u.Host is "www.youtube.com" or "youtube.com" or "music.youtube.com" or "m.youtube.com";
    internal static TvVideo? FromLink(string? link,string? text=null)
    {
        if(link is not {Length:>0 and <=2048}||link.Any(char.IsControl)||
            !Uri.TryCreate(link,UriKind.Absolute,out var url)||!url.IsDefaultPort||url.UserInfo!=""||url.Scheme!="https")return null;
        string? id=url.Host=="youtu.be"?url.AbsolutePath[1..]:!YouTube(url)?null:
            url.AbsolutePath=="/watch"?HttpUtility.ParseQueryString(url.Query)["v"]:
            url.AbsolutePath.Split('/') is ["","shorts" or "live",var video]?video:null;
        if(!IsId(id))return null;
        var title=new string((text??"").Where(c=>!char.IsControl(c)&&c is not (>= '\u202a' and <= '\u202e')).Take(180).ToArray()).Trim();
        return new(id!,title.Length==0?"YouTube · "+id:title);
    }
}

// The worker knows only the paired receiver. Never pass search text, titles or a URL to Python.
internal sealed class TvCast(string directory) : IDisposable
{
    static readonly string Python=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Programs\Python\Python315\python.exe");
    public bool Installed=>File.Exists(Python)&&new[]{"cast_audio.py","cast_state.py","receiver.id","CastLib/pychromecast/quick_play.py"}
        .All(file=>File.Exists(Path.Combine(directory,file)));
    Process? worker;
    bool disposed;
    public record Reply(bool sent,string? app,string? state,string? title,bool matched,string? host);
    readonly SemaphoreSlim gate=new(1,1);
    public async Task<Reply?> Read(string? id=null)
    {
        if(disposed||id!=null&&!TvVideo.IsId(id)||!await gate.WaitAsync(id==null?0:3000))return null;
        try{
            if(disposed)return null;
            if(worker==null||worker.HasExited){
                Stop();
                if(!Installed)return null;
                var info=new ProcessStartInfo(Python){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                    WorkingDirectory=directory,RedirectStandardInput=true,RedirectStandardOutput=true};
                using var script=new StreamReader(typeof(TvCast).Assembly.GetManifestResourceStream("XeneonDashboard.TvCast.py")!);
                foreach(string arg in new[]{"-I","-B","-u","-c",script.ReadToEnd()})info.ArgumentList.Add(arg);
                worker=Process.Start(info)!;
            }
            await worker.StandardInput.WriteLineAsync(id??"status");
            await worker.StandardInput.FlushAsync();
            string? json=await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(id==null?13:45));
            return json is {Length:<3000}?JsonSerializer.Deserialize<Reply>(json):null;
        }catch(Exception){Stop();return null;}
        finally{gate.Release();}
    }
    void Stop()
    {
        if(worker==null)return;
        try{if(!worker.HasExited)worker.Kill();}
        catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        worker.Dispose();worker=null;
    }
    public void Dispose(){disposed=true;Stop();}
}
