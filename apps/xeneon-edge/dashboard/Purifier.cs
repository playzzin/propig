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
    const string Detail=App+"/com.magic.iot.ui.applianceDetail.ApplianceDetailActvity";
    const string Model="SK매직 all in one 직수 얼음정수기";
    readonly string cache;
    readonly Binding? binding;
    internal Sample? Last {get;private set;}
    internal bool Enabled=>binding!=null;
    internal Purifier(string directory)
    {
        cache=Path.Combine(directory,"purifier-last.json");
        try{
            var file=Path.Combine(directory,"purifier.json");
            if(!File.Exists(file))return;
            var b=JsonSerializer.Deserialize<Binding>(File.ReadAllText(file));
            if(b==null||!Path.IsPathFullyQualified(b.Adb)||b.Adb.StartsWith(@"\\")||
               !string.Equals(Path.GetFileName(b.Adb),"adb.exe",StringComparison.OrdinalIgnoreCase)||
               b.Sha256?.Length!=64||b.Device?.Length!=64)return;
            binding=b;
            if(File.Exists(cache)&&new FileInfo(cache).Length<1024){
                var prior=JsonSerializer.Deserialize<Sample>(File.ReadAllText(cache));
                if(prior!=null&&DateTimeOffset.Now-prior.observed is {TotalHours:>=0 and <24})Last=prior;
            }
        }catch(Exception e)when(e is IOException or ArgumentException or UnauthorizedAccessException or JsonException){}
    }
    static string Digest(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
    async Task<string> Run(CancellationToken ct,params string[] args)
    {
        ct.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(binding!.Adb){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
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

    // Explicit actions can open the official app or one of its named tabs.
    // Background refresh never taps, wakes the phone, changes a setting or dispenses water.
    internal async Task<string> Update(string mode,CancellationToken cancellation)
    {
        if(binding==null)return "missing";
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        var ct=limit.Token;
        try {
            using(var stream=File.OpenRead(binding.Adb))
                if(Convert.ToHexString(await SHA256.HashDataAsync(stream,ct))!=binding.Sha256)return "binding";
            var serial=(await Run(ct,"devices")).Split('\n').Select(s=>s.Trim().Split('\t'))
                .SingleOrDefault(p=>p is [_, "device"]&&Digest(Encoding.UTF8.GetBytes(p[0]))==binding.Device)?[0];
            if(string.IsNullOrEmpty(serial))return "usb";
            Task<string> Shell(string cmd)=>Run(ct,"-s",serial,"shell",cmd);
            async Task<string> Focus(){
                var focus=await Shell("dumpsys window policy | grep 'showing='; dumpsys window | grep 'mCurrentFocus='");
                return focus.Contains("showing=false")&&!focus.Contains("showing=true")?focus.Trim():"";
            }
            var front=await Focus();
            if(front=="")return "locked";
            if(!front.Contains(Detail)){
                if(mode=="open"&&!front.Contains(" "+App+"/"))
                    await Shell("am start -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -n com.magic.cs/.activity.IntroActivity");
                return "open";
            }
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
            Last=sample;
            try{
                await File.WriteAllTextAsync(cache+".new",JsonSerializer.Serialize(sample),ct);
                File.Move(cache+".new",cache,true);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            return "live";
        }catch(Exception e)when(e is IOException or InvalidOperationException or OperationCanceledException or
            System.ComponentModel.Win32Exception or UnauthorizedAccessException or XmlException or CryptographicException){
            return "retry";
        }
    }
}
