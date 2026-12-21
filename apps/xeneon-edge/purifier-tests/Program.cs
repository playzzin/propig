using System.Net;
using System.Text;
using System.Xml.Linq;
using XeneonDashboard;

// Only synthetic screen data. This test never starts Android or sends commands.
const string app="com.magic.cs", model="SK매직 all in one 직수 얼음정수기";
static void Check(bool ok,string test)
{
    if(!ok)throw new InvalidOperationException(test);
}
static XElement Label(string value,string bounds="[1,1][200,40]",bool button=false)=>
    new("node",new XAttribute("package",app),new XAttribute("text",value),
        new XAttribute("enabled","true"),new XAttribute("bounds",bounds),
        new XAttribute("class",button?"android.widget.Button":"android.widget.TextView"),
        new XAttribute("clickable",button));
static string Screen(params XElement[] nodes)=>new XElement("hierarchy",nodes).ToString();

var tab=Label("IOT","[474,1642][628,1668]",true);
var summary=Label(model+"WPU-I220");
var enter=Label("IOT 실행","[554,1454][768,1556]",true);
var usage=Label("오늘의 취수량");
var menu=Screen(Label("결제정보 변경"),tab);
Check(Purifier.ResumeTarget(menu,false)==(551,1655,Purifier.Step.Menu),"home tab");
var overview=Screen(tab,summary,usage,enter);
Check(Purifier.ResumeTarget(overview,false)==(661,1505,Purifier.Step.Overview),"launch the IoT list once");
foreach(string xml in new[]{Screen(tab,tab),Screen(tab,usage),Screen(enter,summary),Screen(tab,enter,usage,summary,enter),
    overview.Replace("WPU-I220","unknown"),overview.Replace("com.magic.cs","other"),overview.Replace("1556","2345"),
    menu.Replace("clickable=\"true\"","password=\"true\""),Screen(tab,Label("오늘 하루 열지 않기"))})
    Check(Purifier.ResumeTarget(xml,false)==null,"ambiguous menu or unsafe layout");

var title=Label("가전 목록");
var list=Label("");
list.SetAttributeValue("resource-id",app+":id/listView");
var name=Label(model,"[158,452][557,500]");
name.SetAttributeValue("resource-id",app+":id/text_model_name");
var remove=Label("삭제","[590,430][767,488]",true);
list.Add(name,remove);
var devices=Screen(title,list);
Check(Purifier.ResumeTarget(devices,true)==(357,476,Purifier.Step.Device),"model label target");
Check(Purifier.ResumeTarget(devices,false)==null,"ignore the wrong activity");
foreach(string xml in new[]{Screen(title,list,list),Screen(list),devices.Replace("삭제","다음"),
    devices.Replace("590","520"),devices.Replace("text_model_name","other"),devices.Replace(model,"다른 기기")})
    Check(Purifier.ResumeTarget(xml,true)==null,"reject an unverified row or overlapping action");
foreach(string text in new[]{"로그인","약관 동의","결제","제품작동","출수","삭제하시겠습니까?"}){
    Check(Purifier.ResumeTarget(Screen(title,list,Label(text)),true)==null,"blocked device list");
    Check(Purifier.ResumeTarget(Screen(tab,Label(text)),false)==null,"blocked menu");
}

string[] labels=[model,"상태표시","제품작동","개인 별명","코크 UV 안심케어 대기 중","남은시간 : 01시간 59분",
    "아이스룸 UV 안심케어 대기 중","남은시간 : 01시간 27분","냉수","-","정상 작동 중 입니다.",
    "온수","-","정상 작동 중 입니다.","얼음","얼음양 가득","얼음 생성 대기 중입니다."];
var detail=Screen(labels.Select(v=>Label(v)).ToArray());
var sample=Purifier.ReadStatus(detail);
Check(sample is {cold:"정상",hot:"정상",ice:"가득",nozzle:"01시간 59분",chamber:"01시간 27분"},"five values");
Check(sample!=null&&sample.GetType().GetProperties().Length==6&&!sample.ToString().Contains("개인 별명"),"do not include private labels");
Check(Purifier.ReadStatus(detail.Replace("얼음양 가득","얼음량 보통").Replace("생성 대기","생성"))?.ice=="보통 · 생성 중","ice generation");
Check(Purifier.ReadStatus(detail.Replace("개인 별명","오프라인"))==null,"offline");
Console.WriteLine("PASS SK purifier screen values, offline, menu order, safe list selection and rejection cases");

var now=DateTimeOffset.UtcNow;
foreach(var mode in new[]{"idle","paused","returning","docked","cleaning","error","charging"}){
    var reading=VacuumMonitor.Parse($$"""{"count":1,"mode":"{{mode}}","battery":"0","filter":100}""",now);
    Check(reading is ("live",{battery:0,filter:100,source:"ha"})&&reading.Sample.mode==mode,"parse "+mode);
    var value=reading.Sample!;
    Check(VacuumMonitor.Current(value,"live",now.AddSeconds(21)),"fresh");
    Check(!VacuumMonitor.Current(value,"live",now.AddSeconds(22)),"deadline");
    Check(!VacuumMonitor.Current(value,"live",now.AddSeconds(-15)),"future sample");
    Check(!VacuumMonitor.Current(value,"network",now),"network loss");
    Check(!VacuumMonitor.Current(value with {source="app"},"live",now),"app cache never live");
}
foreach(var bad in new[]{"", "{}", "null","[]","{\"count\":0}","{\"count\":2,\"battery\":80}",
    "{\"count\":1,\"mode\":\"unavailable\",\"battery\":72}", "{\"count\":1,\"mode\":\"arbitrary text\"}"})
    Check(VacuumMonitor.Parse(bad,now).Sample==null,"reject malformed and ambiguous data");
Check(VacuumMonitor.Parse("""{"count":1,"mode":"docked","battery":103,"filter":"-1"}""",now).Sample is {battery:null,filter:null},"invalid bounds");
Check(VacuumMonitor.Parse("""{"count":1,"mode":"cleaning","battery":91,"filter":"unknown"}""",now).Sample is {battery:91,filter:null},"independent sensors");
Check(VacuumMonitor.Parse("""{"count":1,"mode":"cleaning","filter":10.6}""",now).Sample is {battery:null,filter:11},"rounded percentage");
Console.WriteLine("PASS X1 PC readings, freshness, invalid/duplicate devices, stale app snapshots and partial responses");

var zones=new[]{"window","desk","water","tv","bath","vacuum"}.Select(k=>new RoomMap.Zone(k,k,[])).ToArray();
var pins=zones.Select(z=>new RoomMap.Pin(z.key,50,30)).ToArray();
var profile=new RoomMap.Profile(1,"Home",zones,[new(pins),new(pins)],[]);
Check(RoomMap.Valid(profile),"local profile");
Check(!RoomMap.Valid(profile with { zones=[..zones[..5],zones[2]] }),"repeated zone");
Check(!RoomMap.Valid(profile with { views=[new(pins),new([..pins[..5],pins[0]])] }),"wrong marker");
Check(!RoomMap.Valid(profile with { views=[new(pins),new([..pins[..5],pins[5] with {x=101}])] }),"outside map");
Check(RoomMap.Parse("""{"temp":0,"humidity":0,"motion":"off","left":0,"right":100}""")
    is {temp:0,humidity:0,motion:"off",left:0,right:100},"valid zeroes");
Check(RoomMap.Parse("""{"temp":100,"humidity":-1,"motion":"unknown","left":110,"right":-2}""")
    is {temp:null,humidity:null,motion:null,left:null,right:null},"no phantom values");
Console.WriteLine("PASS room profile shape, zone identity, invalid readings and zero position");

// Captive portals and empty or unrelated pages also return HTTP 200.
Check(HomeEndpoint.Manifest("""{"name":"Home Assistant"}"""u8.ToArray()),"HA manifest");
foreach(var text in new[]{"<title>Sign in</title>","[]","{}","{\"name\":null}","{\"name\":\"other\"}"})
    Check(!HomeEndpoint.Manifest(Encoding.UTF8.GetBytes(text)),"reject non-HA response");

static byte[] Number(int n)=>[(byte)(n>>8),(byte)n];
static byte[] Record(byte[] owner,int type,byte[] value)=>
    [..owner,..Number(type),0,1,0,0,0,120,..Number(value.Length),..value];
var serviceId=Guid.ParseExact("11111111111111111111111111111111","N");
var peer=IPAddress.Parse("192.168.1.8");
byte[] question=[15,.."_home-assistant"u8,4,.."_tcp"u8,5,.."local"u8,0,0,12,0,1];
byte[] instance=[4,.."test"u8,0xc0,12],host=[2,.."ha"u8,5,.."local"u8,0];
byte[] packet=[0,9,0x84,0,0,1,0,1,0,0,0,3,..question,
    ..Record([0xc0,12],12,instance),
    ..Record(instance,16,[37,.."uuid="u8,..Encoding.ASCII.GetBytes(serviceId.ToString("N"))]),
    ..Record(instance,33,[0,0,0,0,0,80,..host]),
    ..Record(host,1,peer.GetAddressBytes())];
bool Match(byte[] bytes)=>HomeEndpoint.Matches(bytes,9,peer,80,serviceId);
Check(Match(packet),"matched HA service");
Check(!HomeEndpoint.Matches(packet,9,peer,80,Guid.NewGuid()),"wrong instance");
Check(!HomeEndpoint.Matches(packet,9,peer,8123,serviceId),"wrong port");
Check(!HomeEndpoint.Matches(packet,9,IPAddress.Loopback,80,serviceId),"wrong host");
Check(!HomeEndpoint.Matches(packet,8,peer,80,serviceId),"wrong query");
for(int length=0;length<packet.Length;length++)Check(!Match(packet[..length]),"truncated reply");
packet[12]=0xc0;packet[13]=12;
Check(!Match(packet),"compression loop");
Console.WriteLine("PASS HA response, matching local service, wrong ID/host/port, truncation and DNS pointers");
