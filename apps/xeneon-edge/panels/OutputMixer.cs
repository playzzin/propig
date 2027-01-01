using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

internal record MixerChange(string Id,int? Level,bool? Muted);
internal record MixerStrip(string Id,string Name,int Level,bool Muted,bool Active);
internal record MixerSnapshot(string Device,MixerStrip Master,MixerStrip[] Apps);

internal sealed class OutputMixer
{
    readonly object gate = new();
    readonly byte[] salt = RandomNumberGenerator.GetBytes(32);
    long timestamp;
    MixerSnapshot? last;
    static bool DeviceError(Exception e) => e is COMException or InvalidOperationException or
        InvalidCastException or UnauthorizedAccessException or ArgumentException or
        System.ComponentModel.Win32Exception or NotSupportedException or NullReferenceException;
    string Key(string device,string app) => Convert.ToHexString(
        HMACSHA256.HashData(salt,Encoding.UTF8.GetBytes(device + "\n" + app)).AsSpan(0,12));

    static (string, string) Application(AudioSessionControl session)
    {
        if (session.IsSystemSoundsSession) return ("system","시스템 소리");
        if (session.GetProcessID>0)
        {
            using var process=Process.GetProcessById((int)session.GetProcessID);
            var raw=process.ProcessName;
            string id=raw.ToLowerInvariant();
            string title=id switch {
                "msedge" => "Edge","chrome" => "Chrome","firefox" => "Firefox",
                "msedgewebview2" => "WebView2","kakaotalk" => "카카오톡",
                "ms-teams" => "Teams","icue" => "iCUE","wmplayer" => "미디어 플레이어",
                "spotify" => "Spotify","discord" => "Discord","obs64" => "OBS Studio",
                "explorer" => "탐색기","streamdeck" => "Stream Deck","aside" => "Aside",
                _ => raw
            };
            return ("app/"+id,title);
        }
        return ("session/"+session.GetSessionInstanceIdentifier,"오디오 앱");
    }
    static int Percent(float x)=>Math.Clamp((int)Math.Round(x*100),0,100);

    internal MixerSnapshot? Read()
    {
        lock(gate)
        {
            if(last!=null && Environment.TickCount64-timestamp<420) return last;
            try {last=Visit(null,out _);timestamp=Environment.TickCount64;return last;}
            catch(Exception ex) when(DeviceError(ex)){return last=null;}
        }
    }
    internal bool Apply(MixerChange change)
    {
        lock(gate)
        {
            // Reject stale targets if the app or default output changed since the last poll.
            if(last==null || Environment.TickCount64-timestamp>12000 ||
               (last.Master.Id!=change.Id && !last.Apps.Any(s=>s.Id==change.Id)))return false;
            last=null;
            try { Visit(change,out bool found);return found; }
            catch(Exception ex) when(DeviceError(ex)) {return false;}
        }
    }

    MixerSnapshot Visit(MixerChange? command,out bool changed)
    {
        changed=false;
        using var api=new MMDeviceEnumerator();
        using var output=api.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        string device=output.ID;
        string mainKey=Key(device,"master");
        var master=output.AudioEndpointVolume;
        if(command?.Id==mainKey)
        {
            if(command.Level is int n)master.MasterVolumeLevelScalar=n/100f;
            else if(command.Muted is bool m)master.Mute=m;
            changed=true;
        }
        var primary=new MixerStrip(mainKey,"전체",Percent(master.MasterVolumeLevelScalar),master.Mute,true);
        var strips=new Dictionary<string,MixerStrip>();
        var sessions=output.AudioSessionManager.Sessions;
        for(int i=0;i<sessions.Count;i++)
        {
            try
            {
                using var session=sessions[i];
                var state=session.State;
                if(state==AudioSessionState.AudioSessionStateExpired)continue;
                var (group,title)=Application(session);
                string key=Key(device,group);
                var control=session.SimpleAudioVolume;
                if(control==null)continue;
                if(command?.Id==key)
                {
                    if(command.Level is int v)control.Volume=v/100f;
                    else if(command.Muted is bool muted)control.Mute=muted;
                    changed=true;
                }
                var strip=new MixerStrip(key,title,Percent(control.Volume),control.Mute,
                    state==AudioSessionState.AudioSessionStateActive);
                if(!strips.TryGetValue(key,out var prior)||(!prior.Active&&strip.Active))strips[key]=strip;
            }
            catch(Exception e) when(DeviceError(e)) { /* An application may exit while enumerating. */ }
        }
        return new MixerSnapshot(output.FriendlyName,primary,strips.Values
            .OrderByDescending(s=>s.Active).ThenBy(s=>s.Name=="시스템 소리").ThenBy(s=>s.Name).ToArray());
    }
}
