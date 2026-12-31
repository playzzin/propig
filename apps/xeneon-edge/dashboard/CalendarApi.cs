using System.Globalization;
using System.Text.Json;
namespace XeneonDashboard;

// Direct access to the signed-in user's primary calendar. Korean holidays are read only.
internal sealed class CalendarApi(GoogleHttp http)
{
    const string Root="https://www.googleapis.com/calendar/v3/calendars/";
    const string Zone="Asia/Seoul";
    static string Url(string calendar)=>Root+GoogleHttp.Enc(calendar)+"/events";
    static string? When(JsonElement row,string side)=>
        row.TryGetProperty(side,out var x)?GoogleHttp.Text(x,"dateTime")??GoogleHttp.Text(x,"date"):null;
    static bool Flag(JsonElement row,string parent,string name)=>
        row.TryGetProperty(parent,out var x)&&x.ValueKind==JsonValueKind.Object&&x.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.True;

    static CalendarEvent? Parse(JsonElement row,bool holiday)
    {
        if(GoogleHttp.Text(row,"status")=="cancelled"||GoogleHttp.Text(row,"eventType")=="workingLocation")return null;
        string? start=When(row,"start"),end=When(row,"end"),id=GoogleHttp.Text(row,"id");
        if(string.IsNullOrWhiteSpace(start)||string.IsNullOrWhiteSpace(end)||string.IsNullOrWhiteSpace(id))return null;
        bool guests=false;
        if(row.TryGetProperty("attendees",out var people)&&people.ValueKind==JsonValueKind.Array)
            foreach(var person in people.EnumerateArray()){
                guests=true;
                if(person.TryGetProperty("self",out var self)&&self.ValueKind==JsonValueKind.True&&GoogleHttp.Text(person,"responseStatus")=="declined")return null;
            }
        var title=(GoogleHttp.Text(row,"summary")??"").Trim();
        // Meetings, series, all-day and special events stay read only on the display.
        bool edit=!holiday&&!guests&&start.Length>10&&title.Length is >0 and <=180&&!title.Any(char.IsControl)&&
            GoogleHttp.Text(row,"recurringEventId")==null&&(GoogleHttp.Text(row,"eventType")??"default")=="default"&&Flag(row,"organizer","self");
        if(title.Length==0)title="제목 없는 일정";
        if(title.Length>220)title=title[..219]+"…";
        return new(CalendarFile.Occurrence(id,start,holiday),title,start,end,holiday,edit?id:null,edit);
    }
    public async Task<JsonElement> Read(string folder,JsonElement? previous,CancellationToken soft)
    {
        var range=CalendarFile.Range();
        var found=new Dictionary<string,CalendarEvent>();
        async Task Load(string calendar,bool holiday)=>await http.Pages(Url(calendar)+"?singleEvents=true&maxResults=2500&timeZone="+GoogleHttp.Enc(Zone)+
            "&timeMin="+GoogleHttp.Enc(range.start+"T00:00:00+09:00")+"&timeMax="+GoogleHttp.Enc(range.end+"T00:00:00+09:00")+
            "&fields="+GoogleHttp.Enc("nextPageToken,items(id,status,summary,start,end,recurringEventId,eventType,organizer(self),attendees(self,responseStatus))"),
            row=>{if(Parse(row,holiday) is {} item)found.TryAdd(item.key,item);},soft);
        await Load("primary",false);
        try{await Load(CalendarFile.Korea,true);}
        catch(TaskLinkIssue e)when(e.Code is "gone" or "rejected"){
            foreach(var old in CalendarFile.Events(previous).Where(x=>x.holiday))found.TryAdd(old.key,old);
        }
        return await CalendarFile.Write(folder,range,found.Values,soft);
    }
    static object Moment(DateTime time)=>new{dateTime=time.ToString("yyyy-MM-ddTHH:mm:ss",CultureInfo.InvariantCulture),timeZone=Zone};
    // The display's own id becomes the Google id, so sending the same event twice cannot duplicate it.
    public async Task Put(string id,string title,DateTime start,CancellationToken soft)
    {
        try{await http.Call(HttpMethod.Post,Url("primary")+"?fields=id",new{id,summary=title,start=Moment(start),end=Moment(start.AddHours(1))},soft);}
        catch(TaskLinkIssue e)when(e.Code=="exists"){
            try{await Change(id,title,start,start.AddHours(1),soft);}
            catch(TaskLinkIssue x)when(x.Code is "gone" or "rejected"){} // Already removed in Google.
        }
    }
    public Task Change(string id,string title,DateTime start,DateTime end,CancellationToken soft)=>
        http.Call(HttpMethod.Patch,Url("primary")+"/"+GoogleHttp.Enc(id)+"?fields=id",new{summary=title,start=Moment(start),end=Moment(end)},soft);
    public async Task Delete(string id,CancellationToken soft)
    {
        try{await http.Call(HttpMethod.Delete,Url("primary")+"/"+GoogleHttp.Enc(id),null,soft);}
        catch(TaskLinkIssue e)when(e.Code=="gone"){}
    }
}
