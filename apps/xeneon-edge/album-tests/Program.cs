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
    if(args is ["--verify-wallpapers",var path]){
        Check(Path.IsPathFullyQualified(path)&&Path.GetFileName(path)=="Wallpapers","expected Wallpapers folder");
        var roll=new PhotoRoll(camera.Parent!.FullName,path);
        var source=roll.Sources().Single(s=>s.Key==PhotoRoll.GoogleKey);
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        roll.Scan(source,stop.Token);
        Check(roll.Total>0,"empty");
        int decoded=0,frames=0;
        while(decoded<roll.Total){
            var frame=await roll.Frame(frames++==0?0:1,stop.Token);
            Check(frame.Pictures.Length>0&&roll.Skipped==0,"unreadable picture");
            decoded+=frame.Pictures.Length;
        }
        Console.WriteLine($"PASS decoded {decoded} images in {frames} frames, {roll.Skipped} skipped");
    }
}finally{
    root.Delete(true);
}
