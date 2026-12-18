using System.Text.Json;

namespace XeneonDashboard;

// The home page owns this in-memory snapshot. The status file receives only a state code.
sealed partial class Briefing
{
    internal Func<string,string,CancellationToken,Task<MailSnapshot>>? ReadMail {get;init;}
    internal Func<string,string,string,CancellationToken,Task<MailContent>>? ReadBody {get;init;}
    internal Func<string,string,CancellationToken,Task<MailHeader[]>>? ReadFiles {get;init;}
    readonly MailMedia media=new();
    MailHeader[]? fileHeaders;
    string? fileAccount;
    CancellationTokenSource? fileQuery;
    bool fileError,filesWhenReady;
    bool Listed(string id)=>CurrentInbox!=null&&(CurrentInbox.Contains(id)||
        (fileAccount==MailAccount&&fileHeaders?.Any(m=>m.id==id)==true));
    CancellationTokenSource? letterRequest;
    MailSnapshot? inbox;
    CancellationTokenSource? mailRequest;
    DateTimeOffset nextMail,manualMail;
    string mailState="waiting";
    bool showMail;
    string? MailAccount=>signedIn && TaskState!="account" ? todo.account : null;
    MailSnapshot? CurrentInbox=>inbox!=null && GoogleTasksLogin.IdentityHash(inbox.address)==MailAccount?inbox:null;
    string MailState=>MailAccount==null?"setup":mailState;
    object MailView()
    {
        var snapshot=CurrentInbox;
        return new {
            state=MailState,count=snapshot?.count,updated=snapshot?.updated,
            recent=showMail?snapshot?.recent:null,unread=showMail?snapshot?.unread:null,
            files=showMail&&snapshot!=null&&fileAccount==MailAccount?fileHeaders:null,fileError
        };
    }
    void PauseMail()
    {
        showMail=false;filesWhenReady=false;media.Close();fileQuery?.Cancel();fileHeaders=null;
        letterRequest?.Cancel();
        mailRequest?.Cancel();
        if(mailRequest!=null)nextMail=default;
    }
    public void MailMessage(string message)
    {
        if(!enabled||disposed)return;
        if(message is "mail:hide" or "mail:cancel"){
            letterRequest?.Cancel();
            media.Close();
            if(message=="mail:hide"){showMail=false;filesWhenReady=false;fileQuery?.Cancel();fileHeaders=null;}
            return;
        }
        if(message=="mail:show"){
            showMail=true;Publish();RefreshMail();return;
        }
        if(!showMail)return;
        if(message=="mail:files"){FindFiles();return;}
        if(message=="mail:cancel-file"||message.StartsWith("mail:file:g:",StringComparison.Ordinal)){
            if(CurrentInbox!=null)media.Handle(message,"g",data=>{if(enabled&&!disposed&&showMail&&CurrentInbox!=null)send(JsonSerializer.Serialize(data));});
            return;
        }
        if(message=="mail:refresh"){
            if(DateTimeOffset.UtcNow>=manualMail)RefreshMail(true);
            else Feedback("잠시 후 다시 확인해 주세요.");
            return;
        }
        if(!message.StartsWith("mail:body:g:",StringComparison.Ordinal)||message.Length>100)return;
        var parts=message.Split(':');
        if(parts.Length!=5||parts[3].Length is <1 or >40||!parts[3].All(char.IsAsciiLetterOrDigit))return;
        OpenLetter(parts[3],parts[4]);
    }
    async void FindFiles(){
        if(ReadFiles==null||fileQuery is {IsCancellationRequested:false})return;
        if(CurrentInbox==null||MailAccount is not {} account){
            filesWhenReady=true;
            if(mailRequest==null)RefreshMail();
            return;
        }
        filesWhenReady=false;
        using var query=fileQuery=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        fileAccount=account;fileError=false;fileHeaders=null;Publish();
        try{
            var rows=await ReadFiles(dir,account,query.Token);
            if(query==fileQuery&&!query.IsCancellationRequested&&MailAccount==account)fileHeaders=rows;
        }catch{if(query==fileQuery)fileError=true;}
        finally{
            if(query==fileQuery){fileQuery=null;if(!disposed&&enabled&&showMail)Publish();}
        }
    }
    async void OpenLetter(string request,string id)
    {
        letterRequest?.Cancel();
        media.Close();
        void Reply(string code,MailContent? content=null){
            if(!disposed&&enabled&&showMail)send(JsonSerializer.Serialize(new{
                type="letter",provider="g",request,code,body=content?.Body,
                files=content==null?null:media.Open(request,content.Files)
            }));
        }
        if(ReadBody==null||MailAccount is not {} account||!Listed(id)){Reply("changed");return;}
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        letterRequest=pending;
        string code="unavailable";
        MailContent? content=null;
        try{
            content=await ReadBody(dir,account,id,pending.Token);
            code=string.IsNullOrWhiteSpace(content.Body)&&content.Files.Length==0?"empty":"ok";
        }catch(Exception ex){
            code=ex switch{
                MailReader.AccountMismatch or UnauthorizedAccessException=>"account",
                InvalidDataException=>"changed",_=>"unavailable"
            };
        }finally{
            if(letterRequest==pending)letterRequest=null;
        }
        if(pending.IsCancellationRequested||disposed||!enabled||!showMail)return;
        if(account!=MailAccount||!Listed(id)){Reply("changed");return;}
        Reply(code,code=="ok"?content:null);
    }

    async void RefreshMail(bool manual=false)
    {
        if(!enabled||disposed||ReadMail==null||mailRequest!=null)return;
        if(MailAccount is not {} account){inbox=null;nextMail=default;return;}
        if(!manual && DateTimeOffset.UtcNow<nextMail)return;
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        mailRequest=pending;
        mailState="loading";Publish();
        try{
            var result=await ReadMail(dir,account,pending.Token);
            if(pending.IsCancellationRequested||account!=MailAccount)return;
            inbox=result;
            mailState="ready";
        }catch(Exception error){
            if(pending.IsCancellationRequested)return;
            media.Close();fileHeaders=null;
            // Don't keep another account's headers visible after sign-out, revocation or a failed check.
            inbox=null;
            mailState=error switch {
                MailReader.AccountMismatch=>"account",
                UnauthorizedAccessException or FileNotFoundException=>"link",
                _=>"offline"
            };
        }finally{
            mailRequest=null;
            if(pending.IsCancellationRequested||account!=MailAccount){
                mailState="waiting";inbox=null;nextMail=default;
            }else{
                nextMail=DateTimeOffset.UtcNow.AddMinutes(inbox==null?1:5);
                if(manual)manualMail=DateTimeOffset.UtcNow.AddSeconds(10);
            }
            if(!disposed&&enabled){
                Publish();
                if(filesWhenReady&&showMail&&CurrentInbox!=null)FindFiles();
            }
        }
    }
}
