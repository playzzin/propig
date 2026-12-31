using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace XeneonDashboard;

// Narrow local adapter for the official SK app. Only the five display values
// are allowed out of this class. Never persist the phone UI, a nickname or login.
sealed class Purifier
{
    internal record Sample(string cold,string hot,string ice,string nozzle,string chamber,DateTimeOffset observed);
    record Binding(string Adb,string Sha256,string Device);
    const string App="com.magic.cs";
    // Android cannot resolve a package-only launcher intent for this version of SK.
    // Use its exported MAIN/LAUNCHER entry with the normal launcher task flags.
    internal const string DesktopLaunch="am start -a android.intent.action.MAIN -c android.intent.category.LAUNCHER "+
        "-f 0x10200000 -n "+App+"/.activity.IntroActivity";
    const string Detail=App+"/com.magic.iot.ui.applianceDetail.ApplianceDetailActvity";
    const string Model="SK매직 all in one 직수 얼음정수기";
    readonly string cache;
    readonly Binding? binding;
    readonly PurifierDesktop? pc;
    internal bool IsDesktop=>pc!=null;
    bool resume,recognized;
    internal enum Step { Start, Launched, Menu, Overview, Device }
    Step progress;
    int busyPolls,menuPolls;
    internal Sample? Last {get;private set;}
    // A second, read-only display can reuse a fresh sample without automating the
    // same Android window from two processes. Never extend the observation time.
    internal Sample? LatestShared(DateTimeOffset now){
        try{
            if(Enabled&&new FileInfo(cache) is {Exists:true,Length:>0 and <1024}&&
                JsonSerializer.Deserialize<Sample>(File.ReadAllText(cache)) is
                    {cold.Length:>0 and <=32,hot.Length:>0 and <=32,ice.Length:>0 and <=32} s&&
                (now-s.observed).TotalSeconds is >=-2 and <45)return s;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){}
        return null;
    }
    internal bool Enabled=>binding!=null;
    void RestartNavigation()
    {
        resume=recognized;
        progress=Step.Start;
        busyPolls=menuPolls=0;
    }
    internal Purifier(string directory)
    {
        bool desktop=File.Exists(Path.Combine(directory,"purifier-pc.json"));
        cache=Path.Combine(directory,desktop?"purifier-pc-last.json":"purifier-last.json");
        try{
            if(desktop){
                pc=new PurifierDesktop(directory);
                binding=new(pc.Adb,pc.Hash,PurifierDesktop.Serial);
            }else{
                var file=Path.Combine(directory,"purifier.json");
                if(!File.Exists(file))return;
                var b=JsonSerializer.Deserialize<Binding>(File.ReadAllText(file));
                if(b==null||!Path.IsPathFullyQualified(b.Adb)||b.Adb.StartsWith(@"\\")||
                   !string.Equals(Path.GetFileName(b.Adb),"adb.exe",StringComparison.OrdinalIgnoreCase)||
                   b.Sha256?.Length!=64||b.Device?.Length!=64)return;
                binding=b;
            }
            if(File.Exists(cache)&&new FileInfo(cache).Length<1024){
                var prior=JsonSerializer.Deserialize<Sample>(File.ReadAllText(cache));
                if(prior is {cold:not null,hot:not null,ice:not null,nozzle:not null,chamber:not null}&&
                   prior.observed!=default&&prior.observed<=DateTimeOffset.Now.AddSeconds(2)){
                    recognized=resume=pc!=null;
                    if(DateTimeOffset.Now-prior.observed is {TotalHours:>=0 and <24})Last=prior;
                }
            }
        }catch(Exception e)when(e is IOException or ArgumentException or UnauthorizedAccessException or JsonException){}
    }
    static string Digest(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
    async Task<string> Run(CancellationToken ct,params string[] args)
    {
        ct.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(binding!.Adb){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
        if(pc!=null){
            pc.EnvironmentFor(start);
            start.ArgumentList.Add("-P");
            start.ArgumentList.Add(PurifierDesktop.Port);
        }
        foreach(string arg in args)start.ArgumentList.Add(arg);
        using var p=Process.Start(start)??throw new IOException();
        try{
            var data=p.StandardOutput.ReadToEndAsync(ct);
            var err=p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            await err;
            if(p.ExitCode!=0)throw new IOException();
            return await data;
        }finally{
            if(!p.HasExited)try{p.Kill();}catch(InvalidOperationException){}
        }
    }
    static string Text(XElement e)=>((string?)e.Attribute("text")??"").Trim();
    static XElement[] Nodes(string xml){
        int end=xml.LastIndexOf("</hierarchy>",StringComparison.Ordinal);
        if(end<0||end>1_000_000)return [];
        using var reader=XmlReader.Create(new StringReader(xml[..(end+12)]),new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1_000_000});
        return XDocument.Load(reader).Descendants("node").Where(e=>(string?)e.Attribute("package")==App&&
            (string?)e.Attribute("bounds")!="[0,0][0,0]"&&(string?)e.Attribute("password")!="true"&&Text(e)!="").ToArray();
    }
    internal static Sample? ReadStatus(string xml)=>Extract(Nodes(xml));
    static Sample? Extract(XElement[] nodes)
    {
        var words=nodes.Select(Text).ToArray();
        if(!words.Contains(Model)||!words.Contains("상태표시")||!words.Contains("제품작동")||
            words.Any(s=>s.Contains("연결 끊김")||s.Contains("연결되어 있지")||s.Contains("오프라인")))return null;
        string After(int i,int n)=>i<0||i+n>=words.Length?"":words[i+n];
        string Water(int i){
            var reading=After(i,1);
            if(Regex.IsMatch(reading,@"^\d{1,3}(?:\.\d)?\s*(?:°C|℃)$"))return reading;
            return After(i,2) switch{
                "정상 작동 중 입니다." or "정상 작동 중입니다."=>"정상",
                "사용 안 함" or "꺼짐"=>"꺼짐",_=>"—"};
        }
        string Care(string part){
            int i=Array.FindIndex(words,s=>s.StartsWith(part+" UV 안심케어",StringComparison.Ordinal));
            if(i<0)return "—";
            if(words[i].Contains("진행 중")||words[i].Contains("작동 중"))return "관리 중";
            var m=Regex.Match(After(i,1),@"^남은시간\s*:\s*(\d{1,2})시간\s*([0-5]\d)분$");
            return m.Success?$"{m.Groups[1].Value}시간 {m.Groups[2].Value}분":"—";
        }
        int cold=Array.IndexOf(words,"냉수"),hot=Array.IndexOf(words,"온수"),ice=Array.IndexOf(words,"얼음");
        if(cold<0||hot<=cold||ice<=hot||!words.Any(s=>s.StartsWith("코크 UV 안심케어")))return null;
        var m=Regex.Match(After(ice,1),@"^얼음[양량]\s*(보통|적음|많음|가득|부족|없음|만빙)$");
        string fill=m.Success?m.Groups[1].Value:"";
        if(After(ice,2).StartsWith("얼음 생성 중"))fill+=(fill==""?"":" · ")+"생성 중";
        string a=Water(cold),b=Water(hot),c=Care("코크"),d=Care("아이스룸");
        if(a=="—"&&b=="—"&&c=="—"&&d=="—"&&fill=="")return null;
        return new(a,b,fill==""?"—":fill,c,d,DateTimeOffset.Now);
    }

    // The PC can return to a previously connected device after a cold start.
    // The phone path only reads the foreground and never wakes or navigates it in a poll.
    internal async Task<string> Update(string mode,CancellationToken cancellation)
    {
        if(binding==null)return "missing";
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        var ct=limit.Token;
        try {
            using(var stream=File.OpenRead(binding.Adb))
                if(Convert.ToHexString(await SHA256.HashDataAsync(stream,ct))!=binding.Sha256)return "binding";
            string? serial;
            bool show=mode is "open" or "controls" or "stats" or "client";
            if(pc!=null){
                var state=await pc.Prepare(show,ct);
                if(state!=null){
                    if(state=="boot")RestartNavigation();
                    return state;
                }
                serial=PurifierDesktop.Serial;
                try{
                    var name=await Run(ct,"-s",serial,"emu","avd","name");
                    if(name.Split('\n')[0].Trim()!=PurifierDesktop.Name)return "binding";
                    if((await Run(ct,"-s",serial,"shell","getprop sys.boot_completed")).Trim()!="1")return "boot";
                }catch(IOException)when(pc.Starting){return "boot";}
                pc.Booted();
                var pkg=await Run(ct,"-s",serial,"shell","pm list packages -i com.magic.cs");
                if(!Regex.IsMatch(pkg.Trim(),@"^package:com\.magic\.cs\s+installer=com\.android\.vending$"))return "setup";
            }else{
                serial=(await Run(ct,"devices")).Split('\n').Select(s=>s.Trim().Split('\t'))
                    .SingleOrDefault(p=>p is [_, "device"]&&Digest(Encoding.UTF8.GetBytes(p[0]))==binding.Device)?[0];
            }
            if(string.IsNullOrEmpty(serial))return "usb";
            Task<string> Shell(string cmd)=>Run(ct,"-s",serial,"shell",cmd);
            async Task<string> Focus(){
                var focus=await Shell("dumpsys window policy | grep 'showing='; dumpsys window | grep 'mCurrentFocus='");
                return focus.Contains("showing=false")&&!focus.Contains("showing=true")?focus.Trim():"";
            }
            var front=await Focus();
            if(front=="")return "locked";
            if(pc!=null){
                if(mode is "open" or "client")RestartNavigation();
                bool launchable=front.Contains(" com.google.android.apps.nexuslauncher/")||
                    show&&front.Contains(" com.android.vending/");
                if(launchable&&(resume||show)&&progress==Step.Start){
                    progress=Step.Launched;
                    var result=await Shell(DesktopLaunch);
                    if(result.Contains("Error:",StringComparison.OrdinalIgnoreCase))return "open";
                    return "loading";
                }
                if(front.Contains(" com.android.settings/")&&front.Contains("FallbackHome")&&++busyPolls<=6)return "loading";
                if(progress==Step.Launched&&launchable&&++busyPolls<=3)return "loading";
                if(!front.Contains(" "+App+"/")||front.Contains("Login",StringComparison.OrdinalIgnoreCase))return "open";
                if(progress==Step.Launched&&front.Contains("IntroActivity")){
                    if(++busyPolls<=8)return "loading";
                    resume=false;
                    return "open";
                }
                var network=await Shell("dumpsys connectivity | grep 'Active default network'");
                if(!Regex.IsMatch(network,@"Active default network:\s*\d+\b"))return "offline";
            }
            if(!front.Contains(Detail)){
                if(pc==null&&mode=="open"&&!front.Contains(" "+App+"/"))
                    await Shell("am start -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -n com.magic.cs/.activity.IntroActivity");
                bool deviceList=front.Contains(" "+App+"/com.magic.iot.ui.main.activity.IOTMainActivity");
                if(pc!=null&&resume&&progress<Step.Device&&
                    (deviceList||front.Contains(" "+App+"/com.magic.cs.activity.MainActivity"))){
                    var list=await Run(ct,"-s",serial,"exec-out","uiautomator","dump","/dev/tty");
                    var target=ResumeTarget(list,deviceList,out bool blocked);
                    if(target is { } next&&next.Stage>progress&&await Focus()==front){
                        progress=next.Stage;
                        menuPolls=0;
                        await Shell($"input tap {next.X} {next.Y}");
                        return "loading";
                    }
                    // The cold WebView can take longer to publish its first menu than
                    // Android takes to launch it. Only retry observations, never a tap.
                    if(!blocked&&++menuPolls<=(progress==Step.Launched?8:3))return "loading";
                    resume=false;
                }
                return "open";
            }
            resume=false;
            var xml=await Run(ct,"-s",serial,"exec-out","uiautomator","dump","/dev/tty");
            if(await Focus()!=front)return "open";
            var nodes=Nodes(xml);
            if(!nodes.Any(e=>Text(e)==Model))return "open";
            var sample=Extract(nodes);
            string? label=mode switch{"controls"=>"제품작동","stats"=>"사용통계","open" when sample==null=>"상태표시",_=>null};
            if(label!=null){
                // All three tabs must form the same top navigation strip. Do not
                // guess coordinates on a new layout, popup or translated app.
                var tabs=new[]{"상태표시","제품작동","사용통계"}.Select(title=>nodes.FirstOrDefault(n=>Text(n)==title)).ToArray();
                if(tabs.Any(t=>t==null))return "detail";
                var tab=tabs.First(n=>Text(n!)==label);
                var bounds=Regex.Match((string?)tab?.Attribute("bounds")??"",@"^\[(\d{1,4}),(\d{1,4})\]\[(\d{1,4}),(\d{1,4})\]$");
                if(!bounds.Success)return "detail";
                int N(int index)=>int.Parse(bounds.Groups[index].Value);
                int x=(N(1)+N(3))/2,y=(N(2)+N(4))/2;
                if(x<=0||y<=0||N(1)>=N(3)||N(2)>=N(4)||tabs.Any(t=>{
                    var rect=Regex.Match((string?)t!.Attribute("bounds")??"",@"^\[\d+,(\d+)\]\[\d+,(\d+)\]$");
                    return !rect.Success||y<=int.Parse(rect.Groups[1].Value)||y>=int.Parse(rect.Groups[2].Value);
                })||await Focus()!=front)return "detail";
                await Shell($"input tap {x} {y}");
                return label=="상태표시"?"loading":"detail";
            }
            if(sample==null)return "detail";
            recognized=pc!=null;
            Last=sample;
            try{
                await File.WriteAllTextAsync(cache+".new",JsonSerializer.Serialize(sample),ct);
                File.Move(cache+".new",cache,true);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            return "live";
        }catch(OperationCanceledException)when(pc!=null&&!cancellation.IsCancellationRequested&&limit.IsCancellationRequested){
            return "stalled";
        }catch(Exception e)when(e is IOException or InvalidOperationException or OperationCanceledException or
            System.ComponentModel.Win32Exception or UnauthorizedAccessException or XmlException or CryptographicException){
            return "retry";
        }
    }
    // Only the known read-only menu and a unique matching appliance may be
    // selected. Never tap account prompts, controls, payments or ambiguous rows.
    internal static (int X,int Y,Step Stage)? ResumeTarget(string xml,bool deviceList)=>ResumeTarget(xml,deviceList,out _);
    static (int X,int Y,Step Stage)? ResumeTarget(string xml,bool deviceList,out bool blocked){
        var nodes=Nodes(xml);
        blocked=xml.Contains("password=\"true\"")||nodes.Any(n=>Text(n)!="결제정보 변경"&&Regex.IsMatch(Text(n),
           "로그인|인증|승인|비밀번호|동의|결제|제품작동|설정|출수|계속하기|오늘 하루|허용하시|삭제하시"));
        if(blocked)return null;
        XElement[] candidates;
        Step stage;
        if(deviceList){
            if(!nodes.Any(n=>Text(n)=="가전 목록"))return null;
            candidates=nodes.Where(n=>(string?)n.Attribute("resource-id")==App+":id/text_model_name").ToArray();
            stage=Step.Device;
        }else if(nodes.Any(n=>Text(n)=="오늘의 취수량"||Text(n)=="IOT 실행")){
            // On the signed-in product overview the footer IOT tab just reopens this screen.
            if(!nodes.Any(n=>Text(n)=="오늘의 취수량")||
                nodes.Count(n=>Regex.IsMatch(Text(n),"^"+Regex.Escape(Model)+@"\s*WPU-I220$"))!=1)return null;
            candidates=nodes.Where(n=>Text(n)=="IOT 실행"&&(string?)n.Attribute("class")=="android.widget.Button").ToArray();
            stage=Step.Overview;
        }else{
            candidates=nodes.Where(n=>Text(n).ToUpperInvariant() is "IOT" or "MY IOT").ToArray();
            stage=Step.Menu;
        }
        if(candidates.Length!=1)return null;
        var node=candidates[0];
        if((string?)node.Attribute("enabled")!="true"||Bounds(node) is not { } box)return null;
        if(deviceList){
            // SK 1.8.2 handles taps on a ListView row whose label is not clickable.
            // Target only the model text, never the row centre or the adjacent delete button.
            if(Text(node)!=Model||!node.Ancestors().Any(n=>(string?)n.Attribute("resource-id")==App+":id/listView"))return null;
            var remove=nodes.Where(n=>Text(n)=="삭제").ToArray();
            if(remove.Length!=1||Bounds(remove[0]) is not { } other||
                box.Right>=other.Left||box.Bottom<=other.Top||box.Top>=other.Bottom)return null;
        }else if(!node.AncestorsAndSelf().Any(n=>(string?)n.Attribute("package")==App&&
            (string?)n.Attribute("clickable")=="true"))return null;
        return ((box.Left+box.Right)/2,(box.Top+box.Bottom)/2,stage);
    }
    static (int Left,int Top,int Right,int Bottom)? Bounds(XElement node)
    {
        var m=Regex.Match((string?)node.Attribute("bounds")??"",@"^\[(\d{1,4}),(\d{1,4})\]\[(\d{1,4}),(\d{1,4})\]$");
        if(!m.Success)return null;
        int N(int i)=>int.Parse(m.Groups[i].Value);
        if(N(1)>=N(3)||N(2)>=N(4)||N(3)>800||N(4)>1740)return null;
        return (N(1),N(2),N(3),N(4));
    }
}
