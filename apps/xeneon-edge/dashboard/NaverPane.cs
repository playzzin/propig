using System.Globalization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace XeneonDashboard;

// The interactive surface is only needed for NAVER's sign-in. NaverFeed owns
// the read-only service summaries and shares this profile.
sealed class NaverPane(Form owner, Action<object> post) : IDisposable
{
    readonly NaverFeed feed=new(owner,post);
    WebView2? view;
    string tab="", state="closed";
    Rectangle slot;
    bool open, initialized, disposed, inboxVisible;
    ulong navigation;

    public bool Open => open;
    public object Status => new { visible=open && view?.Visible==true, state=open?state:"closed", summary=feed.Status };
    public void HomeReady()=>feed.HomeReady();
    public void Poll(){if(!open)feed.Poll();}

    internal static string? Service(string tab) => tab switch
    {
        "calendar"=>"https://calendar.naver.com/main",
        "tasks"=>"https://calendar.naver.com/tasks.nhn",
        "memo"=>"https://memo.naver.com/",
        "mail"=>"https://mail.naver.com/",
        _=>null
    };

    internal static bool Allowed(string url) =>
        Uri.TryCreate(url,UriKind.Absolute,out var uri) && uri.Scheme==Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.UserInfo.Length==0 &&
        uri.IdnHost is "calendar.naver.com" or "memo.naver.com" or "mail.naver.com" or "nid.naver.com";

    static Rectangle Slot(string[] parts)
    {
        if(parts.Length!=6 || parts[0]!="naver" || Service(parts[1])==null)return Rectangle.Empty;
        Span<int> edges=stackalloc int[4];
        for(int i=0;i<4;i++)
            if(!int.TryParse(parts[i+2],NumberStyles.None,CultureInfo.InvariantCulture,out edges[i]))return Rectangle.Empty;
        // Never let a remote surface cover the page rail, service bar, clock or footer.
        var box=Rectangle.FromLTRB(edges[0],edges[1],edges[2],edges[3]);
        return box.Width>=1300 && box.Height>=400 && new Rectangle(920,98,1640,530).Contains(box)
            ?box:Rectangle.Empty;
    }

    void Report()
    {
        if(!open || disposed)return;
        post(new { type="naver", state, tab, back=initialized && view?.CoreWebView2?.CanGoBack==true });
    }

    public void MailMessage(string message)
    {
        if(disposed)return;
        if(message=="mail:show"){inboxVisible=true;return;}
        if(message is "mail:cancel" or "mail:hide"){
            if(message=="mail:hide"){inboxVisible=false;feed.ClearFiles();}
            feed.CancelLetter();return;
        }
        if(open||!inboxVisible)return;
        if(message=="mail:files"){feed.FindFiles();return;}
        if(message=="mail:cancel-file"||message.StartsWith("mail:file:n:",StringComparison.Ordinal)){feed.Media(message);return;}
        if(message.Length>125||!message.StartsWith("mail:body:n:",StringComparison.Ordinal))return;
        var parts=message.Split(':');
        if(parts.Length==5&&parts[3].Length is >0 and <=40&&parts[3].All(char.IsAsciiLetterOrDigit)&&
            parts[4].Length==64&&parts[4].All(char.IsAsciiHexDigit))feed.OpenLetter(parts[3],parts[4]);
    }

    public void Close(bool notify=true)
    {
        feed.CancelLetter();
        if(!open)return;
        open=false;
        if(view!=null)view.Visible=false;
        if(notify)post(new {type="naver",state="closed"});
    }

    public void Message(string message)
    {
        if(disposed)return;
        if(!open && message.StartsWith("naver:edit:",StringComparison.Ordinal) && message.Length<=36000){
            feed.Change(message[11..]);return;
        }
        if(message.Length>80)return;
        if(message=="naver:close"){Close(false);return;}
        if(message=="naver:refresh"){feed.Refresh();return;}
        if(!open&&message.StartsWith("naver:month:",StringComparison.Ordinal)){feed.Month(message[12..]);return;}
        try
        {
            if(message=="naver:back"){
                if(open && initialized && view?.CoreWebView2?.CanGoBack==true)view.CoreWebView2.GoBack();
                return;
            }
            if(message=="naver:reload"){
                if(!open)return;
                if(!initialized || state=="offline")Load();
                else view!.CoreWebView2.Reload();
                return;
            }
            var parts=message.Split(':');
            var area=Slot(parts);
            if(area.IsEmpty || !owner.ClientRectangle.Contains(area))return;
            bool resume=!open && tab==parts[1] && state=="login" && feed.WaitingForLogin;
            tab=parts[1];slot=area;open=true;
            if(view!=null)view.Bounds=slot;
            if(resume && initialized){Show();Report();}
            else Load();
        }
        catch(Exception ex) when(ex is InvalidOperationException or System.Runtime.InteropServices.COMException){Failed();}
    }

    void Show()
    {
        if(!open || view==null || disposed)return;
        view.Bounds=slot;
        view.Visible=true;
        view.BringToFront();
    }

    async void Load()
    {
        try
        {
            state="loading";
            if(view!=null)view.Visible=false;
            Report();
            if(view==null)
            {
                var pane=new WebView2{Visible=false,Bounds=slot,DefaultBackgroundColor=Color.FromArgb(16,39,67),
                    AccessibleName="네이버 서비스",AllowExternalDrop=false};
                view=pane;
                owner.Controls.Add(pane);
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.DataFolder,"NaverWebViewData"));
                if(disposed || pane!=view)return;
                await pane.EnsureCoreWebView2Async(env);
                if(disposed || pane!=view)return;
                Configure(pane.CoreWebView2);
                pane.ZoomFactor=0.85;
                initialized=true;
            }
            // If a tab changed while the controller was starting, load the latest choice only.
            if(open && initialized)view.CoreWebView2.Navigate(Service(tab)!);
        }
        catch(Exception){Failed();}
    }

    void Failed()
    {
        if(disposed)return;
        state="offline";
        var previous=view;
        view=null;
        initialized=false;
        previous?.Dispose();
        Report();
    }

    internal static void Restrict(CoreWebView2 core,Action<CoreWebView2DownloadStartingEventArgs>? selected=null)
    {
        var settings=core.Settings;
        settings.IsWebMessageEnabled=false;
        settings.AreHostObjectsAllowed=false;
        settings.IsPasswordAutosaveEnabled=false;
        settings.IsGeneralAutofillEnabled=false;
        settings.AreDevToolsEnabled=false;
        settings.AreBrowserAcceleratorKeysEnabled=false;
        settings.AreDefaultContextMenusEnabled=false;
        settings.IsStatusBarEnabled=false;
        settings.IsSwipeNavigationEnabled=false;
        core.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
        core.DownloadStarting+=(_,e)=>{if(selected==null)e.Cancel=true;else selected(e);};
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
    }

    void Configure(CoreWebView2 core)
    {
        Restrict(core);
        core.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if(!open || disposed)return;
            if(e.IsUserInitiated && Allowed(e.Uri))core.Navigate(e.Uri);
            else if(e.IsUserInitiated)Blocked();
        };
        core.NavigationStarting+=(_,e)=>{
            if(!Allowed(e.Uri)){e.Cancel=true;Blocked();return;}
            navigation=e.NavigationId;
            state="loading";
            Report();
        };
        // Back and in-panel links may switch services without a toolbar tap.
        // Only the four known tab names ever reach the local home component.
        core.SourceChanged+=(_,_)=>{
            if(disposed || view?.CoreWebView2!=core || !Allowed(core.Source))return;
            var uri=new Uri(core.Source);
            tab=uri.IdnHost switch {
                "mail.naver.com"=>"mail",
                "memo.naver.com"=>"memo",
                "calendar.naver.com" when uri.AbsolutePath.StartsWith("/tasks",StringComparison.OrdinalIgnoreCase)=>"tasks",
                "calendar.naver.com" when uri.AbsolutePath=="/main"=>"calendar",
                _=>tab
            };
            Report();
        };
        core.NavigationCompleted+=(_,e)=>{
            if(disposed || e.NavigationId!=navigation || view?.CoreWebView2!=core)return;
            if(!e.IsSuccess || e.HttpStatusCode>=400 || !Allowed(core.Source)){
                state="offline";
                view.Visible=false;
            }else{
                state=new Uri(core.Source).IdnHost=="nid.naver.com"?"login":"ready";
                if(state=="login"){feed.SignedOut();Show();}
                else{
                    // A service can redirect to sign-in via client script. Keep
                    // that page out of the foreground while the feed verifies it.
                    view.Visible=false;
                    if(feed.WaitingForLogin)feed.Refresh(afterLogin:true);
                }
            }
            Report();
        };
        core.ProcessFailed+=(_,e)=>{
            if(!disposed && e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                owner.BeginInvoke((Action)(()=>{if(view?.CoreWebView2==core)Failed();}));
        };
    }

    void Blocked()
    {
        if(open && !disposed)post(new {type="naver",state="blocked",back=view?.CoreWebView2?.CanGoBack==true});
    }

    public void Dispose()
    {
        disposed=true;
        feed.Dispose();
        open=false;
        view?.Dispose();
        view=null;
    }
}
