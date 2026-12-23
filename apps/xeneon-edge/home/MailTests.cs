using System.Text.Json;
using XeneonDashboard;

internal static class MailTests
{
    // Only synthetic connector responses. No live mailbox or browser is used here.
    internal static async Task Run(Action<bool,string> check)
    {
        string expected=GoogleTasksLogin.IdentityHash("person@example.test");
        var calls=new List<string>();
        int count=31;
        Task<JsonElement> Fake(string tool,object args)
        {
            calls.Add(tool);
            JsonElement Pack(object o)=>JsonSerializer.SerializeToElement(o);
            var result=tool switch {
                "gmail.get_profile"=>Pack(new{email="Person@example.test"}),
                "gmail.list_labels"=>Pack(new{labels=new[]{new{id="UNREAD",messagesUnread=55},new{id="INBOX",messagesUnread=count}}}),
                "gmail.search_email_ids" when Pack(args).GetProperty("query").GetString()=="in:inbox is:unread"
                    &&Pack(args).GetProperty("max_results").GetInt32()==8=>
                    Pack(new{message_ids=new[]{"abcdef012","abcdef011","javascript:broken"}}),
                _=>throw new Exception("unexpected tool")
            };
            return Task.FromResult(result);
        }
        try{await MailReader.Fetch(Fake,"wrong");throw new Exception("account check missing");}
        catch(MailReader.AccountMismatch){check(calls.Count==1,"reject before labels or messages");}
        calls.Clear();
        var data=await MailReader.Fetch(Fake,expected);
        check(data.count==31&&data.markers.Length==2&&data.markers[0]!=data.markers[1],"unread count with distinct markers");
        check(calls.SequenceEqual(new[]{"gmail.get_profile","gmail.list_labels","gmail.search_email_ids"}),"no headers or content requests");
        check(!JsonSerializer.Serialize(data).Contains("abcdef01"),"do not expose message IDs");
        var repeat=await MailReader.Fetch(Fake,expected);
        check(data.markers.SequenceEqual(repeat.markers),"stable comparison across refreshes");
        calls.Clear();count=0;
        data=await MailReader.Fetch(Fake,expected);
        check(data.count==0&&data.markers.Length==0&&calls.Count==2,"skip ID search on an empty inbox");
    }
}
