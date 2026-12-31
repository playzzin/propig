using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

// UI input never supplies a host, executable, command, or serial. The only possible
// target is the verified Cast receiver on the local network, never a USB device.
internal sealed class TvScreenSource
{
    readonly string adb,expected;
    readonly string endpoint;
    public string Host {get;}
    internal static bool PrivateHost(string? value)=>IPAddress.TryParse(value,out var ip)&&ip.ToString()==value&&
        ip.GetAddressBytes() is [10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_];
    public TvScreenSource(string folder,string host)
    {
        if(!PrivateHost(host))throw new ArgumentException(nameof(host));
        Host=host;endpoint=host+":5555";
        // Reuse the verified Android SDK executable, but never the purifier's ADB server or emulator.
        adb=Path.Combine(folder,"Purifier-PC","sdk","platform-tools","adb.exe");
        var pins=new FileInfo(Path.Combine(folder,"purifier-pc.json"));
        if(!pins.Exists||pins.Length>1024)throw new FileNotFoundException();
        using var doc=JsonDocument.Parse(File.ReadAllText(pins.FullName));
        expected=doc.RootElement.GetProperty("Adb").GetString()??"";
        if(expected.Length!=64||!expected.All(char.IsAsciiHexDigit))throw new InvalidDataException();
    }
    internal static string State(string devices,string serial){
        var lines=devices.Split('\n').Select(s=>s.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
            .Where(row=>row.Length>=2&&row[0]==serial).ToArray();
        return lines.Length switch{0=>"missing",1=>lines[0][1],_=>"ambiguous"};
    }
    internal static int FrameStart(ReadOnlySpan<byte> data){
        // Some KTC firmware writes a short vendor diagnostic to stdout before
        // the PNG. Do not decode the image as text or rewrite its line endings.
        int offset=data[..Math.Min(data.Length,520)].IndexOf(new byte[]{137,80,78,71,13,10,26,10});
        if(offset<0)return -1;
        foreach(byte b in data[..offset])if(b is not (9 or 10 or 13 or >=32 and <=126))return -1;
        data=data[offset..];
        if(data.Length<45||BinaryPrimitives.ReadInt32BigEndian(data[8..])!=13||
            !data[12..16].SequenceEqual("IHDR"u8)||!data.EndsWith(new byte[]{0,0,0,0,73,69,78,68,174,66,96,130}))return -1;
        int width=BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        int height=BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        return width is >=320 and <=4096&&height is >=180 and <=2160?offset:-1;
    }
    public async Task<string> Status(CancellationToken token)=>
        State(Encoding.UTF8.GetString(await Run(false,token,"devices")),endpoint);
    public async Task Connect(CancellationToken token)=>await Run(false,token,"connect",endpoint);
    public async Task Disconnect()=>await Run(false,CancellationToken.None,"disconnect",endpoint);
    public async Task<byte[]> Frame(CancellationToken token){
        var image=await Run(true,token,"-s",endpoint,"exec-out","screencap","-p");
        int offset=FrameStart(image);
        if(offset<0)throw new InvalidDataException();
        return offset==0?image:image[offset..];
    }
    async Task<byte[]> Run(bool frame,CancellationToken token,params string[] args)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(frame?6:5));
        var ct=limit.Token;
        using var file=File.OpenRead(adb);
        var actual=Convert.ToHexString(await SHA256.HashDataAsync(file,ct));
        if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        var start=new ProcessStartInfo(adb){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            WorkingDirectory=Path.GetDirectoryName(adb)!,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var name in new[]{"ADB_SERVER_SOCKET","ANDROID_ADB_SERVER_ADDRESS","ANDROID_ADB_SERVER_PORT","ANDROID_SERIAL"})
            start.Environment.Remove(name);
        foreach(string arg in new[]{"-H","127.0.0.1","-P","5037"}.Concat(args))start.ArgumentList.Add(arg);
        ct.ThrowIfCancellationRequested();
        using var p=Process.Start(start)??throw new IOException();
        try{
            var err=p.StandardError.BaseStream.CopyToAsync(Stream.Null,ct);
            using var data=new MemoryStream();
            var bytes=new byte[65536];
            int count;
            while((count=await p.StandardOutput.BaseStream.ReadAsync(bytes,ct))!=0){
                if(data.Length+count>(frame?36*1024*1024:65536))throw new InvalidDataException();
                data.Write(bytes,0,count);
            }
            await p.WaitForExitAsync(ct);await err;
            if(p.ExitCode!=0&&!args.Contains("connect"))throw new IOException();
            return data.ToArray();
        }finally{
            try{if(!p.HasExited)p.Kill();}catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
    }
}
