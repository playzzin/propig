using System.Buffers.Binary;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
namespace XeneonDashboard;

// Leave synchronization to the desktop clients. Only read actual pixels
// of a small batch, on a worker, as the album advances.
internal sealed record AlbumLoop(string Path,long Modified,long Bytes);
internal sealed record PhotoFile(string Path, long Modified, long Bytes,AlbumLoop? Loop=null);
internal sealed record PhotoSource(string Key, string Label, string[] Folders, bool Recursive=false);
internal sealed record AlbumFrame(string Shape,string[] Pictures);

internal sealed class PhotoRoll(string pictures,string? wallpapers=null,string? localLoops=null)
{
    public const string GoogleKey="google-wallpapers";
    static readonly HashSet<string> formats=new(StringComparer.OrdinalIgnoreCase)
        {".jpg",".jpeg",".png",".webp",".heic",".heif",".avif",".bmp",".tif",".tiff"};
    static bool Ordinary(FileSystemInfo f) =>
        (f.Attributes & (FileAttributes.Hidden|FileAttributes.System))==0 &&
        (!f.Attributes.HasFlag(FileAttributes.ReparsePoint)||f.LinkTarget is null);
    public PhotoSource[] Sources()
    {
        string camera=Path.Combine(pictures,"Camera Roll");
        string galaxy=Path.Combine(pictures,"Samsung Gallery","DCIM","Camera");
        List<PhotoSource> sources=[
            new("*","카메라 전체",[galaxy,camera],true),
            new("sg","삼성 갤러리",[galaxy],true),new("cr","카메라 롤",[camera],true),
            new("dir","사진 폴더 바로 아래",[pictures])];
        if(wallpapers!=null)
            sources.Insert(0,new(GoogleKey,"Wallpapers",wallpapers.Length==0?[]:[wallpapers]));
        try{
            var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
                "Camera Roll","Samsung Gallery","Screenshots","스크린샷","Saved Pictures","화면 캡처"};
            if(Directory.Exists(pictures)){
                foreach(var d in new DirectoryInfo(pictures).EnumerateDirectories().OrderBy(d=>d.Name)){
                    if(Ordinary(d)&&!reserved.Contains(d.Name))
                        sources.Add(new("sub/"+d.Name,d.Name,[d.FullName],true));
                }
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        return sources.ToArray();
    }

    readonly List<PhotoFile> unused=[];
    readonly List<List<PhotoFile>> groups=[];
    readonly Dictionary<PhotoFile,(string Shape,string Url)> cache=[];
    readonly Queue<PhotoFile> order=[];
    List<PhotoFile> original=[];
    int at=-1;
    public int Total => original.Count;
    public int Loops => original.Count(f=>f.Loop!=null);
    public int Skipped {get;private set;}
    public string Key {get;private set;}="";
    public bool Available {get;private set;}
    // Each original controls its own album slot. Keep its order and never add
    // orphan animations or enumerate arbitrary subfolders in Google Drive.
    static void ReadLoops(DirectoryInfo folder,Dictionary<string,AlbumLoop> result,CancellationToken stop)
    {
        try{
            if(!folder.Exists||!Ordinary(folder))return;
            foreach(var file in folder.EnumerateFiles("*.webp")){
                stop.ThrowIfCancellationRequested();
                if(Ordinary(file)&&file.Length is >=48 and <=16_000_000)
                    result[Path.GetFileNameWithoutExtension(file.Name)]=new(file.FullName,file.LastWriteTimeUtc.Ticks,file.Length);
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    public bool Scan(PhotoSource source, CancellationToken stop, bool force=false)
    {
        List<PhotoFile> list=[];
        bool available=false;
        var todo=new Stack<(string Path,int Depth)>(source.Folders.Select(s=>(s,0)));
        while(todo.TryPop(out var item)){
            stop.ThrowIfCancellationRequested();
            var dir=new DirectoryInfo(item.Path);
            try{
                if(!dir.Exists||!Ordinary(dir))continue;
                available=true;
                Dictionary<string,AlbumLoop>? loops=null;
                if(source.Key==GoogleKey){
                    loops=new(StringComparer.OrdinalIgnoreCase);
                    ReadLoops(new DirectoryInfo(Path.Combine(dir.FullName,"XENEON EDGE")),loops,stop);
                    if(localLoops!=null)ReadLoops(new DirectoryInfo(localLoops),loops,stop);
                }
                foreach(var entry in dir.EnumerateFileSystemInfos()){
                    stop.ThrowIfCancellationRequested();
                    if(!Ordinary(entry))continue;
                    if(entry is DirectoryInfo child&&source.Recursive&&item.Depth<12)
                        todo.Push((child.FullName,item.Depth+1));
                    if(entry is FileInfo f && formats.Contains(f.Extension) && f.Length is >0 and <= 100_000_000){
                        var loop=loops?.GetValueOrDefault(Path.GetFileNameWithoutExtension(f.Name));
                        if(loop!=null&&loop.Modified<f.LastWriteTimeUtc.Ticks)loop=null;
                        list.Add(new(f.FullName,f.LastWriteTimeUtc.Ticks,f.Length,loop));
                    }
                }
            }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
        }
        list=list.OrderByDescending(f=>f.Modified).ThenBy(f=>f.Path,StringComparer.OrdinalIgnoreCase).ToList();
        var changed=Key!=source.Key||available!=Available||!original.SequenceEqual(list);
        if(!changed&&!force)return false;
        if(Key!=source.Key||force){cache.Clear();order.Clear();}
        original=list;
        Key=source.Key;Available=available;
        groups.Clear();at=-1;unused.Clear();unused.AddRange(list);Skipped=0;
        return true;
    }

    // Keep the animated WebP bitstream intact. The normal WIC path intentionally
    // converts a single still to JPEG and would discard the remaining frames.
    static int Dimension(ReadOnlySpan<byte> data,int offset) =>
        1+(int)(BinaryPrimitives.ReadUInt32LittleEndian(data[offset..])&0xffffff);
    static string Layout(double ratio)=>ratio>=2.1?"wide":ratio>=1?"pair":"trio";
    internal static bool IsLoop(ReadOnlySpan<byte> data)
    {
        if(data.Length<48 || !data.StartsWith("RIFF"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[4..])!=data.Length-8 ||
            !data[8..].StartsWith("WEBPVP8X"u8) || (data[20]&2)==0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[16..])!=10 ||
            Dimension(data,24) is <320 or >2560 || Dimension(data,27) is <180 or >1440)return false;
        int frames=0;
        bool animation=false;
        for(int at=12;at<data.Length;){
            if(data.Length-at<8)return false;
            var chunk=data[at..];
            uint size=BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if(size>chunk.Length-8)return false;
            if(chunk.StartsWith("ANIM"u8)&&size==6)animation=true;
            if(chunk.StartsWith("ANMF"u8)){
                if(!animation||size<24||++frames>60)return false;
            }
            at+=8+(int)size+(int)(size%2);
            if(at>data.Length)return false;
        }
        return frames>1;
    }
    static async Task<(string Shape,string Url)> ReadPhoto(PhotoFile file,CancellationToken stop)
    {
        if(file.Loop is {} loop){
            try{
                await using var inputLoop=new FileStream(loop.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,true);
                if(inputLoop.Length==loop.Bytes){
                    var data=new byte[checked((int)loop.Bytes)];
                    await inputLoop.ReadExactlyAsync(data,stop);
                    if(IsLoop(data)){
                        var layout=Layout((double)Dimension(data,24)/Dimension(data,27));
                        return (layout,"data:image/webp;base64,"+Convert.ToBase64String(data));
                    }
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
        using var stream=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,true);
        using var input=stream.AsRandomAccessStream();
        var decoder=await BitmapDecoder.CreateAsync(input).AsTask(stop);
        if(decoder.PixelWidth==0||decoder.PixelHeight==0||(long)decoder.PixelWidth*decoder.PixelHeight>160_000_000)
            throw new InvalidDataException("Invalid dimensions");
        double ratio=(double)decoder.OrientedPixelWidth/decoder.OrientedPixelHeight;
        var shape=Layout(ratio);
        double scale=Math.Min(1,Math.Min(2490.0/decoder.OrientedPixelWidth,900.0/decoder.OrientedPixelHeight));
        var transform=new BitmapTransform{
            ScaledWidth=(uint)Math.Max(1,Math.Round(decoder.PixelWidth*scale)),
            ScaledHeight=(uint)Math.Max(1,Math.Round(decoder.PixelHeight*scale)),
            InterpolationMode=BitmapInterpolationMode.Fant};
        var pixels=await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,transform,
            ExifOrientationMode.RespectExifOrientation,ColorManagementMode.ColorManageToSRgb).AsTask(stop);
        var bytes=pixels.DetachPixelData();
        uint w=transform.ScaledWidth,h=transform.ScaledHeight;
        if(decoder.PixelWidth!=decoder.OrientedPixelWidth)(w,h)=(h,w);
        using var output=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId,output).AsTask(stop);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,w,h,96,96,bytes);
        await encoder.FlushAsync().AsTask(stop);
        output.Seek(0);
        using var reader=new DataReader(output.GetInputStreamAt(0));
        var result=new byte[checked((int)output.Size)];
        await reader.LoadAsync((uint)result.Length).AsTask(stop);
        reader.ReadBytes(result);
        return (shape,"data:image/jpeg;base64,"+Convert.ToBase64String(result));
    }

    async Task<(string Shape,string Url)?> Fetch(PhotoFile f,CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if(cache.TryGetValue(f,out var hit))return hit;
        try{
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            var decoded=await ReadPhoto(f,limit.Token);
            stop.ThrowIfCancellationRequested();
            while(order.Count>=10)cache.Remove(order.Dequeue());
            cache[f]=decoded;order.Enqueue(f);
            return decoded;
        }
        catch(Exception){stop.ThrowIfCancellationRequested();return null;}
    }

    // Grow the history from either end, leaving mismatched orientations
    // in the queue. Never hydrate a whole cloud folder to find a match.
    async Task<List<PhotoFile>> Group(bool reverse,CancellationToken stop)
    {
        List<PhotoFile> picked=[];List<PhotoFile> failed=[];
        string? shape=null;
        var pool=reverse?unused.AsEnumerable().Reverse():unused.AsEnumerable();
        foreach(var f in pool.Take(6)){
            var img=await Fetch(f,stop);
            if(img is null){failed.Add(f);if(failed.Count==3)break;continue;}
            shape??=img.Value.Shape;
            if(img.Value.Shape!=shape)continue;
            picked.Add(f);
            if(picked.Count==(shape=="wide"?1:shape=="pair"?2:3))break;
        }
        stop.ThrowIfCancellationRequested();
        foreach(var f in failed)unused.Remove(f);
        Skipped+=failed.Count;
        foreach(var f in picked)unused.Remove(f);
        return picked;
    }
    public async Task<AlbumFrame> Frame(int step,CancellationToken stop,bool preview=false)
    {
        if(at<0||step!=0){
            int next=at<0?0:at+step;
            if((next<0||next>=groups.Count)&&unused.Count>0){
                var batch=await Group(next<0,stop);
                if(batch.Count>0){
                    if(next<0){groups.Insert(0,batch);at++;next=0;}
                    else groups.Add(batch);
                }
            }
            if(groups.Count==0)return new("empty",[]);
            int pos=(next+groups.Count)%groups.Count;
            if(preview&&at>=0){
                foreach(var f in groups[pos])await Fetch(f,stop);
                return new("preview",[]);
            }
            at=pos;
        }
        string shape="empty";List<string> urls=[];
        foreach(var f in groups[at]){
            var value=await Fetch(f,stop);
            if(value is {} img){shape=img.Shape;urls.Add(img.Url);}
        }
        return new(shape,urls.ToArray());
    }
}
