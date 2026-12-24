// Local test host only. Never include this in a release. The only permitted
// document is a temporary fixture. No existing host process is contacted.
using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
sealed class Fixture : Form {
    WebView2 view;
    string target;
    string service;
    int loads, denied;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
    }
    public Fixture(int port) {
        target = new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"html_widgets\com\playzzin\edgemusic\index.html")).AbsoluteUri;
        service = "http://127.0.0.1:"+port+"/";
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = new Rectangle(SystemInformation.VirtualScreen.Left - 3000, SystemInformation.VirtualScreen.Top, 2536, 696);
        Shown += async delegate {
            try { await Run(); }
            catch(Exception ex) { Console.WriteLine("ERROR "+ex.GetType().Name+" "+ex.Message); Environment.ExitCode=2; }
            finally { Close(); }
        };
    }
    async Task Start() {
        if (view!=null) { Controls.Remove(view); view.Dispose(); }
        view = new WebView2 { Dock=DockStyle.Fill };
        Controls.Add(view);
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"isolated-profile"));
        await view.EnsureCoreWebView2Async(env);
        var web = view.CoreWebView2;
        web.NavigationStarting += (s,e) => {
            if(e.Uri!=target) {e.Cancel=true;denied++;} else loads++;
        };
        web.NewWindowRequested += (s,e) => { e.Handled=true;denied++; };
        web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += (s,e) => {
            var uri = e.Request.Uri;
            if(!uri.StartsWith(service,StringComparison.Ordinal) &&
               !uri.StartsWith(target.Substring(0,target.LastIndexOf('/')+1),StringComparison.Ordinal) &&
               !uri.StartsWith("data:") && !uri.StartsWith("about:")){
                e.Response=env.CreateWebResourceResponse(null,403,"Denied","");denied++;
            }
        };
        web.Navigate(target);
    }
    async Task Tap(string selector) {
        var json = await view.CoreWebView2.ExecuteScriptAsync(
            "(function(){const el=document.querySelector('"+selector+"'); if(!el||el.disabled)return null;"+
            "el.scrollIntoView({block:'center'});const b=el.getBoundingClientRect();return b.width&&b.height?{x:b.left+b.width/2,y:b.top+b.height/2}:null;})()");
        if(json=="null")throw new Exception("no input target");
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent","{\"type\":\"touchStart\",\"touchPoints\":["+json+"]}");
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent","{\"type\":\"touchEnd\",\"touchPoints\":[]}");
    }
    async Task Run() {
        await Start();
        Console.WriteLine("READY "+view.CoreWebView2.Environment.BrowserVersionString);
        for(;;) {
            var command=await Task.Run(()=>Console.ReadLine());
            if(command==null || command=="close")return;
            switch(command) {
                case "hide": view.Visible=false; break;
                case "suspend":
                    if(view.Visible || !await view.CoreWebView2.TrySuspendAsync())throw new Exception("not suspended");
                    break;
                case "resume":
                    view.CoreWebView2.Resume();
                    view.Visible=true;
                    break;
                case "show": view.Visible=true; break;
                case "restart": await Start(); break;
                case "list": await Tap("#list");break;
                case "select": await Tap("#items button");break;
                case "status": await Tap("#source");break;
                case "dismiss": await Tap("#dismiss");break;
                case "sample":
                    var js=@"(()=>{const q=s=>document.querySelector(s);return {
                      hidden:document.hidden, host:!!window.chrome?.webview,
                      title:q('#song')?.textContent, pos:q('#position')?.textContent,
                      inactive:document.body?.inert, status:q('#status')?.hidden,
                      queue:q('#player')?.dataset.panel, track:q('#items button')?.textContent,
                      ready:q('#items button')?.getAttribute('aria-busy'), heading:q('#shelfBody')?.textContent,
                      mode:q('#player')?.dataset.size, test:window.fixtureRevision
                    }})()";
                    Console.WriteLine("SAMPLE "+loads+" "+denied+" "+await view.CoreWebView2.ExecuteScriptAsync(js));
                    continue;
                default: throw new InvalidOperationException();
            }
            Console.WriteLine("OK");
        }
    }
    [STAThread]
    static void Main(string[] args) {
        Console.OutputEncoding=new UTF8Encoding(false);
        Application.EnableVisualStyles();
        Application.Run(new Fixture(int.Parse(args[0])));
    }
}
