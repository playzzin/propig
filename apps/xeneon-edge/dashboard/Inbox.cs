using System.Text.Json;

namespace XeneonDashboard;

// The home page owns this in-memory snapshot. The status file receives only a state code.
sealed partial class Briefing
{
    internal Func<string,string,CancellationToken,Task<MailSnapshot>>? ReadMail {get;init;}
    internal Func<string,string,string,CancellationToken,Task<string>>? ReadBody {get;init;}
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
            recent=showMail?snapshot?.recent:null,unread=showMail?snapshot?.unread:null
        };
    }
    void PauseMail()
    {
        showMail=false;
        letterRequest?.Cancel();
        mailRequest?.Cancel();
        if(mailRequest!=null)nextMail=default;
    }
    public void MailMessage(string message)
    {
        if(!enabled||disposed)return;
        if(message is "mail:hide" or "mail:cancel"){
            letterRequest?.Cancel();
            if(message=="mail:hide")showMail=false;
            return;
        }
        if(message=="mail:show"){
            showMail=true;Publish();RefreshMail();return;
        }
        if(!showMail)return;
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
    async void OpenLetter(string request,string id)
    {
        letterRequest?.Cancel();
        void Reply(string code,string? body=null){
            if(!disposed&&enabled&&showMail)send(JsonSerializer.Serialize(new{type="letter",provider="g",request,code,body}));
        }
        if(ReadBody==null||MailAccount is not {} account||CurrentInbox?.Contains(id)!=true){Reply("changed");return;}
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        letterRequest=pending;
        string code="unavailable";
        string? text=null;
        try{
            text=await ReadBody(dir,account,id,pending.Token);
            code=string.IsNullOrWhiteSpace(text)?"empty":"ok";
        }catch(Exception ex){
            code=ex switch{
                MailReader.AccountMismatch or UnauthorizedAccessException=>"account",
                InvalidDataException=>"changed",_=>"unavailable"
            };
        }finally{
            if(letterRequest==pending)letterRequest=null;
        }
        if(pending.IsCancellationRequested||disposed||!enabled||!showMail)return;
        if(account!=MailAccount||CurrentInbox?.Contains(id)!=true){Reply("changed");return;}
        Reply(code,code=="ok"?text:null);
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
            if(!disposed&&enabled)Publish();
        }
    }
}
