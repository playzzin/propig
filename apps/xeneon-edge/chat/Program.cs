using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace EdgeChat;
static class Program
{
    public static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string Data=Path.Combine(Local,"XeneonChat");
    public static string Document(string name)
    {
        using var s=typeof(Program).Assembly.GetManifestResourceStream("EdgeChat."+name)!;
        using var r=new StreamReader(s);
        return r.ReadToEnd();
    }
    public static void Status(string name,object value)
    {
        try {
            var path=Path.Combine(Data,name+".json");
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(value));
            File.Move(path+".tmp",path,true);
        } catch(IOException){} catch(UnauthorizedAccessException){}
    }

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(Data);
        if(args.Length==1 && args[0]=="--probe"){
            var page=new Page();
            page.Locate();
            var visible=page.ShouldShow();
            Status("probe",new{monitor=!page.Edge.IsEmpty,page.Current,page.HostPresent,visible,
                web=CoreWebView2Environment.GetAvailableBrowserVersionString()!=null,access=Inbox.Permission()});
            return 0;
        }
        if(args.Length==1 && args[0]=="--test")return Tests.Run();
        if(args.Length!=0)return 2;
        using var token=new Mutex(true,@"Local\Playzzin.EdgeChat.Board",out var first);
        if(!first)return 0;
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException+=(_,_)=>{Status("status",new{error="ui"});Application.Exit();};
        using var shell=new Shell();
        shell.Start();
        Application.Run();
        return 0;
    }
}
