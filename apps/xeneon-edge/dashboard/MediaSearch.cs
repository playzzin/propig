using System.Diagnostics;
#if LOCAL_TV
using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
#endif

namespace XeneonDashboard;

// Search text is data, never a command, executable name, host or HA target.
internal record MediaSearch(string Destination,string Service,string Query,Uri Web)
{
    internal static MediaSearch? Parse(string message)
    {
        if(message.Length>150||message.Any(char.IsControl))return null;
        var parts=message.Split(':',4);
        if(parts.Length!=4||parts[0]!="find"||parts[1] is not ("web" or "tv" or "type"))return null;
        string? prefix=parts[2] switch{
            "netflix"=>"https://www.netflix.com/search?q=",
            "youtube"=>"https://www.youtube.com/results?search_query=",
            "ytmusic"=>"https://music.youtube.com/search?q=",
            _=>null};
        string query=parts[3].Trim();
        if(prefix==null||query.Length is 0 or >100)return null;
        return new(parts[1],parts[2],query,new Uri(prefix+Uri.EscapeDataString(query)));
    }
    internal bool OpenWeb()
    {
        using var browser=Process.Start(new ProcessStartInfo(Web.AbsoluteUri){UseShellExecute=true});
        return browser!=null;
    }
#if LOCAL_TV
    // Reuse the signed-in user's dedicated TV pairing, over the same host-only
    // LAN as the existing remote. Do not follow redirects or log URLs/searches.
    internal async Task<bool> Send(string adapter,CancellationToken ct)
    {
        var origin=new Uri(GeuttunTV.Home.Base);
        var ip=IPAddress.Parse(origin.Host);
        var nic=NetworkInterface.GetAllNetworkInterfaces().Single(n=>n.Name==adapter&&n.OperationalStatus==OperationalStatus.Up);
        var address=nic.GetIPProperties().UnicastAddresses.Single(a=>a.Address.AddressFamily==AddressFamily.InterNetwork);
        var mask=address.IPv4Mask.GetAddressBytes();
        var local=address.Address.GetAddressBytes();
        var target=ip.GetAddressBytes();
        if(target is not ([10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_])||
            Enumerable.Range(0,4).Any(i=>(local[i]&mask[i])!=(target[i]&mask[i])))return false;
        using var client=new HttpClient(new SocketsHttpHandler{UseCookies=false,UseProxy=false,AllowAutoRedirect=false,
            ConnectCallback=async (_,token)=>{
                var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
                try{
                    socket.Bind(new IPEndPoint(address.Address,0));
                    await socket.ConnectAsync(ip,origin.Port,token);
                    return new NetworkStream(socket,true);
                }catch{socket.Dispose();throw;}
            }}){BaseAddress=origin,Timeout=TimeSpan.FromSeconds(4)};
        byte[] clear=ProtectedData.Unprotect(await File.ReadAllBytesAsync(GeuttunTV.Home.FileAt("tv-commands.dpapi"),ct),
            null,DataProtectionScope.CurrentUser);
        try{
            var id=Encoding.ASCII.GetString(clear);
            if(id.Length!=64||!id.All(char.IsAsciiHexDigit))return false;
            using var response=await client.PostAsJsonAsync("/api/webhook/"+id,
                new {key="media_search",app=Service,mode=Destination,query=Query},ct);
            return response.IsSuccessStatusCode;
        }finally{CryptographicOperations.ZeroMemory(clear);}
    }
#endif
}
