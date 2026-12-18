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
        int loads=0;
        var content=MailReader.Collect(JsonSerializer.SerializeToElement(new{mime_type="multipart/related",parts=new object[]{
            new{mime_type="text/html",body=new{content="<img src='cid:logo'><img src='https://cdn.example.org/banner'><img width=1 src='https://cdn.example.org/pixel'><img src='file:///private'>"}},
            new{mime_type="image/png",headers=new[]{new{name="Content-ID",value="<logo>"}},body=new{base64_url_content="YWJj"}},
            new{mime_type="application/pdf",filename="첨부.pdf",body=new{attachment_id="private"}},
            new{mime_type="application/octet-stream",filename="실행.exe",body=new{attachment_id="never"}}
        }}),(route,kind,token)=>{loads++;return Task.FromResult<byte[]>([1]);});
        check(content.Body==""&&content.Files.Length==4&&loads==0,"image-only mail, discard tracking pixel and file URLs, no eager downloads");
        check(content.Files[0].Kind=="pdf"&&content.Files[1].Kind=="unsupported"&&content.Files[2].Inline&&
              content.Files[3].Remote&&content.Files[3].Inline,"attachment and inline classification");
        check(System.Text.Encoding.ASCII.GetString(await content.Files[2].Load!(default))=="abc","decode inline MIME image");
        const string htmlMessage="<div>첫째<img src='https://cdn.example.org/cover'>둘째<img src='cid:logo'>셋째<img src='https://cdn.example.org/cover'>끝</div>";
        var mixed=MailReader.Collect(JsonSerializer.SerializeToElement(new{mime_type="multipart/alternative",parts=new object[]{
            plain,new{mime_type="multipart/related",parts=new object[]{
                new{mime_type="text/html",body=new{content=htmlMessage}},
                new{mime_type="image/png",filename="mark.png",headers=new[]{new{name="Content-ID",value="<logo>"}},body=new{base64_url_content="YWJj"}}
            }}
        }}),(_,_,_)=>throw new Exception("no lookup during parsing"));
        check(mixed.Body=="첫째둘째셋째끝"&&mixed.Files.Length==2,"use the image-bearing HTML alternative without sending markup");
        check(mixed.Files[0].Places!.SequenceEqual([new MailPlacement(2,0),new MailPlacement(6,2)])&&
              mixed.Files[1].Places!.SequenceEqual([new MailPlacement(4,1)]),"ordered text positions and repeated source");
        check(mixed.Files[0].Remote&&!mixed.Files[1].Remote&&mixed.Files.All(f=>f.Inline),"inline CID and external images");
        var noCid=MailReader.Collect(JsonSerializer.SerializeToElement(new{
            mime_type="image/jpeg",filename="inline.jpg",headers=new[]{new{name="Content-Disposition",value="inline"}},
            body=new{base64_url_content="YWJj"}
        }),(_,_,_)=>throw new Exception("unexpected read"));
        check(noCid.Files.Single().Inline,"standalone inline MIME part without HTML");
        var media=new MailMedia();
        var info=JsonSerializer.Serialize(media.Open("req",content.Files));
        check(!info.Contains("private")&&!info.Contains("example.org")&&!info.Contains("YWJj"),"no signed URLs, IDs or bytes in metadata");
        media.Handle("mail:file:g:wrong:id:0:0","g",_=>throw new Exception("stale file"));
        media.Handle("mail:file:n:req:id:0:0","g",_=>throw new Exception("wrong account"));
        media.Handle("mail:file:g:req:id:8:0","g",_=>throw new Exception("invalid slot"));
        media.Close();media.Handle("mail:file:g:req:id:0:0","g",_=>throw new Exception("closed file"));
        check(loads==0,"reject mismatched and closed file requests");
        const string mime="Content-Type: multipart/mixed;\r\n boundary=\"box\"\r\n\r\n--box\r\nContent-Type: text/plain\r\n\r\nplain\r\n--box\r\nContent-Type: application/pdf\r\nContent-Transfer-Encoding: base64\r\n\r\nJVBERi0=\r\n--box--\r\n";
        check(MailReader.Extract(mime,[1],"application/pdf").AsSpan().SequenceEqual("%PDF-"u8),"decode selected MIME part");
        try{MailReader.Extract(mime,[0],"application/pdf");throw new Exception("MIME mismatch");}
        catch(InvalidDataException){check(true,"block mismatched attachment");}
        check(!MailMedia.Https(new Uri("http://example.invalid/"))&&MailMedia.Inline("http://example.invalid/","url")?.Remote==true,"upgrade external pictures to HTTPS only");
        check(MailMedia.Inline("https://127.0.0.1/","url")==null&&
            MailMedia.Inline("https://user@example.org/x","url")==null&&MailMedia.Inline("https://internal.local/path","url")==null,"reject local and credentialed URLs");
        check(new[]{"127.0.0.1","10.1.2.3","172.16.1.1","192.168.1.1","169.254.169.254","::1"}.All(ip=>!MailMedia.Public(System.Net.IPAddress.Parse(ip))),"prevent local image fetches");
        var note=await MailMedia.Render(new("표.csv",false,false,null),System.Text.Encoding.UTF8.GetBytes("가,나\n1,2"),0,default);
        check(note.text=="가,나\n1,2"&&note.image==null,"text file preview");
        using var doc=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(doc,System.IO.Compression.ZipArchiveMode.Create,true)){
            using var writer=new StreamWriter(zip.CreateEntry("word/document.xml").Open());
            writer.Write("<body><p><t>안녕하세요.</t></p></body>");
        }
        check(MailMedia.DocumentText(".docx",doc.ToArray())=="안녕하세요.","safe Office text preview");
        var image=await MailMedia.Render(new("a.png",false,false,null),Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="),0,default);
        check(image.image?.StartsWith("data:image/png;base64,")==true&&image.pages==1,"decode and re-encode raster image");
        var gate=new TaskCompletionSource<byte[]>();
        bool sent=false;
        media.Open("active",[new("안내.txt",false,false,_=>gate.Task)]);
        media.Handle("mail:file:g:active:test:0:0","g",_=>sent=true);
        media.Close();gate.SetResult([1,2,3]);await Task.Yield();
        check(!sent,"cancel file when closing a letter");
        var requests=new List<CancellationToken>();
        var waiting=new TaskCompletionSource<byte[]>();
        Task<byte[]> Fetch(CancellationToken t){requests.Add(t);return waiting.Task;}
        media.Open("news",[new("poster.png",true,false,Fetch),new("logo.jpg",true,true,Fetch),new("other.jpg",false,false,Fetch)]);
        media.Handle("mail:file:g:news:first:0:inline","g",_=>sent=true);
        media.Handle("mail:file:g:news:second:1:inline","g",_=>sent=true);
        media.Handle("mail:file:g:news:skip:2:inline","g",_=>sent=true);
        media.Handle("mail:cancel-file","g",_=>sent=true);
        check(requests.Count==2&&requests.All(t=>!t.IsCancellationRequested),"independent inline requests exclude attachments");
        media.Close();waiting.SetResult([]);await Task.Yield();
        check(requests.All(t=>t.IsCancellationRequested)&&!sent,"closing the letter cancels all pictures");
        calls.Clear();count=0;
        data=await MailReader.Fetch(Fake,expected);
        check(data.count==0&&!data.unread.Any()&&calls.Count==3,"no extra search when inbox has no unread messages");
    }
}
