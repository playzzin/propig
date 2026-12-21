using System.Text.Json;

sealed class Command:IDisposable
{
    const string Grammar="""
    ["SKYDIVE 시작","SKYDIVE 종료","SKYDIVE 켜 줘","SKYDIVE 꺼 줘","SKYDIVE 켜줘","SKYDIVE 중지","SKYDIVE 실행",
     "스카이 시작","스카이 종료","컴퓨터","텔레비전","오늘 날씨","우리 집","음성 비서","<UNK>"]
    """;
    readonly Speech model;
    readonly byte[] ring=new byte[128000];
    int offset;
    public Command(string directory)=>model=new Speech(Path.Combine(directory,"vosk-model-small-ko-0.22"),Grammar);
    public int Push(byte[] bytes,int size,Action? unclear=null){
        if(size<=0||size>ring.Length)return 0;
        if(offset+size>ring.Length){
            int saved=ring.Length-size;
            Buffer.BlockCopy(ring,offset-saved,ring,0,saved);offset=saved;
        }
        Buffer.BlockCopy(bytes,0,ring,offset,size);offset+=size;
        var text=model.Read(bytes,size);
        if(text==null)return 0;
        try{
            using var doc=JsonDocument.Parse(text);
            var root=doc.RootElement;
            var phrase=root.GetProperty("text").GetString();
            if(phrase==null||!phrase.StartsWith("SKYDIVE ",StringComparison.Ordinal))return 0;
            int Reject(){unclear?.Invoke();return 0;}
            var code=phrase switch{"SKYDIVE 시작"=>1,"SKYDIVE 종료"=>2,_=>0};
            if(code==0||!root.TryGetProperty("result",out var words)||words.GetArrayLength()!=2)return Reject();
            if(words[0].GetProperty("conf").GetDouble()<0.9 || words[1].GetProperty("conf").GetDouble()<0.8)return Reject();
            double span=words[1].GetProperty("end").GetDouble()-words[0].GetProperty("start").GetDouble();
            if(span<.58||span>3.0)return 0;
            int count=Math.Min(offset,((int)((span+1.15)*16000))*2);
            var check=new byte[count];
            Buffer.BlockCopy(ring,offset-count,check,0,count);
            try{return model.Confirm(check,count,phrase)?code:Reject();}
            finally{Array.Clear(check);}
        }finally{Array.Clear(ring);offset=0;}
    }
    public void Dispose(){model.Dispose();Array.Clear(ring);}
}
