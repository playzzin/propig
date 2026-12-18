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
        check(data.Contains("abcdef012")&&data.Contains("abcdef011")&&!data.Contains("javascript:broken")&&!data.Contains("abcdef099"),
            "only confirmed message IDs can open");
        check(!JsonSerializer.Serialize(data).Contains("NEVER SHOW"),"discard snippets");
        check(!calls.Contains("gmail.read_email"),"no body fetched during refresh");
        var html=new{mime_type="text/html",body=new{content="<head><style>secret</style></head><div>첫 줄<br>둘 &amp; 셋</div><img src='https://invalid'><script>unsafe()</script>"}};
        var plain=new{mime_type="text/plain",body=new{content="Original\r\ntext\u202e"}};
        var payload=new{mime_type="multipart/mixed",parts=new object[]{
            new{mime_type="multipart/alternative",parts=new object[]{html,plain}},
            new{mime_type="application/pdf",body=new{content="not text"}},
            new{mime_type="text/plain",filename="notes.txt",body=new{content="ignored"}},
            new{mime_type="text/plain",headers=new[]{new{name="Content-Disposition",value="attachment"}},body=new{content="ignored"}}
        }};
        string responseId="abcdef011";string[] labels=["INBOX","UNREAD"];
        Task<JsonElement> Letter(string tool,object args){
            if(tool=="gmail.get_profile")return Fake(tool,args);
            var request=JsonSerializer.SerializeToElement(args);
            check(tool=="gmail.read_email"&&request.GetProperty("message_id").GetString()=="abcdef011"&&
                request.GetProperty("format").GetString()=="full","request only selected message");
            calls.Add(tool);
            return Task.FromResult(JsonSerializer.SerializeToElement(new{id=responseId,label_ids=labels,payload}));
        }
        calls.Clear();
        try{await MailReader.FetchBody(Letter,"wrong","abcdef011");throw new Exception("accepted wrong profile");}
        catch(MailReader.AccountMismatch){check(calls.SequenceEqual(["gmail.get_profile"]),"account before body");}
        check(await MailReader.FetchBody(Letter,expected,"abcdef011")=="Original\ntext","prefer plain body and exclude attachments");
        check(MailReader.BodyText(JsonSerializer.SerializeToElement(new{mime_type="multipart/related",parts=new[]{html}}))=="첫 줄\n둘 & 셋","HTML to text without active elements");
        check(MailReader.BodyText(JsonSerializer.SerializeToElement(new{mime_type="image/png",body=new{content="abc"}}))=="","no text");
        async Task Reject(string id){
            try{await MailReader.FetchBody(Letter,expected,id);throw new Exception("unexpected body");}
            catch(InvalidDataException){check(true,"reject a changed or unlisted message");}
        }
        responseId="abcdef022";await Reject("abcdef011");
        responseId="abcdef011";labels=["TRASH"];await Reject("abcdef011");
        calls.Clear();await Reject("invalid:123");check(calls.Count==0,"no lookup for malformed ID");
        calls.Clear();count=0;
        data=await MailReader.Fetch(Fake,expected);
        check(data.count==0&&!data.unread.Any()&&calls.Count==3,"no extra search when inbox has no unread messages");
    }
}
