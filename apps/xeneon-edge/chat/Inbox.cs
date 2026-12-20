using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace EdgeChat;
record Notice(string app, string handle, DateTimeOffset when,string title,string body);
sealed class Inbox
{
    public const int Limit=20;
    DateTimeOffset dismissedThrough=DateTimeOffset.MinValue;
    public static string Permission()
    {
        try{return UserNotificationListener.Current.GetAccessStatus().ToString();}
        catch{return "Unavailable";}
    }
    public static async Task<bool> Ask()
    {
        try{return (await UserNotificationListener.Current.RequestAccessAsync())==UserNotificationListenerAccessStatus.Allowed;}
        catch{return false;}
    }
    public static string Clean(string? text,int limit)
    {
        var value=string.Join(" ",(text??"").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(value.Length<=limit)return value;
        return value[..(char.IsHighSurrogate(value[limit-1])?limit-1:limit)]+"…";
    }
    public static Notice Make(string app,string handle, DateTimeOffset when,bool show, Func<(string?,string?)> preview)
    {
        if(!show)return new(app,handle,when,"","");
        try{
            var (title,body)=preview();
            return new(app,handle,when,Clean(title,55),Clean(body,135));
        }catch{return new(app,handle,when,"","");}
    }
    public void Dismiss(DateTimeOffset now)=>dismissedThrough=now;
    public string Source {get;private set;}="Off";
    public static IEnumerable<T> Recent<T>(IEnumerable<T> rows,Func<T,DateTimeOffset> time,DateTimeOffset now,DateTimeOffset cutoff)
        =>rows.Where(row=>time(row)>cutoff && time(row)>=now.AddHours(-24) && time(row)<=now)
            .OrderByDescending(time).Take(Limit);

    public async Task<List<Notice>> Read(bool enabled,bool show)
    {
        var notices=new List<Notice>();
        if(!enabled){Source="Off";return notices;}
        Source=Permission();
        if(Source!="Allowed")return notices;
        try{
            var listener=UserNotificationListener.Current;
            var rows=await listener.GetNotificationsAsync(NotificationKinds.Toast);
            var matching=new List<(string App,UserNotification Row,DateTimeOffset Time)>();
            foreach(var r in rows){
                try{
                    var info=r.AppInfo;
                    var app=Services.Identify(info?.AppUserModelId,info?.DisplayInfo?.DisplayName);
                    if(app!=null)matching.Add((app.Id,r,r.CreationTime));
                }catch{}
            }
            // Apply the time window and limit before looking up any preview.
            foreach(var (id,r,stamp) in Recent(matching,x=>x.Time,DateTimeOffset.Now,dismissedThrough)){
                try{
                    notices.Add(Make(id,id+"-"+r.Id+"-"+stamp.UtcTicks,stamp,show,()=>{
                        var text=r.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements();
                        return (text?.FirstOrDefault()?.Text,text?.Count>1?text[1]?.Text:null);
                    }));
                }catch{}
            }
        }catch{Source="Unavailable";}
        return notices;
    }
}
