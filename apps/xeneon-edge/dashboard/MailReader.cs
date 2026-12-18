using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

internal sealed record MailHeader(string id,string sender,string subject,DateTimeOffset? sent,bool unread);
internal sealed record MailSnapshot(string address,int count,MailHeader[] recent,MailHeader[] unread,DateTimeOffset updated)
{
    internal bool Contains(string id)=>recent.Concat(unread).Any(row=>row.id==id);
}

internal static partial class MailReader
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

    static async Task<string> CheckProfile(ReadOnlyConnector.RequestTool request,string account)
    {
        var profile=await request("gmail.get_profile",new{});
        string address=Text(profile,"email").Trim();
        if(string.IsNullOrEmpty(address)||GoogleTasksLogin.IdentityHash(address)!=account)
            throw new AccountMismatch();
        return address;
    }

    internal static async Task<string> FetchBody(ReadOnlyConnector.RequestTool request,string account,string id)
        =>BodyText(await Payload(request,account,id));

    static async Task<JsonElement> Payload(ReadOnlyConnector.RequestTool request,string account,string id)
    {
        if(id.Length is <8 or >32||!id.All(char.IsAsciiHexDigit))throw new InvalidDataException();
        await CheckProfile(request,account);
        var response=await request("gmail.read_email",new{message_id=id,format="full"});
        RequireMessage(response,id);
        return response.GetProperty("payload");
    }
    static void RequireMessage(JsonElement response,string id)
    {
        if(Text(response,"id")!=id||!response.TryGetProperty("label_ids",out var labels)||
           !labels.EnumerateArray().Any(l=>l.GetString()=="INBOX"))throw new InvalidDataException();
    }

    // Never forward HTML, remote resources or MIME attachment bytes to the home screen.
    internal static string BodyText(JsonElement payload,Func<string,string>? picture=null)
    {
        const int max=400000;
        int left=max;
        string ReadPart(JsonElement part,int depth)
        {
            if(depth>15||left<=0||part.ValueKind!=JsonValueKind.Object||Text(part,"filename")!="")return "";
            if(part.TryGetProperty("headers",out var headers)&&headers.ValueKind==JsonValueKind.Array&&
               headers.EnumerateArray().Any(h=>Text(h,"name").Equals("Content-Disposition",StringComparison.OrdinalIgnoreCase)&&
                  Text(h,"value").TrimStart().StartsWith("attachment",StringComparison.OrdinalIgnoreCase)))return "";
            string kind=Text(part,"mime_type").Split(';')[0].Trim().ToLowerInvariant();
            if(kind.StartsWith("multipart/")&&part.TryGetProperty("parts",out var parts)&&parts.ValueKind==JsonValueKind.Array){
                bool alternate=kind=="multipart/alternative";
                IEnumerable<JsonElement> children=parts.EnumerateArray();
                if(alternate)children=children.OrderBy(p=>{
                    var type=Text(p,"mime_type").Split(';')[0].Trim().ToLowerInvariant();
                    return picture==null?(type=="text/plain"?0:1):(type is "text/html" or "multipart/related"?0:1);
                });
                var text=new StringBuilder();
                foreach(var child in children){
                    var section=ReadPart(child,depth+1);
                    if(string.IsNullOrWhiteSpace(section))continue;
                    if(alternate||kind=="multipart/related")return section;
                    if(text.Length>0)text.Append("\n\n");
                    text.Append(section);
                }
                return text.ToString();
            }
            if(kind is not ("text/plain" or "text/html")||!part.TryGetProperty("body",out var body)||body.ValueKind!=JsonValueKind.Object)return "";
            var raw=Text(body,"content");
            var value=(kind=="text/html"?HtmlText(raw,picture):raw).Trim();
            if(value.Length>left)value=value[..left];
            left-=value.Length;
            return value;
        }
        string content=ReadPart(payload,0).ReplaceLineEndings("\n");
        var output=new StringBuilder();
        foreach(var c in content.EnumerateRunes()){
            if(c.Value is '\n' or '\t'||!Rune.IsControl(c)&&c.Value is not (>=0x202a and <=0x202e or >=0x2066 and <=0x2069))
                output.Append(c);
        }
        if(left==0)output.Append("\n\n[긴 메일의 앞부분만 표시합니다.]");
        return output.ToString().Trim();
    }

    // HTML-only mail is converted to text without a browser or a network-capable parser.
    static string HtmlText(string html,Func<string,string>? picture)
    {
        var text=new StringBuilder();
        int pos=0;
        void Break(){if(text.Length>0&&text[^1]!='\n')text.Append('\n');}
        while(pos<html.Length){
            int start=html.IndexOf('<',pos);
            if(start==-1)start=html.Length;
            if(start>pos){
                foreach(char ch in System.Net.WebUtility.HtmlDecode(html[pos..start])){
                    if(!char.IsWhiteSpace(ch))text.Append(ch);
                    else if(text.Length>0&&text[^1] is not (' ' or '\n'))text.Append(' ');
                }
            }
            if(start==html.Length)break;
            if(html.AsSpan(start).StartsWith("<!--")){
                int end=html.IndexOf("-->",start+4,StringComparison.Ordinal);
                if(end<0)break;
                pos=end+3;continue;
            }
            int i=start+1;
            if(i<html.Length&&html[i]=='/')i++;
            int name=i;
            while(i<html.Length&&char.IsAsciiLetterOrDigit(html[i]))i++;
            if(i==name&&(i>=html.Length||html[i]!='!')){text.Append('<');pos=start+1;continue;}
            string tag=html[name..i].ToLowerInvariant();
            char quote='\0';
            for(;i<html.Length;i++){
                char ch=html[i];
                if(quote!='\0'){if(ch==quote)quote='\0';continue;}
                if(ch is '"' or '\'')quote=ch;
                if(ch=='>')break;
            }
            pos=i+1;
            if(tag=="img"&&picture!=null&&i<html.Length&&html[start+1]!='/')
                text.Append(picture(html[start..pos]));
            if(html[start+1]!='/'&&tag is "style" or "script" or "head" or "svg" or "template" or "noscript"){
                if(pos>=html.Length)break;
                int end=html.IndexOf("</"+tag,pos,StringComparison.OrdinalIgnoreCase);
                if(end<0)break;
                pos=end;continue;
            }
            if(tag is "br" or "div" or "p" or "tr" or "li" or "hr" or "section" or "blockquote" or "pre" or "h1" or "h2" or "h3" or "table")Break();
            if(tag is "td" or "th"&&text.Length>0&&text[^1] is not (' ' or '\n'))text.Append(' ');
        }
        return text.ToString();
    }

    public static async Task<MailSnapshot> Fetch(ReadOnlyConnector.RequestTool request,string account)
    {
        string address=await CheckProfile(request,account);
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
