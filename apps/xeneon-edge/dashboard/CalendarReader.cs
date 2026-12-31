using System.Text.Json;

namespace XeneonDashboard;

// Used only until Google is linked directly. Reads events through the configured Google Calendar connector.
internal static class CalendarReader
{
    static string? Value(JsonElement obj,string name)=>obj.TryGetProperty(name,out var x)&&x.ValueKind==JsonValueKind.String?x.GetString():null;
    public static Task<JsonElement> Read(string folder,CancellationToken stop) =>
        ReadOnlyConnector.Run(folder,"calendar",stop,async (request,token)=>{
            var range=CalendarFile.Range();
            var events=new List<CalendarEvent>();
            var ids=new HashSet<string>();
            foreach(string cal in new[]{"primary",CalendarFile.Korea}){
                bool holiday=cal==CalendarFile.Korea;
                string? cursor=null;
                var visited=new HashSet<string>();
                do{
                    var args=new Dictionary<string,object>{
                        ["calendar_id"]=cal,["timezone_str"]="Asia/Seoul",["max_results"]=250,
                        ["time_min"]=range.start+"T00:00:00+09:00",["time_max"]=range.end+"T00:00:00+09:00"};
                    if(cursor!=null)args["next_page_token"]=cursor;
                    var list=await request("google_calendar.search_events",args);
                    foreach(var item in list.GetProperty("events").EnumerateArray()){
                        if(Value(item,"status")=="cancelled"||Value(item,"my_response_status")=="declined")continue;
                        string? start=Value(item,"start_date")??Value(item,"start");
                        string? end=Value(item,"end_date")??Value(item,"end");
                        if(string.IsNullOrWhiteSpace(start)||string.IsNullOrWhiteSpace(end))continue;
                        string title=(Value(item,"summary")??Value(item,"display_title")??"일정").Trim();
                        if(title.Length==0)title="제목 없는 일정";
                        if(title.Length>220)title=title[..219]+"…";
                        var key=CalendarFile.Occurrence(Value(item,"id")??title,start,holiday);
                        if(ids.Add(key))events.Add(new(key,title,start,end,holiday));
                    }
                    cursor=Value(list,"next_page_token");
                    if(string.IsNullOrWhiteSpace(cursor))cursor=null;
                    if(cursor!=null&&(!visited.Add(cursor)||visited.Count>50))throw new InvalidDataException();
                }while(cursor!=null);
            }
            return await CalendarFile.Write(folder,range,events,token);
        });
}
