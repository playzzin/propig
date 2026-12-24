using System.Drawing.Imaging;
using System.Text.Json;
using System.Threading.Channels;
using XeneonDashboard;

static void Check(bool ok,string what){
    if(!ok)throw new InvalidOperationException(what);
}
var root=Directory.CreateTempSubdirectory("EdgeAlbum-");
try{
    Environment.SetEnvironmentVariable("OneDriveConsumer",root.FullName);
    var camera=Directory.CreateDirectory(Path.Combine(root.FullName,"Pictures","Camera Roll"));
    var folder=Path.Combine(root.FullName,"Wallpapers");
    var settings=Path.Combine(root.FullName,"album-source.json");
    using var pic=new Bitmap(400,250);
    pic.Save(Path.Combine(camera.FullName,"camera.png"),ImageFormat.Png);
    var messages=Channel.CreateUnbounded<JsonElement>();
    void Post(string json)=>messages.Writer.TryWrite(JsonSerializer.Deserialize<JsonElement>(json));
    async Task<JsonElement> Open(PhotoAlbum album,string command,int count,int selected){
        album.Message("album:"+command);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var options=await messages.Reader.ReadAsync(limit.Token);
        Check(options.GetProperty("index").GetInt32()==selected&&options.GetProperty("total").GetInt32()==count,"source and count");
        Check(!options.GetRawText().Contains(root.Name),"no path in WebView");
        var frame=await messages.Reader.ReadAsync(limit.Token);
        var shown=frame.GetProperty("pictures").GetArrayLength();
        album.Message($"album:shown:{frame.GetProperty("serial")}:{shown}");
        Check(shown==Math.Min(2,count),"decoded images");
        return frame;
    }
    File.WriteAllText(settings,"\"cr\"");
    using(var old=new PhotoAlbum(root.FullName,Post)){
        old.Activate(true);await Open(old,"open",1,2);
    }
    File.WriteAllText(settings,JsonSerializer.Serialize(new{selected=PhotoRoll.GoogleKey,wallpapers=folder}));
    using(var album=new PhotoAlbum(root.FullName,Post)){
        album.Activate(true);
        var missing=await Open(album,"open",0,0);
        Check(missing.GetProperty("error").GetString()=="folder","missing Drive never falls back to camera");
        Directory.CreateDirectory(folder);
        var other=Directory.CreateDirectory(Path.Combine(folder,"other"));
        pic.Save(Path.Combine(other.FullName,"nested.png"),ImageFormat.Png);
        pic.Save(Path.Combine(folder,"first.png"),ImageFormat.Png);
        await Open(album,"check",1,0);
        pic.Save(Path.Combine(folder,"second.png"),ImageFormat.Png);
        await Open(album,"check",2,0);
        await Open(album,"pick:1",1,1);
    }
    using(var switched=new PhotoAlbum(root.FullName,Post)){
        switched.Activate(true);await Open(switched,"open",1,1);await Open(switched,"pick:0",2,0);
    }
    using(var restored=new PhotoAlbum(root.FullName,Post)){
        restored.Activate(true);await Open(restored,"open",2,0);
        var state=JsonSerializer.SerializeToElement(restored.Status);
        Check(state.GetProperty("provider").GetString()=="google-drive"&&!state.GetRawText().Contains(root.Name),"provider only");
    }
    Console.WriteLine("PASS legacy selection, offline isolation, Drive reconnect, additions and persisted album");
    // A pair of solid, lossless WebP frames at 2560 x 720. No real photos.
    var motion=Convert.FromBase64String("UklGRiwBAABXRUJQVlA4WAoAAAACAAAA/wkAzwIAQU5JTQYAAAD/////AABBTk1GegAAAAAAAAAAAP8JAM8CAGQAAAJWUDhMYgAAAC//ybMABxAR/Q8ISJL+7w+M6H/Gf/7zn//85z//+c9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+c9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+b8NQU5NRn4AAAAAAAAAAAD/CQDPAgBkAAAAVlA4TGUAAAAv/8mzAAdQ5CIXuf8BAUnS//2BEf3P+M9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+c9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+c9//vOf//znP/+3AQA=");
    Check(PhotoRoll.IsLoop(motion)&&!PhotoRoll.IsLoop(motion.AsSpan(0,60)),"WebP framing");
    var wrongSize=motion.ToArray();wrongSize[26]=255;
    Check(!PhotoRoll.IsLoop(wrongSize),"wrong panel dimensions");
    var sidecars=Directory.CreateDirectory(Path.Combine(folder,"XENEON EDGE"));
    var paired=Path.Combine(sidecars.FullName,"first.webp");
    File.WriteAllBytes(paired,motion);
    File.WriteAllBytes(Path.Combine(sidecars.FullName,"orphan.webp"),motion);
    var synthetic=new PhotoRoll(camera.Parent!.FullName,folder);
    var google=synthetic.Sources().Single(s=>s.Key==PhotoRoll.GoogleKey);
    void Rescan(){
        Check(synthetic.Scan(google,CancellationToken.None)&&synthetic.Total==2,"originals own the album slots");
    }
    Rescan();
    var first=await synthetic.Frame(0,CancellationToken.None);
    var second=await synthetic.Frame(1,CancellationToken.None);
    var animated=new[]{first,second}.Single(f=>f.Shape=="wide");
    Check(animated.Pictures.Single()=="data:image/webp;base64,"+Convert.ToBase64String(motion),"animated bitstream and single layout");
    File.WriteAllBytes(paired,wrongSize);
    File.SetLastWriteTimeUtc(paired,DateTime.UtcNow.AddSeconds(3));
    Rescan();
    Check((await synthetic.Frame(0,CancellationToken.None)).Pictures.Length==2,"bad loop falls back to still");
    File.SetLastWriteTimeUtc(Path.Combine(folder,"first.png"),DateTime.UtcNow.AddMinutes(1));
    Rescan();
    Check(synthetic.Loops==0,"replaced originals suppress stale loops");
    var local=Directory.CreateDirectory(Path.Combine(root.FullName,"Wallpapers-Motion"));
    File.WriteAllBytes(Path.Combine(local.FullName,"second.webp"),motion);
    using(var withLoops=new PhotoAlbum(root.FullName,Post)){
        withLoops.Activate(true);
        withLoops.Message("album:open");
        using var wait=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await messages.Reader.ReadAsync(wait.Token);
        var frame=await messages.Reader.ReadAsync(wait.Token);
        if(frame.GetProperty("shape").GetString()!="wide"){
            withLoops.Message("album:next");
            frame=await messages.Reader.ReadAsync(wait.Token);
        }
        Check(frame.GetProperty("pictures")[0].GetString()==animated.Pictures[0],"local animation");
        var report=JsonSerializer.SerializeToElement(withLoops.Status);
        Check(report.GetProperty("animated").GetInt32()==1&&report.GetProperty("loops").GetInt32()==1,"active loop");
    }
    Console.WriteLine("PASS local and Drive motion, orphan filtering, bitstream preservation and fallback");
    if(args is ["--verify-wallpapers",var path]){
        Check(Path.IsPathFullyQualified(path)&&Path.GetFileName(path)=="Wallpapers","expected Wallpapers folder");
        var roll=new PhotoRoll(camera.Parent!.FullName,path,Environment.GetEnvironmentVariable("XENEON_TEST_LOOPS"));
        var source=roll.Sources().Single(s=>s.Key==PhotoRoll.GoogleKey);
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        roll.Scan(source,stop.Token);
        Check(roll.Total>0,"empty");
        int decoded=0,frames=0,animations=0;
        while(decoded<roll.Total){
            var frame=await roll.Frame(frames++==0?0:1,stop.Token);
            Check(frame.Pictures.Length>0&&roll.Skipped==0,"unreadable picture");
            animations+=frame.Pictures.Count(url=>url.StartsWith("data:image/webp;base64,",StringComparison.Ordinal));
            decoded+=frame.Pictures.Length;
        }
        Check(animations==roll.Loops,"all matching loops displayed");
        Console.WriteLine($"PASS decoded {decoded} images in {frames} frames, {animations} loops, {roll.Skipped} skipped");
    }
}finally{
    root.Delete(true);
}
