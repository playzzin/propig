using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Diagnostics;

namespace XeneonDashboard;

// The user can share this ordinary primary-monitor window with Skydive.
// No screen sharing, listening or device action is started on navigation.
sealed class RoomDesk : Form
{
    readonly WebView2 view=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(11,20,32)};
    readonly System.Windows.Forms.Timer tick=new(){Interval=800};
    SmartHome? home;
    internal static string Surface(){
        using var r=new StreamReader(typeof(RoomDesk).Assembly.GetManifestResourceStream("XeneonDashboard.RoomDeck.html")!);
        return r.ReadToEnd();
    }
    internal static void Open(){
        try{
            if(Environment.ProcessPath is not {} path)return;
            using var app=Process.Start(new ProcessStartInfo(path,"--roomdesk"){UseShellExecute=false});
        }catch(System.ComponentModel.Win32Exception){}
    }
    internal static void Run(){
        using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Xeneon.RoomDesk.Show",out var first);
        if(!first){signal.Set();return;}
        using var window=new RoomDesk(signal);
        Application.Run(window);
    }
    RoomDesk(EventWaitHandle signal){
        Text="그뚠뎃  ·  우리 집  |  PC · IoT";
        StartPosition=FormStartPosition.Manual;
        var a=Screen.PrimaryScreen?.WorkingArea??new Rectangle(0,0,1280,720);
        var width=Math.Min(1820,(int)(a.Width*.94));
        var height=Math.Min((int)(a.Height*.94),(int)(width*.53));
        Bounds=new Rectangle(a.X+(a.Width-width)/2,a.Y+(a.Height-height)/2,width,height);
        MinimumSize=new Size(Math.Min(930,width),Math.Min(510,height));
        Controls.Add(view);
        Shown+=Init;
        tick.Tick+=(_,_)=>{
            if(signal.WaitOne(0)){WindowState=FormWindowState.Normal;Activate();}
            home?.Activate(WindowState!=FormWindowState.Minimized);
            if(WindowState!=FormWindowState.Minimized)home?.Refresh();
        };
        FormClosed+=(_,_)=>{tick.Dispose();home?.Dispose();};
    }
    async void Init(object? sender,EventArgs args){
        try{
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.DataFolder,"WebViewData"));
            await view.EnsureCoreWebView2Async(env);
            if(IsDisposed)return;
            var browser=view.CoreWebView2;
            browser.Settings.AreDefaultContextMenusEnabled=false;
            browser.Settings.AreDevToolsEnabled=false;
            browser.Settings.IsZoomControlEnabled=false;
            browser.NewWindowRequested+=(_,e)=>e.Handled=true;
            browser.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            bool first=true;
            browser.NavigationStarting+=(_,e)=>{e.Cancel=!first;first=false;};
            home=new SmartHome(this,json=>{if(!IsDisposed)browser.PostWebMessageAsJson(json);},true);
            browser.WebMessageReceived+=(_,e)=>{
                if(e.Source!="about:blank"&&!e.Source.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase))return;
                string key=e.TryGetWebMessageAsString();
                if(key=="ready"){home.Activate(true);tick.Start();return;}
                if(WindowState==FormWindowState.Minimized)return;
                if(key is "iot:map-link" or "iot:skydive" or "iot:voice-panel" or "iot:house" or "iot:history" or "iot:curtains"
                   or "iot:google-routines" or "iot:watch" or "iot:remote" or "iot:water-open" or "iot:water-controls"
                   or "iot:play" or "iot:quieter" or "iot:mute" or "iot:louder" or "iot:youtube" or "iot:netflix" or "iot:ytmusic")
                    home.Message(key);
            };
            browser.NavigateToString("""
                <!doctype html><html lang="ko"><meta charset="utf-8">
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
                <style>body{margin:0;background:#0b1420;color:#adbfd4;font:18px 'Malgun Gothic'}main{height:100vh;display:grid;place-items:center}</style>
                <main>우리 집 도면을 불러오고 있어요.</main>
                """+Surface()+"""
                <script>
                const main=document.querySelector('main'),post=s=>chrome.webview.postMessage(s);
                let board;
                chrome.webview.addEventListener('message',({data})=>{
                  if(data.type==='notice'){board?.notice(data.notice);return}
                  if(data.type!=='iot')return;
                  if(!board&&!data.plan){main.textContent='제논엣지에 저장된 우리 집 도면을 확인하세요.';return}
                  if(!board)board=createRoomDeck(main,post,data.plan,true);
                  board.update(data);
                });
                post('ready');
                </script></html>
                """);
        }catch(Exception e)when(e is InvalidOperationException or IOException or System.Runtime.InteropServices.COMException){
            if(!IsDisposed){Text="우리 집 · WebView2를 확인하세요";Close();}
        }
    }
}
