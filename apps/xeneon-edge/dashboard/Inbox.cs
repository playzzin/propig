using System.Diagnostics;

namespace XeneonDashboard;

// Keep mail state in memory. The status file receives only a state code.
sealed partial class Briefing
{
    internal Func<string,string,CancellationToken,Task<MailSnapshot>>? ReadMail {get;init;}
    internal Action<string> OpenMailbox {get;init;}=url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    MailSnapshot? inbox;
    CancellationTokenSource? mailRequest;
    DateTimeOffset nextMail,manualMail;
    string mailState="waiting";
    string? MailAccount=>signedIn && TaskState!="account" ? todo.account : null;
    string MailState=>MailAccount==null?"setup":mailState;
    object MailView()
    {
        var snapshot=inbox?.account==MailAccount?inbox:null;
        return new {state=MailState,count=snapshot?.count,markers=snapshot?.markers,updated=snapshot?.updated};
    }
    void PauseMail()
    {
        mailRequest?.Cancel();
        if(mailRequest!=null)nextMail=default;
    }
    public void MailMessage(string message)
    {
        if(!enabled||disposed)return;
        if(message=="mail:refresh"){
            if(DateTimeOffset.UtcNow>=manualMail)RefreshMail(true);
            else Feedback("잠시 후 다시 확인해 주세요.");
            return;
        }
        // The widget can choose an inbox, never a URL, account or message.
        var url=message switch {
            "mail:web:g"=>"https://mail.google.com/mail/#inbox",
            "mail:web:n"=>"https://mail.naver.com/",
            _=>null
        };
        if(url==null)return;
        try{OpenMailbox(url);}
        catch(Exception error) when(error is System.ComponentModel.Win32Exception or InvalidOperationException){
            Feedback("기본 브라우저에서 메일을 열 수 없어요.");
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
