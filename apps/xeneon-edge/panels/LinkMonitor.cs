using System.Net.NetworkInformation;
using System.Net.Sockets;

internal sealed class LinkMonitor
{
    readonly object gate = new();
    NetworkInterface? link;
    long rx,tx,previous,discovered;
    object? last;

    // No external probe. Use counters on the active physical Ethernet or Wi-Fi interface.
    static NetworkInterface? Active()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(s => s.OperationalStatus == OperationalStatus.Up &&
                s.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT)
            .Select(s => (Adapter:s,Gateways:s.GetIPProperties().GatewayAddresses))
            .OrderByDescending(s => s.Gateways.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork))
            .ThenByDescending(s => s.Gateways.Count>0)
            .ThenByDescending(s => s.Adapter.Speed)
            .Select(s=>s.Adapter).FirstOrDefault();
    }

    public object Read()
    {
        lock(gate)
        {
            long tick=Environment.TickCount64;
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if(last!=null && tick-previous<600)return last;
            try
            {
                if(link==null || tick-discovered>=4000 || tick-previous>5000)
                {
                    var current=Active();
                    if(current?.Id!=link?.Id)previous=0;
                    link=current;discovered=tick;
                }
                if(link!=null)
                {
                    var b=link.GetIPStatistics();
                    long span=tick-previous;
                    double? Rate(long value,long prior)=>previous>0 && span>0 && span<5000 && value>=prior
                        ? Math.Round((value-prior)*1000.0/span,1) : null;
                    last=new { now,connected=true, name=link.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?"Wi-Fi":"이더넷",
                        speed=Math.Max(0,link.Speed),down=Rate(b.BytesReceived,rx),up=Rate(b.BytesSent,tx),
                        received=b.BytesReceived,sent=b.BytesSent };
                    previous=tick;rx=b.BytesReceived;tx=b.BytesSent;
                    return last;
                }
            }
            catch(Exception e) when(e is NetworkInformationException or InvalidOperationException or NotSupportedException) { link=null; }
            previous=0;last=null;
            return new { now,connected=false };
        }
    }
}
