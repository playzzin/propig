using System.Buffers;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace XeneonDashboard;

// UTF-16 offsets map to the same positions in the dashboard's text nodes.
internal sealed record MailPlacement(int at,int order);

// These references live only while this letter is open. Only Describe() is sent to the panel.
internal sealed record MailFile(string Name,bool Inline,bool Remote,Func<CancellationToken,Task<byte[]>>? Load)
{
    public MailPlacement[]? Places {get;init;}
    public string Extension=>Path.GetExtension(Name).ToLowerInvariant();
    public string Kind=>Inline?"image":Extension switch{
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".heic" or ".tif" or ".tiff" or ".avif"=>"image",
        ".pdf"=>"pdf",
        ".txt" or ".csv" or ".tsv" or ".log" or ".md" or ".json" or ".xml" or ".docx" or ".pptx" or ".xlsx" or ".hwpx"=>"text",
        _=>"unsupported"
    };
    public object Describe()=>new{name=SafeName(Name),inline=Inline,places=Places,external=Remote,kind=Kind,supported=Load!=null&&Kind!="unsupported"};
    static string SafeName(string s)=>new(s.Where(c=>!char.IsControl(c)&&c is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')).Take(240).ToArray());
}

internal sealed record MailContent(string Body,MailFile[] Files);

internal sealed class MailMedia
{
    internal const int Limit=20*1024*1024;
    string? selected;
    MailFile[] files=[];
    CancellationTokenSource? active;
    readonly Dictionary<int,CancellationTokenSource> pictures=new();
    byte[]? current;
    int last=-1;
    public void Close(){
        selected=null;
        foreach(var pending in pictures.Values.ToArray())pending.Cancel();
        pictures.Clear();
        active?.Cancel();active=null;files=[];current=null;last=-1;
    }
    public object[] Open(string request,MailFile[] items){
        Close();selected=request;files=items.Take(80).ToArray();
        return files.Select(f=>f.Describe()).ToArray();
    }
    internal static bool Token(string id)=>id.Length is >0 and <=40&&id.All(char.IsAsciiLetterOrDigit);
    public async void Handle(string message,string provider,Action<object> send)
    {
        if(message=="mail:cancel-file"){active?.Cancel();active=null;return;}
        // The widget can only address indices in this letter. No URLs, paths or provider IDs.
        if(selected==null||message.Length>140||!message.StartsWith("mail:file:"+provider+":",StringComparison.Ordinal))return;
        var parts=message.Split(':');
        if(parts.Length!=7||parts[3]!=selected||!Token(parts[4])||!int.TryParse(parts[5],out int index)||
           index<0||index>=files.Length)return;
        var file=files[index];var request=selected;var preview=parts[4];
        if(parts[6]=="inline"){
            // Body images load independently of a manually selected attachment.
            if(!file.Inline||file.Kind!="image"||file.Load==null||pictures.ContainsKey(index)||pictures.Count>=3)return;
            using var picture=new CancellationTokenSource(TimeSpan.FromSeconds(78));
            pictures[index]=picture;
            bool Live()=>request==selected&&pictures.GetValueOrDefault(index)==picture;
            try{
                var bytes=await file.Load(picture.Token);
                if(!Live())return;
                var view=await Task.Run(()=>Render(file,bytes,0,picture.Token,true),picture.Token);
                if(Live())send(new{type="letter",provider,request,preview,code="preview",view});
            }catch(Exception){
                if(Live())send(new{type="letter",provider,request,preview,code="unavailable"});
            }finally{if(Live())pictures.Remove(index);}
            return;
        }
        if(!int.TryParse(parts[6],out int page)||page<0||page>5000)return;
        active?.Cancel();
        using var pending=active=new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var stop=pending.Token;
        try{
            if(file.Load==null||file.Kind=="unsupported")throw new NotSupportedException();
            if(last!=index||current==null){
                last=-1;current=null;
                var bytes=await file.Load(stop);
                if(stop.IsCancellationRequested)return;
                if(bytes.Length==0)throw new InvalidDataException();
                if(bytes.Length>Limit)throw new TooLarge();
                current=bytes;last=index;
            }
            var data=current;
            var view=await Task.Run(()=>Render(file,data,page,stop),stop);
            if(!stop.IsCancellationRequested&&active==pending&&request==selected)
                send(new{type="letter",provider,request,preview,code="preview",view});
        }catch(Exception e){
            if(active==pending&&request==selected)
                send(new{type="letter",provider,request,preview,code=e is NotSupportedException?"unsupported":e is TooLarge?"large":"unavailable"});
        }finally{if(active==pending)active=null;}
    }

    internal sealed class TooLarge:Exception {}
    internal sealed record Page(string? image,string? text,int page,int pages);
    internal static async Task<Page> Render(MailFile file,byte[] data,int page,CancellationToken stop,bool inline=false){
        if(data.Length>Limit)throw new TooLarge();
        if(file.Kind=="unsupported")throw new NotSupportedException();
        if(file.Kind=="text")return new(null,DocumentText(file.Extension,data),0,1);
        using var source=new MemoryStream(data,false);
        using var input=source.AsRandomAccessStream();
        using var rendered=new InMemoryRandomAccessStream();
        int pages=1;
        IRandomAccessStream bitmap=input;
        if(file.Kind=="pdf"){
            if(!data.AsSpan().StartsWith("%PDF-"u8))throw new InvalidDataException();
            var pdf=await PdfDocument.LoadFromStreamAsync(input);
            pages=(int)pdf.PageCount;
            if(page>=pages)throw new InvalidDataException();
            using var sheet=pdf.GetPage((uint)page);
            var size=sheet.Size;
            double scale=Math.Min(2160/size.Width,3100/size.Height);
            if(!double.IsFinite(scale)||scale<=0)throw new InvalidDataException();
            await sheet.RenderToStreamAsync(rendered,new PdfPageRenderOptions{
                DestinationWidth=(uint)Math.Max(1,size.Width*scale),DestinationHeight=(uint)Math.Max(1,size.Height*scale)
            });
            rendered.Seek(0);bitmap=rendered;
        }else if(file.Kind!="image")throw new NotSupportedException();
        stop.ThrowIfCancellationRequested();
        // Re-encode a bounded bitmap. No active HTML, SVG, PDF viewer or external program in the home WebView.
        var decoder=await BitmapDecoder.CreateAsync(bitmap);
        var w=decoder.OrientedPixelWidth;var h=decoder.OrientedPixelHeight;
        if(w==0||h==0||(long)w*h>64000000)throw new TooLarge();
        double factor=Math.Min(1,Math.Min(3200.0/w,10000.0/h));
        factor=Math.Min(factor,Math.Sqrt((inline?4000000.0:11000000.0)/w/h));
        var transform=new BitmapTransform{ScaledWidth=(uint)Math.Max(1,w*factor),ScaledHeight=(uint)Math.Max(1,h*factor)};
        using var thumb=await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
            transform,ExifOrientationMode.RespectExifOrientation,ColorManagementMode.ColorManageToSRgb);
        using var output=new InMemoryRandomAccessStream();
        bool jpeg=file.Kind=="pdf"||decoder.DecoderInformation.CodecId==BitmapDecoder.JpegDecoderId||(long)w*h>4000000;
        var encoder=await BitmapEncoder.CreateAsync(jpeg?BitmapEncoder.JpegEncoderId:BitmapEncoder.PngEncoderId,output);
        encoder.SetSoftwareBitmap(thumb);
        await encoder.FlushAsync();
        stop.ThrowIfCancellationRequested();
        if(output.Size>Limit)throw new TooLarge();
        output.Seek(0);
        using var stream=output.AsStreamForRead();
        var image=await Bytes(stream,stop);
        return new("data:image/"+(jpeg?"jpeg":"png")+";base64,"+Convert.ToBase64String(image),null,page,pages);
    }

    internal static async Task<byte[]> Bytes(Stream input,CancellationToken stop){
        using var memory=new MemoryStream();
        var buffer=ArrayPool<byte>.Shared.Rent(65536);
        try{
            int count;
            while((count=await input.ReadAsync(buffer.AsMemory(0,65536),stop))>0){
                if(memory.Length+count>Limit)throw new TooLarge();
                memory.Write(buffer,0,count);
            }
            return memory.ToArray();
        }finally{ArrayPool<byte>.Shared.Return(buffer,true);}
    }

    internal static string DocumentText(string ext,byte[] data){
        const int cap=300000;
        if(ext is not (".docx" or ".pptx" or ".xlsx" or ".hwpx")){
            using var reader=new StreamReader(new MemoryStream(data,false),new UTF8Encoding(false,true),true);
            var buffer=new char[cap+1];
            string value;
            try{value=new string(buffer,0,reader.ReadBlock(buffer));}
            catch(DecoderFallbackException){
                var korean=CodePagesEncodingProvider.Instance.GetEncoding(949)??Encoding.UTF8;
                value=korean.GetString(data,0,Math.Min(cap,data.Length));
            }
            if(value.Contains('\0'))throw new InvalidDataException();
            return value.Length>cap?value[..cap]+"\n…":value;
        }
        using var archive=new ZipArchive(new MemoryStream(data,false),ZipArchiveMode.Read);
        var output=new StringBuilder();long total=0;
        XElement Xml(ZipArchiveEntry item){
            if((total+=item.Length)>Limit)throw new TooLarge();
            using var stream=item.Open();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=Limit});
            return XElement.Load(reader);
        }
        var shared=ext==".xlsx"&&archive.GetEntry("xl/sharedStrings.xml") is {} strings
            ?Xml(strings).Elements().Select(x=>x.Value).ToArray():[];
        var prefix=ext switch{".pptx"=>"ppt/slides/slide",".xlsx"=>"xl/worksheets/sheet",".hwpx"=>"Contents/section",_=>"word/document"};
        foreach(var entry in archive.Entries.Where(e=>e.FullName.StartsWith(prefix,StringComparison.Ordinal)&&e.FullName.EndsWith(".xml",StringComparison.Ordinal))
            .OrderBy(e=>e.FullName.Length).ThenBy(e=>e.FullName).Take(160)){
            var root=Xml(entry);
            foreach(var row in root.Descendants().Where(x=>x.Name.LocalName==(ext==".xlsx"?"row":"p"))){
                if(ext==".xlsx"){
                    foreach(var cell in row.Elements().Where(x=>x.Name.LocalName=="c")){
                        var val=cell.Elements().FirstOrDefault(x=>x.Name.LocalName is "v" or "is")?.Value??"";
                        if((string?)cell.Attribute("t")=="s"&&int.TryParse(val,out int i)&&i>=0&&i<shared.Length)val=shared[i];
                        output.Append(val).Append('\t');
                        if(output.Length>cap)break;
                    }
                }else foreach(var node in row.Descendants().Where(x=>x.Name.LocalName=="t"))output.Append(node.Value);
                output.AppendLine();
                if(output.Length>cap)return output.ToString(0,cap)+"\n…";
            }
            output.AppendLine();
        }
        if(output.ToString().Trim().Length==0)throw new NotSupportedException();
        return output.ToString().Trim();
    }

    // When a letter is opened, fetch external images using an anonymous connection
    // pinned to a public IPv4 address, including on every redirect.
    internal static bool Public(IPAddress a){
        if(a.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=a.GetAddressBytes();
        return b[0] is not (0 or 10 or 127) && b[0]<224&&
            !(b[0]==100&&b[1] is >=64 and <128)&&!(b[0]==169&&b[1]==254)&&
            !(b[0]==172&&b[1] is >=16 and <=31)&&!(b[0]==192&&b[1] is 0 or 168)&&
            !(b[0]==198&&b[1] is 18 or 19 or 51)&&!(b[0]==203&&b[1]==0&&b[2]==113);
    }
    static readonly HttpClient Anonymous=new(new SocketsHttpHandler{
        AllowAutoRedirect=false,UseCookies=false,UseProxy=false,ConnectTimeout=TimeSpan.FromSeconds(7),
        PooledConnectionLifetime=TimeSpan.FromMinutes(1),
        ConnectCallback=async (info,stop)=>{
            var server=info.DnsEndPoint;
            var ips=await Dns.GetHostAddressesAsync(server.Host,AddressFamily.InterNetwork,stop);
            var target=ips.FirstOrDefault(Public)??throw new IOException();
            var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
            try{await socket.ConnectAsync(target,server.Port,stop);return new NetworkStream(socket,true);}
            catch{socket.Dispose();throw;}
        }
    }){Timeout=TimeSpan.FromSeconds(18)};
    internal static bool Https(Uri uri)=>uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&
        uri.UserInfo.Length==0&&!uri.IsLoopback&&uri.HostNameType==UriHostNameType.Dns&&uri.IdnHost.Contains('.')&&
        !uri.IdnHost.EndsWith(".local",StringComparison.OrdinalIgnoreCase);
    static async Task<byte[]> Image(Uri uri,CancellationToken stop){
        for(int hop=0;hop<4&&Https(uri);hop++){
            using var response=await Anonymous.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,stop);
            if((int)response.StatusCode is >=300 and <400&&response.Headers.Location is {} move){
                uri=new Uri(uri,move);continue;
            }
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>Limit)throw new TooLarge();
            if(response.Content.Headers.ContentType?.MediaType is {} type&&
                (!type.StartsWith("image/",StringComparison.OrdinalIgnoreCase)||type.Contains("svg",StringComparison.OrdinalIgnoreCase))&&
                type!="application/octet-stream")throw new InvalidDataException();
            using var stream=await response.Content.ReadAsStreamAsync(stop);
            return await Bytes(stream,stop);
        }
        throw new InvalidDataException();
    }
    internal static MailFile? Inline(string url,string name){
        if(url.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase)){
            int split=url.IndexOf(',');
            if(split is >11 and <64&&url.Length<=7000000&&url[..split].EndsWith(";base64",StringComparison.OrdinalIgnoreCase))
                return new(name,true,false,_=>Task.FromResult(Convert.FromBase64String(url[(split+1)..])));
        }
        if(url.StartsWith("//",StringComparison.Ordinal))url="https:"+url;
        if(url.StartsWith("http://",StringComparison.OrdinalIgnoreCase))url="https://"+url[7..];
        return url.Length<=12000&&Uri.TryCreate(url,UriKind.Absolute,out var uri)&&Https(uri)?
            new(name,true,true,stop=>Image(uri,stop)):null;
    }
}
