using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace XeneonDashboard;

internal static partial class MailReader
{
    public static Task<MailHeader[]> ReadFiles(string folder,string account,CancellationToken stop)=>
        ReadOnlyConnector.Run(folder,"mail",stop,async (request,_)=>{
            await CheckProfile(request,account);
            return Headers(await request("gmail.search_emails",new{query="in:inbox has:attachment",max_results=Limit}),false);
        });

    public static Task<MailContent> ReadLetter(string folder,string account,string id,CancellationToken stop)=>
        Task.Run(()=>ReadOnlyConnector.Run(folder,"mail",stop,async (request,_)=>{
            var payload=await Payload(request,account,id);
            return Collect(payload,(route,mime,token)=>RawPart(folder,account,id,route,mime,token));
        }),stop);

    static string Header(JsonElement part,string name){
        if(part.TryGetProperty("headers",out var headers)&&headers.ValueKind==JsonValueKind.Array)
            foreach(var pair in headers.EnumerateArray())
                if(Text(pair,"name").Equals(name,StringComparison.OrdinalIgnoreCase))return Text(pair,"value").Trim();
        return "";
    }

    internal static MailContent Collect(JsonElement payload,Func<int[],string,CancellationToken,Task<byte[]>> download){
        var inline=new Dictionary<string,MailFile>(StringComparer.OrdinalIgnoreCase);
        var files=new List<MailFile>();var html=new List<string>();
        void Visit(JsonElement part,int[] route){
            if(route.Length>15||part.ValueKind!=JsonValueKind.Object||files.Count+inline.Count>=60)return;
            var mime=Text(part,"mime_type").Split(';')[0].Trim().ToLowerInvariant();
            if(mime.StartsWith("multipart/")&&part.TryGetProperty("parts",out var children)&&children.ValueKind==JsonValueKind.Array){
                int i=0;foreach(var child in children.EnumerateArray())Visit(child,[..route,i++]);
                return;
            }
            var name=Text(part,"filename");
            bool attachment=Header(part,"Content-Disposition").StartsWith("attachment",StringComparison.OrdinalIgnoreCase);
            var cid=Header(part,"Content-ID").Trim('<','>',' ');
            if(!part.TryGetProperty("body",out var body)||body.ValueKind!=JsonValueKind.Object)return;
            if(!attachment&&name==""&&mime is "text/html" or "text/plain"){
                if(mime=="text/html")html.Add(Text(body,"content"));
                return;
            }
            bool photo=mime.StartsWith("image/")&&!mime.Contains("svg");
            if(!attachment&&name==""&&!photo)return;
            if(name=="")name=photo?"본문 이미지.jpg":mime=="application/pdf"?"첨부 문서.pdf":"첨부 파일";
            var encoded=Text(body,"base64_url_content");
            var decoded=Text(body,"content");
            bool tooBig=body.TryGetProperty("size",out var size)&&size.TryGetInt64(out var length)&&length>MailMedia.Limit;
            Task<byte[]> Load(CancellationToken token){
                if(tooBig)throw new MailMedia.TooLarge();
                if(encoded.Length>0)return Task.FromResult(Base64(encoded));
                if(mime.StartsWith("text/")&&decoded.Length>0)return Task.FromResult(Encoding.UTF8.GetBytes(decoded));
                return download(route,mime,token);
            }
            var item=new MailFile(name,false,false,Load);
            if(photo&&cid.Length>0&&!attachment)inline.TryAdd(cid,item with{Inline=true});
            else files.Add(item);
        }
        Visit(payload,[]);
        var images=new List<MailFile>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(string source in html){
            foreach(Match tag in Regex.Matches(source,@"(?i)<img\b[^>]{0,7000000}>",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))){
                if(images.Count>=45)break;
                if(Regex.IsMatch(tag.Value,@"(?i)(?:\b(?:width|height)\s*=\s*['""]?[01](?:px)?(?:['""\s/>]|$)|display\s*:\s*none)"))continue;
                var match=Regex.Match(tag.Value,@"(?i)\ssrc\s*=\s*(?:""([^""]+)""|'([^']+)'|([^\s>]+))");
                if(!match.Success)continue;
                var url=WebUtility.HtmlDecode(match.Groups.Cast<Group>().Skip(1).First(g=>g.Success).Value).Trim();
                if(!seen.Add(url))continue;
                if(url.StartsWith("cid:",StringComparison.OrdinalIgnoreCase)){
                    if(inline.Remove(Uri.UnescapeDataString(url[4..]),out var file))images.Add(file);
                }else if(MailMedia.Inline(url,"본문 이미지 "+(images.Count+1)) is {} image)images.Add(image);
            }
        }
        return new(BodyText(payload),files.Concat(images).Concat(inline.Values).Take(80).ToArray());
    }

    static byte[] Base64(string value){
        string data=value.Replace('-','+').Replace('_','/');
        return Convert.FromBase64String(data.PadRight((data.Length+3)/4*4,'='));
    }
    // A Gmail full response may contain only a part reference. Read the same
    // message's MIME source on a tap, without following links in the message.
    static async Task<byte[]> RawPart(string folder,string account,string id,int[] route,string type,CancellationToken token)=>
        await Task.Run(()=>ReadOnlyConnector.Run(folder,"mail",token,async (request,stop)=>{
            await CheckProfile(request,account);
            var message=await request("gmail.read_email",new{message_id=id,format="raw"});
            RequireMessage(message,id);
            string raw=Text(message,"raw");
            if(raw.Length==0)throw new InvalidDataException();
            if(raw.Length>56000000)throw new MailMedia.TooLarge();
            stop.ThrowIfCancellationRequested();
            return Extract(Encoding.Latin1.GetString(Base64(raw)),route,type);
        }),token);

    internal static byte[] Extract(string raw,int[] route,string type){
        int start=0,finish=raw.Length;
        for(int depth=0;depth<=route.Length;depth++){
            int split=raw.IndexOf("\r\n\r\n",start,finish-start,StringComparison.Ordinal);
            if(split<0||split-start>256000)throw new InvalidDataException();
            var headers=Regex.Replace(raw[start..split],@"\r\n[ \t]+"," ");
            string Field(string key)=>Regex.Match(headers,"(?im)^"+key+@":[ \t]*([^\r\n]+)").Groups[1].Value.Trim();
            string contentType=Field("Content-Type");
            string mime=contentType.Split(';')[0].Trim().ToLowerInvariant();
            start=split+4;
            if(depth==route.Length){
                if(mime!=type)throw new InvalidDataException();
                var transfer=Field("Content-Transfer-Encoding").ToLowerInvariant();
                if(transfer=="base64")return Convert.FromBase64String(raw[start..finish]);
                if(transfer=="quoted-printable"){
                    var text=raw[start..finish].Replace("=\r\n","");
                    return Encoding.Latin1.GetBytes(Regex.Replace(text,"=([0-9a-fA-F]{2})",m=>((char)Convert.ToByte(m.Groups[1].Value,16)).ToString()));
                }
                return Encoding.Latin1.GetBytes(raw[start..finish]);
            }
            if(!mime.StartsWith("multipart/"))throw new InvalidDataException();
            string? boundary=new System.Net.Mime.ContentType(contentType).Boundary;
            if(string.IsNullOrEmpty(boundary)||boundary.Length>240)throw new InvalidDataException();
            string delimiter="\r\n--"+boundary;
            int pos=start-2;
            int idx=0;int found=-1;
            while(pos<finish){
                int at=raw.IndexOf(delimiter,pos,finish-pos,StringComparison.Ordinal);
                if(at<0)break;
                pos=at+delimiter.Length;
                var end=pos;
                while(end<finish&&raw[end] is ' ' or '\t')end++;
                bool final=raw.AsSpan(end).StartsWith("--");
                if(!final&&!raw.AsSpan(end).StartsWith("\r\n"))continue;
                if(found>=0){start=found;finish=at;break;}
                if(final)break;
                if(idx++==route[depth])found=end+2;
            }
            if(start!=found||finish<start)throw new InvalidDataException();
        }
        throw new InvalidDataException();
    }
}
