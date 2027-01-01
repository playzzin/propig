using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

internal sealed record MailHeader(string id,string sender,string subject,DateTimeOffset? sent,bool unread);
internal sealed record MailSnapshot(string address,int count,MailHeader[] recent,MailHeader[] unread,DateTimeOffset updated)
{
    // Reconstruct the destination from a verified account and a currently displayed message ID.
    // Never navigate to a URL supplied in a message or by the WebView.
    public string? Link(string id)
    {
        if(!recent.Concat(unread).Any(row=>row.id==id))return null;
        return "https://mail.google.com/mail/u/?authuser="+Uri.EscapeDataString(address)+"#all/"+id;
    }
}

internal static class MailReader
{
    internal const int Limit=12;
    internal sealed class AccountMismatch : Exception {}
    public static Task<MailSnapshot> Read(string folder,string account,CancellationToken stop) =>
        ReadOnlyConnector.Run(folder,"mail",stop,(request,_)=>Fetch(request,account));

    static string Text(JsonElement data,string key) =>
        data.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";

    static string Clean(string raw,int max,string empty)
    {
        var result=new StringBuilder();
        foreach(var c in raw.EnumerateRunes()){
            if(result.Length>=max){result.Append('…');break;}
            if(Rune.IsControl(c)||Rune.IsWhiteSpace(c)){
                if(result.Length!=0&&result[^1]!=' ')result.Append(' ');
            }else if(c.Value is not (>=0x202a and <=0x202e or >=0x2066 and <=0x2069))result.Append(c);
        }
        string value=result.ToString().Trim();
        return value.Length==0?empty:value;
    }

    static MailHeader[] Headers(JsonElement result,bool onlyUnread)
    {
        var rows=new List<MailHeader>();
        foreach(var item in result.GetProperty("emails").EnumerateArray()){
            var id=Text(item,"id");
            if(id.Length is <8 or >32||!id.All(char.IsAsciiHexDigit))continue;
            bool unread=!item.GetProperty("is_read").GetBoolean();
            if(onlyUnread&&!unread)continue;
            string sender=Clean(Text(item,"from_"),180,"보낸 사람 없음");
            if(MailAddress.TryCreate(sender,out var parsed))
                sender=string.IsNullOrWhiteSpace(parsed.DisplayName)?parsed.Address:parsed.DisplayName;
            DateTimeOffset? sent=DateTimeOffset.TryParse(Text(item,"email_ts"),CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,out var time)?time:null;
            rows.Add(new(id,sender,Clean(Text(item,"subject"),300,"(제목 없음)"),sent,unread));
        }
        return rows.DistinctBy(x=>x.id).OrderByDescending(x=>x.sent).Take(Limit).ToArray();
    }

    public static async Task<MailSnapshot> Fetch(ReadOnlyConnector.RequestTool request,string account)
    {
        var profile=await request("gmail.get_profile",new{});
        string address=Text(profile,"email").Trim();
        if(string.IsNullOrEmpty(address)||GoogleTasksLogin.IdentityHash(address)!=account)
            throw new AccountMismatch();

        var labels=await request("gmail.list_labels",new{label_names=new[]{"INBOX"}});
        var inbox=labels.GetProperty("labels").EnumerateArray().Single(l=>Text(l,"id")=="INBOX");
        int count=inbox.GetProperty("messagesUnread").GetInt32();
        if(count<0)throw new InvalidDataException();
        var recent=Headers(await request("gmail.search_emails",new{query="in:inbox",max_results=Limit}),false);
        var unread=recent.Where(r=>r.unread).ToArray();
        // Unread messages can be older than the most recent page.
        if(unread.Length<Math.Min(count,Limit))
            unread=Headers(await request("gmail.search_emails",new{query="in:inbox is:unread",max_results=Limit}),true);
        return new(address,count,recent,unread,DateTimeOffset.Now);
    }
}
