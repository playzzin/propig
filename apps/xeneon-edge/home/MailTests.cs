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
                "gmail.search_emails"=>Pack(args).GetProperty("query").GetString() switch {
                    "in:inbox"=>Pack(new{emails=new object[]{
                        new{id="abcdef012",is_read=true,from_="테스트 <from@example.test>",subject="한 줄\r\n테스트",snippet="NEVER SHOW",email_ts="2026-01-04T09:00:00Z"},
                        new{id="javascript:broken",is_read=false,from_="unsafe",subject="ignored"}
                    }}),
                    "in:inbox is:unread"=>Pack(new{emails=new[]{new{id="abcdef011",is_read=false,from_="other@example.test",subject="",email_ts="2025-03-01T12:00:00Z"}}}),
                    _=>throw new Exception("unexpected search")
                },
                _=>throw new Exception("unexpected tool")
            };
            return Task.FromResult(result);
        }
        try{await MailReader.Fetch(Fake,"wrong");throw new Exception("account check missing");}
        catch(MailReader.AccountMismatch){check(calls.Count==1,"reject before labels or messages");}
        calls.Clear();
        var data=await MailReader.Fetch(Fake,expected);
        check(data.count==31&&data.recent.Length==1&&data.unread.Single().id=="abcdef011","exact inbox count and older unread");
        check(data.recent[0].sender=="테스트"&&data.recent[0].subject=="한 줄 테스트"&&data.unread[0].subject=="(제목 없음)","clean mail headers");
        check(data.Link("abcdef012")!.StartsWith("https://mail.google.com/mail/")&&data.Link("abcdef011")!.EndsWith("#all/abcdef011")&&
            data.Link("javascript:broken")==null&&data.Link("abcdef099")==null,"only confirmed message IDs can open");
        check(!JsonSerializer.Serialize(data).Contains("NEVER SHOW"),"discard snippets");
        calls.Clear();count=0;
        data=await MailReader.Fetch(Fake,expected);
        check(data.count==0&&!data.unread.Any()&&calls.Count==3,"no extra search when inbox has no unread messages");
    }
}
