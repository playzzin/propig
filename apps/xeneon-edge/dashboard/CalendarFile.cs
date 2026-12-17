using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace XeneonDashboard;

// id and edit are set only for events that can be changed from the display.
internal sealed record CalendarEvent(string key,string title,string start,string end,bool holiday,string? id=null,bool edit=false);

// The calendar cache shared by the direct Google link and the older connector.
internal static class CalendarFile
{
    public const string Korea="ko.south_korea#holiday@group.v.calendar.google.com";
    const int MaxBytes=1_048_576;
    static string Day(DateTime value)=>value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    public static (string start,string end) Range()
    {
        var today=TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Korea Standard Time").Date;
        var month=new DateTime(today.Year,today.Month,1);
        return (Day(month.AddMonths(-1)),Day(month.AddMonths(13)));
    }
    // Local reminders are attached to this key, so its recipe must not change.
    public static string Occurrence(string id,string start,bool holiday){
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes((holiday?"h:":"c:")+id+"|"+start));
        return Convert.ToHexString(digest)[..24];
    }
    public static async Task<JsonElement> Write(string folder,(string start,string end) range,IEnumerable<CalendarEvent> events,CancellationToken token)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(new{rangeStart=range.start,rangeEnd=range.end,events,retrieved=DateTimeOffset.Now});
        if(data.Length>MaxBytes)throw new InvalidDataException();
        var result=JsonSerializer.Deserialize<JsonElement>(data);
        string target=Path.Combine(folder,"calendar.json");
        await File.WriteAllBytesAsync(target+".new",data,token);
        token.ThrowIfCancellationRequested();
        File.Move(target+".new",target,true);
        return result;
    }
    public static List<CalendarEvent> Events(JsonElement? calendar)
    {
        try{
            return calendar?.GetProperty("events").Deserialize<List<CalendarEvent>>()??new();
        }catch{return new();}
    }
}
