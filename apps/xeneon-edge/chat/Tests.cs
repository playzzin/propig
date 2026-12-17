namespace EdgeChat;
static class Tests
{
    public static void Check(bool ok,string what)
    {
        if(!ok)throw new InvalidOperationException(what);
        Passed.Add(what);
    }
    public static readonly List<string> Passed=[];
    public static int Run()
    {
        var result=1;
        using var view=new Shell(true);
        view.Bounds=new Rectangle(-21000,-19000,2468,720);
        view.Shown+=async(_,_)=>{
            try{
                var at=DateTimeOffset.Now;
                var rect=new Rectangle(-1700,830,2560,720);
                var s=new HostState("running","XENEON EDGE",6,rect.X,rect.Y,rect.Width,rect.Height,true,at,6,6);
                Check(s.Active(at,rect)&&Page.Content(rect)==new Rectangle(-1608,830,2468,720),"navigation rail");
                Check(Enumerable.Range(1,10).All(i=>(s with {page=i,shownPage=i}).Active(at,rect)==(i==6)),"only page 6");
                Check(!(s with {shownPage=5}).Active(at,rect)&&!(s with {chatPage=0}).Active(at,rect),
                    "no overlay on a pending transition or legacy dashboard");
                Check(!s.Active(at.AddSeconds(6),rect)&&!s.Active(at,Rectangle.Empty)&&
                    !(s with {status="closed"}).Active(at,rect)&&!(s with {fullScreen=false}).Active(at,rect),"missing, moved and stale");
                Check(Services.Items.Length==8 && Services.Get("doit")==null && Services.Get("duet")!.Web=="https://claude.ai/duet","Claude Duet only");
                Check(!Options.ValidOrder(Enumerable.Repeat("kakao",8).ToArray()) &&
                    Options.ValidOrder(Services.Items.Select(s=>s.Id).Reverse().ToArray()),"only complete unique app orders");
                var old=Options.Parse("""{"Enabled":true,"Order":["doit","grok","slack","kakao","telegram","muse","pickle","dots"],"Doit":"https://example.org","Bells":["doit"]}""");
                Check(old.Enabled && old.Ordered().First()=="duet" && old.Ordered().Count()==8 && !System.Text.Json.JsonSerializer.Serialize(old).Contains("example.org"),"old order, no old destination");
                var routes=new List<string>();
                foreach(var app in Services.Items)Check(app.Launch(dest=>{routes.Add(dest);return true;}),"launch "+app.Id);
                Check(routes.Count==8 && routes.Take(4).All(a=>a.StartsWith(@"shell:AppsFolder\")) &&
                      routes[4]=="https://muse.ai/" && routes[5]=="https://claude.ai/duet" && routes[6]=="https://chatgpt.com/dots" &&
                      routes[7]==(Services.GrokLink()??"https://x.ai/bot"),"eight fixed external destinations");
                routes.Clear();
                Check(Services.Get("slack")!.Launch(x=>{routes.Add(x);return x.StartsWith("https:");}) &&
                      routes.Count==2 && routes[1]=="https://app.slack.com/client","desktop failure to official web");
                Check(Services.Identify("Telegram.TelegramDesktop","")?.Id=="telegram" &&
                    Services.Identify(null,"피클")?.Id=="pickle" && Services.Identify(null,"Fake Slack")==null &&
                    Services.Identify("Claude_pzs8sxrjxfjjc!Claude",null)?.Id=="duet" &&
                    Services.Identify(null,"Claude Duet")?.Id=="duet" && Services.Identify(null,"두잇")==null &&
                    Services.Identify(null,"ChatGPT")==null && Services.Identify(null,"Chrome")==null,"notification allowlist");
                DateTimeOffset[] times=[at.AddMinutes(-3),at.AddDays(-2),at,at.AddMilliseconds(1),at.AddMinutes(-1),at.AddHours(-24)];
                Check(Inbox.Recent(times,t=>t,at,DateTimeOffset.MinValue).SequenceEqual(new[]{times[2],times[4],times[0],times[5]}),"24h sorted, no future or old alerts");
                Check(Inbox.Recent(times,t=>t,at,at.AddMinutes(-1)).SequenceEqual(new[]{at}),"widget-only dismissal");
                Check(Inbox.Recent(Enumerable.Range(0,30).Reverse(),t=>at.AddMinutes(-t),at,DateTimeOffset.MinValue).SequenceEqual(Enumerable.Range(0,20)),"latest twenty only");
                bool read=false;
                var notice=Inbox.Make("slack","test",at,false,()=>{read=true;return("A","B");});
                Check(!read && notice.body.Length==0 && notice.title.Length==0,"masked preview never read");
                var reveal=Inbox.Make("slack","test",at,true,()=>("A","B"));
                Check(reveal.title=="A" && reveal.body=="B","explicit preview");
                await view.CheckWeb();
                result=0;
                Program.Status("test",new{ok=true,Passed});
            }catch(Exception e){
                Program.Status("test",new{ok=false,Passed,code=e.GetType().Name,where=e is InvalidOperationException?e.Message.Take(90).ToArray():null});
            }finally{view.Close();}
        };
        Application.Run(view);
        return result;
    }
}

sealed partial class Shell
{
    readonly List<string> routed=[];
    bool CaptureLaunch(string destination){routed.Add(destination);return true;}
    static async Task Until(Func<Task<bool>> condition,string what)
    {
        for(int i=0;i<160;i++){
            if(await condition())return;
            await Task.Delay(60);
        }
        throw new InvalidOperationException(what);
    }
    public async Task CheckWeb()
    {
        InitBoard();
        await Until(()=>Task.FromResult(ready),"board startup");
        Task<string> Eval(string script)=>board.CoreWebView2.ExecuteScriptAsync(script);
        await Until(async()=>await Eval("document.querySelectorAll('.tile').length")=="8","render apps");
        Program.Status("measure",new {size=await Eval("[innerWidth,innerHeight,devicePixelRatio,document.body.scrollWidth,document.body.scrollHeight]"),width=ClientSize.Width,height=ClientSize.Height,dpi=DeviceDpi});
        Tests.Check(await Eval("Math.abs(document.body.scrollWidth-2468)<=2&&Math.abs(document.body.scrollHeight-720)<=1")=="true","physical size");
        Home();
        await Task.Delay(180);
        var mock=new[]{new Notice("telegram","test",DateTimeOffset.Now,"Mock","<h1>no markup</h1>")};
        Post(new{type="feed",list=mock,source="Allowed",enabled=true,revealing=true});
        await Until(async()=>await Eval("document.querySelectorAll('.note').length")=="1","render fake alerts");
        Tests.Check(await Eval("!document.querySelector('#feed h1')&&document.querySelector('#feed').textContent.includes('no markup')")=="true","escaped alert");
        Mask();
        await Until(async()=>await Eval("!document.querySelector('#feed').textContent.includes('no markup')")=="true","remask");
        Tests.Check(true,"masked after leaving");
        Tests.Check(await Eval("document.querySelectorAll('#web,iframe,#draft,#keys,input').length")=="0","local launch board only");
        await Eval("document.querySelector('[data-id=duet]').click();document.querySelector('[data-id=duet]').click()");
        await Until(()=>Task.FromResult(routed.Count>=1),"Duet launch");
        await Eval("chrome.webview.postMessage({action:'open',id:'unknown',text:'file:///x'});chrome.webview.postMessage({action:'open',id:'telegram',handle:'not-in-feed'});chrome.webview.postMessage({action:'external',id:'doit'})");
        await Task.Delay(100);
        Tests.Check(routed.SequenceEqual(new[]{"https://claude.ai/duet"}),"one launch for double tap, no external commands");
        notices=mock.ToList();
        Post(new{type="feed",list=mock,source="Allowed",enabled=true,revealing=true});
        await Until(async()=>await Eval("document.querySelector('#feed').textContent.includes('no markup')")=="true","mock preview");
        await Eval("document.querySelector('#feed .note').click()");
        await Until(()=>Task.FromResult(routed.Count==2),"notification launch");
        Tests.Check(routed.Last()==Services.Get("telegram")!.Desktop && !revealing && notices[0].body=="","enters native app and masks content");
        Home();
        Hide();
        await Task.Delay(130);
        Show();Home();
        await Until(async()=>await Eval("!document.querySelector('#main').hidden&&document.querySelectorAll('.tile').length===8")=="true","page return");
        Tests.Check(ready && Controls.Count==1 && !revealing,"single board and masked return");
        Tests.Check(Page.RaiseBoard(Handle) && Page.IsTopmost(Handle),"board layer after show");
        LeavePage();
        Tests.Check(!Visible && !Page.IsTopmost(Handle),"board hidden off page");
    }
}
