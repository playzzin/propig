using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;

namespace XeneonDashboard;

sealed partial class NaverFeed
{
    readonly MailMedia media=new();
    Card? withFiles;
    int filesVersion;
    bool fileError;
    sealed record LetterFile(string name,string url,bool inline,MailPlacement[]? places=null);
    public void Media(string message)=>media.Handle(message,"n",post);
    public void ClearFiles(){filesVersion++;withFiles=null;fileError=false;}
    public async void FindFiles(){
        if(disposed||WaitingForLogin)return;
        int version=++filesVersion,current=generation;
        bool Live()=>!disposed&&version==filesVersion&&current==generation&&owner.Visible;
        withFiles=null;fileError=false;Publish();
        for(int i=0;busy&&i<240&&Live();i++)await Task.Delay(100);
        if(!Live())return;
        if(busy){fileError=true;Publish();return;}
        busy=true;Publish();
        try{
            var core=await FreshReader();
            if(!Live())return;
            var list=await Read(core,"mail",current);
            if(!Live())return;
            if(IsLogin(core.Source)){SignedOut();return;}
            if(list!=null){
                var card=await AttachmentList(core,Live);
                if(Live())withFiles=card;
            }
        }catch(Exception){/* The normal inbox remains usable. */}
        finally{
            if(!disposed){
                if(Live())fileError=withFiles==null;
                if(reader!=null)reader.Visible=false;
                busy=false;Publish();
                if(state=="waiting")Poll();else DrainMonth();
            }
        }
    }
    static async Task<Card?> AttachmentList(CoreWebView2 core,Func<bool> live){
        async Task<string> Step(string stage){
            if(!live()||!NaverPane.Allowed(core.Source)||new Uri(core.Source).IdnHost!="mail.naver.com")return "null";
            var js="("+Reader.Value+")('mail',null,{stage:'"+stage+"'})";
            return await core.ExecuteScriptAsync(js).WaitAsync(TimeSpan.FromSeconds(5));
        }
        if(await Step("filter")!="true")return null;
        for(int i=0;i<20&&live();i++){
            await Task.Delay(i==0?620:300);
            var raw=await Step("filtered");
            if(raw=="null"||raw.Length>96000)continue;
            var data=JsonSerializer.Deserialize<Card>(raw);
            if(data?.items is {Length:<=15})return data;
        }
        return null;
    }
    static bool Official(Uri uri)=>MailMedia.Https(uri)&&(uri.IdnHost=="download.mail.naver.com"||
        uri.IdnHost=="mail.naver.com"&&uri.AbsolutePath.TrimEnd('/') is "/read/image/original" or "/read/image/thumbnail");
    MailFile[] Describe(LetterFile[]? files){
        var items=new List<MailFile>();
        foreach(var it in (files??[]).Take(80)){
            if(string.IsNullOrWhiteSpace(it.url)||string.IsNullOrWhiteSpace(it.name))continue;
            if(it.url.Length<16000&&Uri.TryCreate(it.url,UriKind.Absolute,out var uri)&&
               Official(uri)){
                items.Add(new(it.name,it.inline,it.inline&&uri.IdnHost=="download.mail.naver.com",stop=>Attachment(uri,stop)){Places=it.places});
            }else if(it.inline&&MailMedia.Inline(it.url,it.name) is {} photo)items.Add(photo with{Places=it.places});
            else if(!it.inline)items.Add(new(it.name,false,false,null));
        }
        return items.ToArray();
    }

    // Only the selected official file link is allowed in this separate, hidden
    // control. Let WebView2 handle its signed-in profile. No cookies are exported.
    async Task<byte[]> Attachment(Uri uri,CancellationToken stop){
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.DataFolder,"NaverWebViewData"));
        stop.ThrowIfCancellationRequested();
        using var pane=new WebView2{Visible=false,Enabled=false,TabStop=false,AllowExternalDrop=false,Bounds=new Rectangle(-300,-300,1,1)};
        owner.Controls.Add(pane);
        await pane.EnsureCoreWebView2Async(env);
        stop.ThrowIfCancellationRequested();
        var core=pane.CoreWebView2;
        var done=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var folder=Directory.CreateTempSubdirectory("Xeneon-");
        string path=Path.Combine(folder.FullName,"attachment.bin");
        CoreWebView2DownloadOperation? transfer=null;
        bool Same(string address)=>Uri.TryCreate(address,UriKind.Absolute,out var target)&&target==uri&&
            Official(target);
        void Failure(Exception e)=>done.TrySetException(e);
        try{
            NaverPane.Restrict(core,e=>{
                var operation=e.DownloadOperation;
                e.Handled=true;
                if(transfer!=null||!Same(operation.Uri)||stop.IsCancellationRequested||operation.TotalBytesToReceive>MailMedia.Limit){
                    e.Cancel=true;Failure(operation.TotalBytesToReceive>MailMedia.Limit?new MailMedia.TooLarge():new InvalidDataException());return;
                }
                e.ResultFilePath=path;transfer=operation;
                operation.BytesReceivedChanged+=(_,_)=>{
                    if(operation.BytesReceived>MailMedia.Limit){Failure(new MailMedia.TooLarge());operation.Cancel();}
                };
                operation.StateChanged+=async (_,_)=>{
                    if(operation.State==CoreWebView2DownloadState.Interrupted){Failure(new IOException());return;}
                    if(operation.State!=CoreWebView2DownloadState.Completed||done.Task.IsCompleted)return;
                    try{
                        if(new FileInfo(path).Length>MailMedia.Limit)throw new MailMedia.TooLarge();
                        done.TrySetResult(await File.ReadAllBytesAsync(path,stop));
                    }catch(Exception ex){Failure(ex);}
                };
            });
            core.Settings.IsScriptEnabled=false;core.Settings.AreDefaultScriptDialogsEnabled=false;
            core.IsMuted=true;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.NavigationStarting+=(_,e)=>{if(!Same(e.Uri)){e.Cancel=true;Failure(new InvalidDataException());}};
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested+=(_,e)=>{
                if(!Same(e.Request.Uri))e.Response=env.CreateWebResourceResponse(null,403,"Blocked","");
            };
            core.WebResourceResponseReceived+=async (_,e)=>{
                if(!Same(e.Request.Uri)||e.Response.StatusCode!=200||transfer!=null)return;
                try{
                    if(e.Response.Headers.Contains("Content-Disposition")&&
                       e.Response.Headers.GetHeader("Content-Disposition").StartsWith("attachment",StringComparison.OrdinalIgnoreCase))return;
                    using var content=await e.Response.GetContentAsync();
                    if(content!=null&&!stop.IsCancellationRequested&&transfer==null)
                        done.TrySetResult(await MailMedia.Bytes(content,stop));
                }catch(Exception){/* A download may already be in progress. */}
            };
            core.Navigate(uri.AbsoluteUri);
            return await done.Task.WaitAsync(TimeSpan.FromSeconds(35),stop);
        }finally{
            try{if(transfer?.State==CoreWebView2DownloadState.InProgress)transfer.Cancel();}catch{}
            pane.Dispose();
            for(int i=0;i<8;i++){
                try{File.Delete(path);Directory.Delete(folder.FullName);break;}
                catch(IOException){await Task.Delay(90);}
                catch(UnauthorizedAccessException){await Task.Delay(90);}
            }
        }
    }
}
