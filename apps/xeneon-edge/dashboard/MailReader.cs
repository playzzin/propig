using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

internal sealed record MailSnapshot(string account,int count,string[] markers,DateTimeOffset updated);

internal static class MailReader
{
    internal sealed class AccountMismatch : Exception {}
    public static Task<MailSnapshot> Read(string folder,string account,CancellationToken stop) =>
        ReadOnlyConnector.Run(folder,"mail",stop,(request,_)=>Fetch(request,account));

    static string Text(JsonElement data,string key) =>
        data.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";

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

        // A delivery and a read can cancel out in the count. Compare only anonymous
        // markers for the newest unread items. Never request headers or content.
        string[] markers=[];
        if(count>0){
            var result=await request("gmail.search_email_ids",new{query="in:inbox is:unread",max_results=8});
            markers=result.GetProperty("message_ids").EnumerateArray().Take(8)
                .Select(id=>id.GetString()).OfType<string>()
                .Where(id=>id.Length is >=8 and <=32&&id.All(char.IsAsciiHexDigit))
                .Select(id=>Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(id)),0,12))
                .ToArray();
        }
        return new(account,count,markers,DateTimeOffset.Now);
    }
}
