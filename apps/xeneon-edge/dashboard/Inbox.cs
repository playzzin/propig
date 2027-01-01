using System.Diagnostics;

namespace XeneonDashboard;

// The home page owns this in-memory snapshot. The status file receives only a state code.
sealed partial class Briefing
{
    internal Func<string,string,CancellationToken,Task<MailSnapshot>>? ReadMail {get;init;}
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
        mailRequest?.Cancel();
        if(mailRequest!=null)nextMail=default;
    }
    public void MailMessage(string message)
    {
        if(!enabled||disposed)return;
        if(message=="mail:hide"){showMail=false;return;}
        if(message=="mail:show"){
            showMail=true;Publish();RefreshMail();return;
        }
        if(!showMail)return;
        if(message=="mail:refresh"){
            if(DateTimeOffset.UtcNow>=manualMail)RefreshMail(true);
            else Feedback("잠시 후 다시 확인해 주세요.");
            return;
        }
        if(message.StartsWith("mail:open:",StringComparison.Ordinal)&&message.Length<=42){
            if(CurrentInbox?.Link(message[10..]) is not {} url){Feedback("받은 메일 목록을 다시 확인해 주세요.");return;}
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{Feedback("브라우저에서 Gmail을 열지 못했어요.");}
        }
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
