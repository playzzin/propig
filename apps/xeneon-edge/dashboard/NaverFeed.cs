using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;

namespace XeneonDashboard;

// The service view shares NAVER's profile. Only explicit home commands may edit.
// No access to credentials, WebView messages, private APIs or disk copy of the feed.
sealed partial class NaverFeed(Form owner, Action<object> post) : IDisposable
{
    internal sealed record Item(string title,string? detail=null,string? day=null,string? time=null,bool unread=false,string? anchor=null,string? endDay=null,bool before=false,bool after=false)
    {
        public string key=>Digest(new {title,day,endDay,time,anchor});
    }
    internal sealed record Card(int? count,Item[] items,bool more=false,DateTimeOffset? checkedAt=null,string? month=null);
    static readonly string[] Tabs=["mail","calendar","tasks","memo"];
    static readonly Lazy<string> Reader=new(()=>{
        using var stream=typeof(NaverFeed).Assembly.GetManifestResourceStream("XeneonDashboard.NaverReader.js")!;
        using var sr=new StreamReader(stream);
        return sr.ReadToEnd();
    });
    WebView2? reader;
    DateTimeOffset due;
    DateTimeOffset? updated;
    bool disposed, busy;
    int generation;
    string state="waiting";
    Dictionary<string,Card> cards=new();
    Card? selected;
    string? wanted,queued;
    static string ThisMonth=>DateTime.Today.ToString("yyyy-MM",System.Globalization.CultureInfo.InvariantCulture);
    static bool MonthKey(string? value)=>value?.Length==7 && DateOnly.TryParseExact(value+"-01","yyyy-MM-dd",
        System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _);
    public bool WaitingForLogin => state=="login";
    public object Status => new {state,services=cards.Keys.ToArray(),updated};

    public void HomeReady()
    {
        if(!busy && DateTimeOffset.Now>=due)Poll();
        else Publish();
    }

    void Publish()
    {
        if(!disposed)post(new {type="naver",feed=new {state,updated,cards,busy,selected,wanted,files=withFiles?.items,fileError}});
    }

    public void SignedOut()
    {
        generation++;CancelLetter();ClearFiles();
        ticket=null;selected=null;wanted=queued=null;
        state="login";
        updated=null;
        cards.Clear();
        due=DateTimeOffset.MaxValue;
        Publish();
    }

    public void Refresh(bool afterLogin=false)
    {
        if(disposed || (!afterLogin && busy))return;
        if(afterLogin){generation++;state="waiting";}
        due=default;
        Poll();
    }

    public async void Poll()
    {
        if(disposed || busy || DateTimeOffset.Now<due || !owner.Visible)return;
        int current=generation;
        busy=true;
        due=DateTimeOffset.Now.AddMinutes(5);
        if(updated?.LocalDateTime.Date!=DateTime.Today){cards.Clear();updated=null;}
        state="loading";
        Publish();
        var next=new Dictionary<string,Card>();
        try
        {
            var core=await EnsureReader();
            // NAVER fills its calendar grid only in a rendering WebView. Keep the
            // disabled child completely outside the clipped dashboard client area.
            reader!.SendToBack();
            reader.Visible=true;
            foreach(var tab in Tabs)
            {
                if(disposed || current!=generation || !owner.Visible)return;
                try
                {
                    var card=await Read(core,tab,current);
                    if(card!=null)next[tab]=card;
                }
                catch(TimeoutException){core.Stop();}
                if(disposed || current!=generation)return;
                if(IsLogin(core.Source)){SignedOut();return;}
            }
        }
        catch(Exception)
        {
            reader?.Dispose();reader=null;
        }
        finally
        {
            if(!disposed && reader!=null)reader.Visible=false;
            busy=false;
            if(!disposed && current==generation)
            {
                cards=next;
                if(wanted!=null&&wanted!=ThisMonth&&queued==null)queued=wanted;
                updated=cards.Count==0?null:DateTimeOffset.Now;
                state=cards.Count==Tabs.Length?"ready":cards.Count>0?"partial":"offline";
                due=DateTimeOffset.Now.AddMinutes(cards.Count==Tabs.Length?5:2);
            }
            if(!disposed && state=="waiting")Poll();
            else if(!disposed){Publish();DrainMonth();}
        }
    }

    // Only the current and selected month are kept, so the home count always
    // refers to today even when browsing or editing a different month.
    public void Month(string value)
    {
        if(disposed||WaitingForLogin||!MonthKey(value))return;
        wanted=value;
        queued=value;
        DrainMonth();
    }
    void Retain(string tab,Card card)
    {
        card=card with {checkedAt=DateTimeOffset.Now};
        if(tab=="calendar"&&card.month!=ThisMonth)selected=card;
        else cards[tab]=card;
    }
    async void DrainMonth()
    {
        if(disposed||busy||queued==null||WaitingForLogin||!owner.Visible)return;
        string month=queued;
        queued=null;
        if(month==ThisMonth&&cards.ContainsKey("calendar")){Publish();return;}
        int current=generation;
        busy=true;Publish();
        try{
            var core=await FreshReader();
            if(disposed||current!=generation)return;
            var card=await Read(core,"calendar",current,month);
            if(disposed||current!=generation)return;
            if(IsLogin(core.Source)){SignedOut();return;}
            if(card!=null)Retain("calendar",card);
            else if(month!=ThisMonth)selected=null;
        }catch(Exception){selected=null;}
        finally{
            if(!disposed){
                if(reader!=null)reader.Visible=false;
                busy=false;Publish();
                if(state=="waiting")Poll();else DrainMonth();
            }
        }
    }

    static bool IsLogin(string uri)=>NaverPane.Allowed(uri) && new Uri(uri).IdnHost=="nid.naver.com";
    // A fragment-only month change can skip NavigationStarting. Use a fresh
    // document for each independent edit/readback, keeping the signed-in profile.
    async Task<CoreWebView2> FreshReader()
    {
        reader?.Dispose();reader=null;
        var core=await EnsureReader();
        reader!.SendToBack();
        reader.Visible=true;
        return core;
    }

    async Task<CoreWebView2> EnsureReader()
    {
        if(reader?.CoreWebView2 is {} core)return core;
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.DataFolder,"NaverWebViewData"));
        ObjectDisposedException.ThrowIf(disposed,this);
        var pane=new WebView2{Visible=false,Bounds=new Rectangle(-2200,-1500,2010,1290),Enabled=false,AllowExternalDrop=false,TabStop=false};
        reader=pane;
        owner.Controls.Add(pane);
        await pane.EnsureCoreWebView2Async(env);
        ObjectDisposedException.ThrowIf(disposed,this);
        var c=pane.CoreWebView2;
        NaverPane.Restrict(c);
        c.NewWindowRequested+=(_,e)=>e.Handled=true;
        c.NavigationStarting+=(_,e)=>e.Cancel=!NaverPane.Allowed(e.Uri);
        c.Settings.AreDefaultScriptDialogsEnabled=false;
        c.IsMuted=true;
        pane.ZoomFactor=0.85;
        return c;
    }

    async Task<Card?> Read(CoreWebView2 core,string tab,int current,string? month=null)
    {
        var url=NaverPane.Service(tab)!;
        if(tab=="calendar"){
            month??=ThisMonth;
            if(!MonthKey(month))return null;
            // This is the same monthly view link produced by the web calendar.
            var fragment=new {sSection="scheduleMain",oParameter=new {sViewType="month",sDate=month+"-01"}};
            url+="#"+Uri.EscapeDataString(JsonSerializer.Serialize(fragment));
        }
        var origin=new Uri(url).IdnHost;
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ulong navigation=0;
        void Started(object? _,CoreWebView2NavigationStartingEventArgs e){navigation=e.NavigationId;}
        void Finished(object? _,CoreWebView2NavigationCompletedEventArgs e){
            if(e.NavigationId==navigation)ready.TrySetResult(e.IsSuccess && e.HttpStatusCode<400);
        }
        core.NavigationStarting+=Started;
        core.NavigationCompleted+=Finished;
        try
        {
            core.Navigate(url);
            if(!await ready.Task.WaitAsync(TimeSpan.FromSeconds(12)))return null;
        }
        finally
        {
            if(!disposed){core.NavigationStarting-=Started;core.NavigationCompleted-=Finished;}
        }
        // Login redirects can be client-side. Never run the reader on a login page.
        for(int i=0;i<16;i++)
        {
            await Task.Delay(i==0?850:450);
            if(disposed || current!=generation)return null;
            string source=core.Source;
            if(!NaverPane.Allowed(source) || new Uri(source).IdnHost!=origin)return null;
            string raw=await core.ExecuteScriptAsync("("+Reader.Value+")('"+tab+"')").WaitAsync(TimeSpan.FromSeconds(4));
            if(disposed || current!=generation || core.Source!=source)return null;
            if(raw.Length>96000)return null;
            if(raw=="null")continue;
            try{
                var card=JsonSerializer.Deserialize<Card>(raw);
                if(tab=="calendar"&&card?.month!=month)continue;
                if(card?.items is {Length:<=80} && card.count is not <0 &&
                    card.items.All(t=>t?.title is {Length:>0 and <=240} && t.detail?.Length is not >160 &&
                        t.day?.Length is not >10 && t.endDay?.Length is not >10 && t.time?.Length is not >20 && t.anchor?.Length is not >160))return card;
            }catch(JsonException){}
            return null;
        }
        return null;
    }

    int letterVersion;
    sealed record LetterResult(string code,string? body=null,LetterFile[]? files=null);
    public void CancelLetter(){letterVersion++;media.Close();}
    public async void OpenLetter(string request,string key)
    {
        media.Close();
        int version=++letterVersion,current=generation;
        bool Live()=>!disposed&&owner.Visible&&current==generation&&version==letterVersion;
        void Reply(string code,string? body=null,LetterFile[]? files=null){
            if(Live())post(new {type="letter",provider="n",request,code,body,
                files=code=="ok"?media.Open(request,Describe(files)):null});
        }
        cards.TryGetValue("mail",out var card);
        bool filtered=card?.items.Any(i=>i.key==key)!=true;
        if(filtered)card=withFiles;
        if(card==null||card.items.Count(i=>i.key==key)!=1){
            Reply("changed");return;
        }
        var original=card.items.First(i=>i.key==key);
        if(original.anchor==null){Reply("unavailable");return;}
        for(int i=0;busy&&i<200&&Live();i++)await Task.Delay(100);
        if(!Live())return;
        if(busy){Reply("busy");return;}
        busy=true;Publish();
        bool opened=false;
        try{
            var core=await FreshReader();
            if(!Live())return;
            // The isolated reader is destroyed on exit. Block remote message
            // resources and keep the official inbox application functional.
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested+=(_,e)=>{
                if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var url)||url.Scheme!="https"||
                    !(url.IdnHost=="mail.naver.com"||url.IdnHost.EndsWith(".pstatic.net",StringComparison.Ordinal)||
                      url.IdnHost.EndsWith(".naver.com",StringComparison.Ordinal))||
                    e.ResourceContext is CoreWebView2WebResourceContext.Image or CoreWebView2WebResourceContext.Media)
                    e.Response=core.Environment.CreateWebResourceResponse(null,403,"Blocked","");
            };
            var fresh=await Read(core,"mail",current);
            if(!Live())return;
            if(IsLogin(core.Source)){SignedOut();return;}
            if(fresh==null){Reply("unavailable");return;}
            Retain("mail",fresh);
            if(filtered){
                fresh=await AttachmentList(core,Live);
                if(!Live())return;
                if(fresh==null){Reply("unavailable");return;}
                withFiles=fresh;
            }
            var rows=fresh.items.Where(i=>i.anchor==original.anchor&&i.title==original.title&&i.detail==original.detail).ToArray();
            if(rows.Length!=1){Reply("changed");return;}
            async Task<LetterResult?> StepAsync(string stage){
                if(!Live()||!NaverPane.Allowed(core.Source)||new Uri(core.Source).IdnHost!="mail.naver.com")return null;
                var args=JsonSerializer.Serialize(new {stage,filtered,original.anchor,original.title,original.detail});
                var raw=await core.ExecuteScriptAsync("("+Reader.Value+")('mail',null,"+args+")").WaitAsync(TimeSpan.FromSeconds(5));
                if(!Live()||raw=="null"||raw.Length>4600000)return null;
                return JsonSerializer.Deserialize<LetterResult>(raw);
            }
            if((await StepAsync("open"))?.code!="opened"){Reply("changed");return;}
            opened=true;
            bool empty=false;
            for(int i=0;i<32&&Live();i++){
                await Task.Delay(i==0?480:260);
                if(!Live())return;
                if(IsLogin(core.Source)){SignedOut();return;}
                var result=await StepAsync("read");
                if(result is {code:"ok",body.Length:<401000}&&(result.body.Length>0||result.files?.Length>0)){
                    Reply("ok",result.body,result.files);return;
                }
                empty=result?.code=="empty";
            }
            Reply(empty?"empty":"unavailable");
        }catch(Exception){Reply("unavailable");}
        finally{
            if(!disposed){
                reader?.Dispose();reader=null;busy=false;
                // The official inbox may mark a selected message as read.
                if(opened&&original.unread&&generation==current)due=default;
                Publish();
                if(state=="waiting")Poll();else DrainMonth();
            }
        }
    }

    public void Dispose()
    {
        disposed=true;
        generation++;CancelLetter();ClearFiles();
        cards.Clear();selected=null;ticket=null;
        reader?.Dispose();reader=null;
    }
}
