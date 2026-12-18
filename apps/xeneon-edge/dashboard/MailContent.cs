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
            // Several embedded images may need the same original MIME message.
            // Share that read for this open letter only.
            Task<string>? raw=null;var gate=new object();
            async Task<byte[]> Download(int[] route,string mime,CancellationToken token){
                Task<string> pending;
                lock(gate){
                    if(raw==null||raw.IsCanceled||raw.IsFaulted)raw=RawMessage(folder,account,id,token);
                    pending=raw;
                }
                var source=await pending.WaitAsync(token).ConfigureAwait(false);
                return await Task.Run(()=>Extract(source,route,mime),token).ConfigureAwait(false);
            }
            return Collect(payload,Download);
        }),stop);

    static string Header(JsonElement part,string name){
        if(part.TryGetProperty("headers",out var headers)&&headers.ValueKind==JsonValueKind.Array)
            foreach(var pair in headers.EnumerateArray())
                if(Text(pair,"name").Equals(name,StringComparison.OrdinalIgnoreCase))return Text(pair,"value").Trim();
        return "";
    }

    internal static MailContent Collect(JsonElement payload,Func<int[],string,CancellationToken,Task<byte[]>> download){
        var inline=new Dictionary<string,MailFile>(StringComparer.OrdinalIgnoreCase);
        var files=new List<MailFile>();
        void Visit(JsonElement part,int[] route){
            if(route.Length>15||part.ValueKind!=JsonValueKind.Object||files.Count+inline.Count>=60)return;
            var mime=Text(part,"mime_type").Split(';')[0].Trim().ToLowerInvariant();
            if(mime.StartsWith("multipart/")&&part.TryGetProperty("parts",out var children)&&children.ValueKind==JsonValueKind.Array){
                int i=0;foreach(var child in children.EnumerateArray())Visit(child,[..route,i++]);
                return;
            }
            var name=Text(part,"filename");
            var disposition=Header(part,"Content-Disposition");
            bool attachment=disposition.StartsWith("attachment",StringComparison.OrdinalIgnoreCase);
            var cid=Header(part,"Content-ID").Trim('<','>',' ');
            if(!part.TryGetProperty("body",out var body)||body.ValueKind!=JsonValueKind.Object)return;
            if(!attachment&&name==""&&mime is "text/html" or "text/plain"){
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
            bool inBody=photo&&disposition.StartsWith("inline",StringComparison.OrdinalIgnoreCase);
            var item=new MailFile(name,inBody,false,Load);
            if(photo&&cid.Length>0)inline.TryAdd(cid,item);
            else files.Add(item);
        }
        Visit(payload,[]);
        // The same URL or CID can appear more than once. Keep every occurrence,
        // but decode it only once. The random marker never leaves this method.
        var images=new List<MailFile>();
        var references=new Dictionary<string,int>(StringComparer.Ordinal);
        var positions=new List<List<MailPlacement>>();
        var marker="\uE000"+Guid.NewGuid().ToString("N");
        int tags=0;
        string Picture(string tag){
            if(tags>=160||tag.Length>7000000)return "";
            if(Regex.IsMatch(tag,@"(?i)(?:\s(?:width|height)\s*=\s*['""]?[01](?:px)?(?:['""\s/>]|$)|display\s*:\s*none|visibility\s*:\s*hidden|(?:height|width)\s*:\s*[01]px\b)"))return "";
            var match=Regex.Match(tag,@"(?i)\s(?:data-src|src)\s*=\s*(?:""([^""]+)""|'([^']+)'|([^\s>]+))");
            if(!match.Success)return "";
            var url=WebUtility.HtmlDecode(match.Groups.Cast<Group>().Skip(1).First(g=>g.Success).Value).Trim();
            bool embedded=url.StartsWith("cid:",StringComparison.OrdinalIgnoreCase);
            if(embedded)url="cid:"+Uri.UnescapeDataString(url[4..]).Trim('<','>').ToLowerInvariant();
            if(!references.TryGetValue(url,out var index)){
                if(images.Count>=45)return "";
                MailFile? image;
                if(embedded){
                    if(!inline.Remove(url[4..],out var part))return "";
                    image=part with{Inline=true};
                }else image=MailMedia.Inline(url,"본문 이미지 "+(images.Count+1));
                if(image==null)return "";
                index=images.Count;images.Add(image);references[url]=index;positions.Add([]);
            }
            tags++;
            return marker+index+"\uE001";
        }
        string marked=BodyText(payload,Picture);
        if(images.Count==0)return new(BodyText(payload),files.Concat(inline.Values).Take(80).ToArray());
        int removed=0,order=0;
        var text=Regex.Replace(marked,marker+@"(\d+)\uE001",m=>{
            int index=int.Parse(m.Groups[1].Value);
            positions[index].Add(new(m.Index-removed,order++));
            removed+=m.Length;
            return "";
        });
        int skip=text.Length-text.TrimStart().Length;
        text=text.Trim();
        for(int i=0;i<images.Count;i++)
            images[i]=images[i] with{Places=positions[i].Select(p=>new MailPlacement(Math.Clamp(p.at-skip,0,text.Length),p.order)).ToArray()};
        return new(text,files.Take(80-images.Count).Concat(images).Concat(inline.Values).Take(80).ToArray());
    }

    static byte[] Base64(string value){
        string data=value.Replace('-','+').Replace('_','/');
        return Convert.FromBase64String(data.PadRight((data.Length+3)/4*4,'='));
    }
    // A full response can contain only a part reference. Fetch the selected
    // message's original MIME once, without opening any of its links.
    static async Task<string> RawMessage(string folder,string account,string id,CancellationToken token)=>
        await Task.Run(()=>ReadOnlyConnector.Run(folder,"mail",token,async (request,stop)=>{
            await CheckProfile(request,account);
            var message=await request("gmail.read_email",new{message_id=id,format="raw"});
            RequireMessage(message,id);
            string raw=Text(message,"raw");
            if(raw.Length==0)throw new InvalidDataException();
            if(raw.Length>56000000)throw new MailMedia.TooLarge();
            stop.ThrowIfCancellationRequested();
            return Encoding.Latin1.GetString(Base64(raw));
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
