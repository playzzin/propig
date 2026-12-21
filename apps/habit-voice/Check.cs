using NAudio.Wave;
static class Check
{
    public static int Verify(string root){
        using var listener=new Command(root);
        var names=Directory.GetFiles(Path.Combine(root,"samples"),"*.wav").Order().ToArray();
        if(names.Length!=60)return 5;
        var codes=new List<string>();
        foreach(var path in names){
            using var w=new WaveFileReader(path);
            if(w.WaveFormat.SampleRate!=16000||w.WaveFormat.Channels!=1)throw new Exception("sample format");
            var b=new byte[((w.Length+3199)/3200+20)*3200];
            w.ReadExactly(b,3200,(int)w.Length);
            var chunk=new byte[3200];
            int expected=Path.GetFileName(path).Split('-')[0] switch{"2"=>1,"3"=>2,_=>0};
            var got=new List<int>();
            for(int i=0;i<b.Length;i+=chunk.Length){
                Buffer.BlockCopy(b,i,chunk,0,chunk.Length);
                var q=listener.Push(chunk,chunk.Length);
                if(q!=0)got.Add(q);
            }
            codes.Add(Path.GetFileNameWithoutExtension(path)+" "+expected+" "+(got.Count==0?"0":string.Join(",",got)));
        }
        File.WriteAllLines(Path.Combine(root,"verified.txt"),codes);
        return codes.Any(s=>s.Split(' ')[1]!=s.Split(' ')[2])?3:0;
    }
}
