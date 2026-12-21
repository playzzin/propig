using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

// A Chrome window can be alive on a network error page. Check HA independently,
// without inheriting Chrome cookies, Windows credentials, a proxy or a redirect.
sealed class HomeEndpoint(Uri configured,string? discoveryId) : IDisposable
{
    readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false}){
        Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=65536
    };
    internal Uri Origin {get;private set;}=configured;
    internal string State {get;private set;}="checking";
    Uri? candidate;
    long next;
    bool busy,disposed;

    internal static bool Manifest(byte[] data){
        try{
            using var document=JsonDocument.Parse(data);
            var root=document.RootElement;
            return root.ValueKind==JsonValueKind.Object&&
                root.TryGetProperty("name",out var name)&&name.ValueKind==JsonValueKind.String&&name.GetString()=="Home Assistant";
        }catch(JsonException){return false;}
    }
    async Task<bool> Responds(Uri origin,CancellationToken ct){
        try{
            using var response=await http.GetAsync(new Uri(origin,"/manifest.json"),ct);
            return response.StatusCode==HttpStatusCode.OK&&Manifest(await response.Content.ReadAsByteArrayAsync(ct));
        }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or IOException){return false;}
    }

    // Keep any replacement in memory. An advertisement is a hint, never an
    // authorization. Only a user tap can switch origins, after a second probe.
    internal async Task Poll(bool retry,Action<Uri,string> changed,CancellationToken ct){
        if(busy||disposed||ct.IsCancellationRequested||!retry&&Environment.TickCount64<next)return;
        busy=true;
        var accepted=retry?candidate:null;
        try{
            if(State is "offline" or "moved"){State="checking";changed(Origin,State);}
            var state="offline";
            candidate=null;
            var ready=await Responds(Origin,ct);
            if(!ready&&State=="online"&&!retry){
                // A single dropped connection must not close an interactive panel.
                await Task.Delay(750,ct);
                ready=await Responds(Origin,ct);
            }
            if(ready)state="online";
            else if(!ct.IsCancellationRequested&&Guid.TryParseExact(discoveryId,"N",out var id)&&id!=Guid.Empty){
                var address=await Discover(Origin,id,ct);
                if(address!=null&&address!=Origin&&await Responds(address,ct)){
                    if(address==accepted){Origin=address;state="online";}
                    else{candidate=address;state="moved";}
                }
            }
            if(disposed||ct.IsCancellationRequested)return;
            next=Environment.TickCount64+(state=="offline"?12000:30000);
            if(State!=state||retry){State=state;changed(Origin,State);}
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        finally{busy=false;}
    }
    public void Dispose(){disposed=true;http.Dispose();}

    const string Service="_home-assistant._tcp.local";
    static bool SameLan(IPAddress a,IPAddress b,IPAddress mask){
        var x=a.GetAddressBytes();var y=b.GetAddressBytes();var m=mask.GetAddressBytes();
        if(x.Length!=4||y.Length!=4||m.Length!=4||m[0]!=255||
           x is not ([10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_]))return false;
        for(int i=0;i<4;i++)if(((x[i]^y[i])&m[i])!=0)return false;
        return true;
    }
    internal static async Task<Uri?> Discover(Uri current,Guid id,CancellationToken ct){
        if(id==Guid.Empty||!IPAddress.TryParse(current.Host,out var old))return null;
        try{
            var networks=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
                .Where(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&SameLan(old,a.Address,a.IPv4Mask)).Take(4);
            var results=await Task.WhenAll(networks.Select(n=>Query(n,old,current.Port,id,ct)));
            var answers=results.SelectMany(r=>r).Distinct().ToArray();
            return answers.Length==1?new UriBuilder(current){Host=answers[0].ToString()}.Uri:null;
        }catch(NetworkInformationException){return null;}
    }
    static async Task<HashSet<IPAddress>> Query(UnicastIPAddressInformation net,IPAddress old,int port,Guid id,CancellationToken ct){
        var results=new HashSet<IPAddress>();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(1600);
        try{
            using var socket=new UdpClient(new IPEndPoint(net.Address,0));
            socket.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,net.Address.GetAddressBytes());
            socket.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastTimeToLive,1);
            // Legacy unicast reply to this ephemeral port, for one PTR query only.
            ushort token=(ushort)Random.Shared.Next(1,65536);
            byte[] ask=[(byte)(token>>8),(byte)token,0,0,0,1,0,0,0,0,0,0,
                15,.."_home-assistant"u8,4,.."_tcp"u8,5,.."local"u8,0,0,12,0,1];
            await socket.SendAsync(ask,new IPEndPoint(IPAddress.Parse("224.0.0.251"),5353),stop.Token);
            for(int i=0;i<32;i++){
                var msg=await socket.ReceiveAsync(stop.Token);
                var peer=msg.RemoteEndPoint;
                if(peer.Port==5353&&SameLan(peer.Address,old,net.IPv4Mask)&&
                    Matches(msg.Buffer,token,peer.Address,port,id))results.Add(peer.Address);
            }
        }catch(Exception e)when(e is OperationCanceledException or SocketException){}
        return results;
    }

    // Require PTR, TXT, SRV and A records in a single reply from the advertised
    // address. Never use service-supplied URLs or consult public DNS.
    internal static bool Matches(byte[] data,ushort token,IPAddress peer,int port,Guid id){
        if(data.Length is <12 or >9000||id==Guid.Empty)return false;
        int U16(int at)=>BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at,2));
        string Name(ref int at){
            var labels=new List<string>();
            int p=at,end=-1;
            for(int hops=0;hops<48;hops++){
                int n=data[p++];
                if(n==0){at=end<0?p:end;return string.Join('.',labels);}
                if(n>=192){
                    int target=((n&63)<<8)|data[p++];
                    if(target<12||target>=p-2)throw new InvalidDataException();
                    if(end<0)end=p;
                    p=target;
                }else{
                    if(n>63||data.AsSpan(p,n).Contains((byte)'.'))throw new InvalidDataException();
                    labels.Add(Encoding.UTF8.GetString(data,p,n));p+=n;
                }
            }
            throw new InvalidDataException();
        }
        try{
            if(U16(0)!=token||(U16(2)&0xfa0f)!=0x8000||U16(4)!=1)return false;
            int count=U16(6)+U16(8)+U16(10),at=12;
            if(count is <4 or >64||Name(ref at)!=Service||U16(at)!=12||U16(at+2)!=1)return false;
            at+=4;
            string? instance=null,identity=null,service=null,host=null;
            var hosts=new HashSet<string>();
            for(int i=0;i<count;i++){
                string owner=Name(ref at);
                int type=U16(at),cls=U16(at+2)&32767,ttl=U16(at+4)|U16(at+6),size=U16(at+8);
                int p=at+10;at=p+size;
                if(at>data.Length||cls!=1||ttl==0)return false;
                if(type==12&&owner==Service){
                    if(instance!=null)return false;
                    instance=Name(ref p);
                    if(p!=at||!instance.EndsWith("."+Service,StringComparison.Ordinal))return false;
                }else if(type==16){
                    while(p<at){
                        int len=data[p++];
                        if(p+len>at)return false;
                        var field=data.AsSpan(p,len);p+=len;
                        if(!field.StartsWith("uuid="u8))continue;
                        if(identity!=null||!Guid.TryParseExact(Encoding.ASCII.GetString(field[5..]),"N",out var uuid)||uuid!=id)return false;
                        identity=owner;
                    }
                }else if(type==33){
                    if(service!=null||size<7||U16(p+4)!=port)return false;
                    service=owner;p+=6;host=Name(ref p);
                    if(p!=at||!host.EndsWith(".local",StringComparison.Ordinal))return false;
                }else if(type==1&&size==4&&new IPAddress(data.AsSpan(p,4)).Equals(peer))hosts.Add(owner);
            }
            return at==data.Length&&instance!=null&&instance==identity&&instance==service&&host!=null&&hosts.Contains(host);
        }catch(Exception e)when(e is ArgumentOutOfRangeException or IndexOutOfRangeException or InvalidDataException){return false;}
    }
}
