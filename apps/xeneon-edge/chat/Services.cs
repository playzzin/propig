using System.Diagnostics;
using System.Text.Json;

namespace EdgeChat;

record Service(string Id, string Name, string? Web, string[] Names, string? AppId=null)
{
    // Only fixed Windows app IDs, the standard Grok Bot shortcut or fixed official sites.
    // Neither the board nor a received notification can supply a launch argument.
    public string? Desktop => Id=="grok" ? Services.GrokLink() : AppId==null ? null : @"shell:AppsFolder\"+AppId;
    public string Label => Desktop!=null ? "PC 앱" : Id=="grok" ? "공식 사이트" : "웹";
    public bool Launch(Func<string,bool> open)
    {
        var desktop=Desktop;
        if(desktop!=null && open(desktop))return true;
        return Web!=null && open(Web);
    }
}

static class Services
{
    public static readonly Service[] Items=[
        new("kakao","카카오톡",null,["카카오톡","KakaoTalk"],@"{6D809377-6AF0-444B-8957-A3773F02200E}\Kakao\KakaoTalk\KakaoTalk.exe"),
        new("slack","슬랙","https://app.slack.com/client",["Slack","슬랙"],"com.tinyspeck.slackdesktop_8yrtsj140pw4g!Slack"),
        new("telegram","텔레그램","https://web.telegram.org/k/",["Telegram","Telegram Desktop","텔레그램"],"Telegram.TelegramDesktop"),
        new("pickle","피클",null,["Pickle","피클"],"Pickle.Desktop_kjx22g8qze1fg!Main"),
        new("muse","뮤즈","https://muse.ai/",["Meta Muse","Muse","뮤즈"]),
        new("duet","클로드 듀엣","https://claude.ai/duet",["Claude Duet","클로드 듀엣","Claude","클로드"]),
        new("dots","닷츠","https://chatgpt.com/dots",["OpenAI Dots","Dots","닷츠"]),
        new("grok","그록봇","https://x.ai/bot",["Grok Bot","그록봇"])
    ];

    public static Service? Get(string? id)=>Items.FirstOrDefault(s=>s.Id==id);
    public static bool Open(string target)
    {
        try {
            Process.Start(new ProcessStartInfo(target){UseShellExecute=true})?.Dispose();
            return true;
        } catch {return false;}
    }
    public static string? GrokLink()
    {
        foreach(var dir in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
            foreach(var file in new[]{@"Grok Bot.lnk",@"Grok Bot\Grok Bot.lnk",@"GrokBot\Grok Bot.lnk"}){
                var path=Path.Combine(Environment.GetFolderPath(dir),file);
                if(File.Exists(path))return path;
            }
        }
        return null;
    }
    public static Service? Identify(string? id,string? label)
    {
        // The Windows Claude app can emit notifications for more than one Claude surface.
        if(string.Equals(id,"Claude_pzs8sxrjxfjjc!Claude",StringComparison.OrdinalIgnoreCase))return Get("duet");
        return Items.FirstOrDefault(s=>s.AppId!=null && s.AppId.Equals(id,StringComparison.OrdinalIgnoreCase)) ??
            Items.FirstOrDefault(s=>s.Names.Any(x=>x.Equals(label?.Trim(),StringComparison.OrdinalIgnoreCase)));
    }
}

record Options(bool Enabled=false,string[]? Order=null)
{
    public static bool ValidOrder(string[]? order)=>order?.Length==Services.Items.Length &&
        order.Distinct().Count()==order.Length && order.All(id=>Services.Get(id)!=null);
    public IEnumerable<string> Ordered()=>ValidOrder(Order)?Order!:Services.Items.Select(s=>s.Id);
    public static Options Parse(string json)
    {
        // Retain the old tile's position, never its previously configurable address.
        var opt=JsonSerializer.Deserialize<Options>(json)??new();
        var order=opt.Order?.Select(id=>id=="doit"?"duet":id).ToArray();
        return opt with {Order=ValidOrder(order)?order:null};
    }
    public static Options Load()
    {
        try{return Parse(File.ReadAllText(Path.Combine(Program.Data,"options.json")));}
        catch{return new();}
    }
    public void Save()=>Program.Status("options",this);
}
