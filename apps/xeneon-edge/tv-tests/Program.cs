using XeneonDashboard;

const string id="AbcDE_f-012";
foreach(var link in new[]{
    $"https://www.youtube.com/watch?v={id}&list=ignore", $"https://youtu.be/{id}?t=32",
    $"https://music.youtube.com/watch?list=x&v={id}", $"https://m.youtube.com/shorts/{id}",
    $"https://youtube.com/live/{id}"})
    if(TvVideo.FromLink(link," 제목\r\n")!=new TvVideo(id,"제목"))throw new Exception("valid video");
foreach(var link in new[]{
    null, "file:///watch?v="+id, "http://www.youtube.com/watch?v="+id,
    "https://www.youtube.com.attacker.invalid/watch?v="+id,"https://www.youtube.com@invalid.test/watch?v="+id,
    "https://u@www.youtube.com/watch?v="+id,"https://youtube.com:9000/watch?v="+id,
    "https://youtube.com/watch?v="+id+"&v="+id, "https://youtube.com/results?search_query="+id,
    "https://youtu.be/"+id+"/trailing", "https://www.youtube.com/watch?v=short",
    "https://youtube.com/watch?v=abcd%2Ffghijk","https://youtube.com/watch?v="+id+"\r\n",
    "https://youtube.com/watch?v=ab구DE_f-012"})
    if(TvVideo.FromLink(link)!=null)throw new Exception("unsafe link");
foreach(var app in new[]{"youtube","ytmusic","netflix"})
    foreach(var mode in new[]{"web","tv","type"}){
        var req=MediaSearch.Parse($"find:{mode}:{app}:바다 & sky:#1");
        if(req?.Query!="바다 & sky:#1"||req.Web.Fragment!=""||req.Web.Query.Contains('&'))throw new Exception("unsafe query");
    }
if(MediaSearch.Parse("find:tv:youtube:input\r\ninjection")!=null)throw new Exception("control characters");
Console.WriteLine("PASS TV 5 accepted links, 14 invalid links, 3 search modes × 3 apps and control rejection");
foreach(var bad in new[]{null,"127.0.0.1","::1","10.1.2.3:5555","10.1.1.1\n","0.0.0.0","10.0.0.2 x","10.1","192.169.10.20"})
    if(TvScreenSource.PrivateHost(bad))throw new Exception("unsafe screen target");
const string tv="10.0.0.3:5555";
const string others="List of devices attached\nemulator-5586\tdevice\n10.0.0.31:5555\tdevice\n";
if(!TvScreenSource.PrivateHost("10.0.0.3")||TvScreenSource.State(others,tv)!="missing"||
    TvScreenSource.State(others+tv+"\tunauthorized",tv)!="unauthorized"||
    TvScreenSource.State(others+tv+"\tdevice\n"+tv+"\tdevice",tv)!="ambiguous"||
    TvScreenSource.State(others+tv+"\tdevice",tv)!="device")throw new Exception("TV isolation");
var header=Convert.FromHexString("89504E470D0A1A0A0000000D4948445200000780000004380806000000000000000000000049454E44AE426082");
if(TvScreenSource.FrameStart(header)!=0||TvScreenSource.FrameStart(header[..16])!=-1||
    TvScreenSource.FrameStart(header[..^1])!=-1)throw new Exception("screen header");
var line=System.Text.Encoding.ASCII.GetBytes(new string('x',63)+"\r\n");
if(TvScreenSource.FrameStart([..line,..header])!=65||TvScreenSource.FrameStart([0,..header])!=-1||
    TvScreenSource.FrameStart([..new byte[520],..header])!=-1)throw new Exception("vendor prefix");
header[17]=1;
if(TvScreenSource.FrameStart(header)!=-1)throw new Exception("oversized");
Console.WriteLine("PASS isolated TV screen target, emulator exclusion, authorization and frame size gates");
