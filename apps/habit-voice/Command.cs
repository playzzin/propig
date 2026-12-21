using System.Text.Json;

sealed class Command:IDisposable
{
    // Keep the long-command and call-name decoders independent. In a single
    // graph, short Korean syllables compete with the existing start/stop verb.
    const string LongGrammar="""
    ["SKYDIVE 시작","SKYDIVE 종료","SKYDIVE 켜 줘","SKYDIVE 꺼 줘","SKYDIVE 켜줘","SKYDIVE 중지","SKYDIVE 실행",
     "스카이 시작","스카이 종료","컴퓨터","텔레비전","오늘 날씨","우리 집","음성 비서","<UNK>"]
    """;
    const string Grammar="""
    ["SKYDIVE 시작","SKYDIVE 종료","SKYDIVE 켜 줘","SKYDIVE 꺼 줘","SKYDIVE 켜줘","SKYDIVE 중지","SKYDIVE 실행",
     "스카이 시작","스카이 종료","컴퓨터","텔레비전","오늘 날씨","우리 집","음성 비서",
     "자비스","자비스 그만","그만","자비","자비스 처럼","자비스 말고","하지 마","취소","지금 안 돼","<UNK>"]
    """;
    // A bare local call has its own intent. Never promote a legacy or remote start to a voice gesture.
    internal const int Call = 3;
    readonly Speech full, wake;
    readonly byte[] ring=new byte[128000];
    int offset;
    int quietSamples;
    double loudest;

    // Some single-word Korean utterances never produce Vosk's end-of-speech
    // event. Wait for a pause so the second word of a stop is not cut off.
    bool EndOfSpeech(ReadOnlySpan<byte> data)
    {
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(data);
        double energy = 0;
        foreach (var sample in samples) energy += (double)sample * sample;
        double rms = Math.Sqrt(energy / samples.Length);
        loudest = Math.Max(rms, loudest * 0.97);
        if (rms > Math.Max(65, loudest * 0.10)) quietSamples = 0;
        else if (loudest > 100) quietSamples += samples.Length;
        return quietSamples >= 11200;
    }
    public Command(string directory)
    {
        string path=Path.Combine(directory,"vosk-model-small-ko-0.22");
        full=new Speech(path,LongGrammar);
        try { wake=new Speech(path,Grammar,full); }
        catch { full.Dispose(); throw; }
    }
    public int Push(byte[] bytes,int size,Action? unclear=null){
        if(size<=0||size>ring.Length)return 0;
        if(offset+size>ring.Length){
            int saved=ring.Length-size;
            Buffer.BlockCopy(ring,offset-saved,ring,0,saved);offset=saved;
        }
        Buffer.BlockCopy(bytes,0,ring,offset,size);offset+=size;
        var text=full.Read(bytes,size);
        var shortText=wake.Read(bytes,size,EndOfSpeech(bytes.AsSpan(0,size)));
        if(shortText!=null){quietSamples=0;loudest=0;}
        int named=Match(wake,shortText,true,unclear);
        int legacy=Match(full,text,false,unclear);
        if (named == 1) return legacy == 0 ? Call : 0;
        return named==0 ? legacy : legacy==0 || named==legacy ? named : 0;
    }

    int Match(Speech model,string? text,bool shortName,Action? unclear)
    {
        if(text==null)return 0;
        {
            using var doc=JsonDocument.Parse(text);
            var root=doc.RootElement;
            var phrase=root.GetProperty("text").GetString();
            if(phrase==null || !phrase.StartsWith(shortName ? "자비스" : "SKYDIVE ",StringComparison.Ordinal))return 0;
            int Reject(){unclear?.Invoke();return 0;}
            var code=phrase switch{"자비스" or "SKYDIVE 시작"=>1,"자비스 그만" or "SKYDIVE 종료"=>2,_=>0};
            bool nameOnly=phrase=="자비스";
            int last=nameOnly?0:1;
            if(code==0||!root.TryGetProperty("result",out var words)||words.GetArrayLength()!=last+1)return Reject();
            if(words[0].GetProperty("conf").GetDouble()<(nameOnly?0.95:0.9) ||
                words[last].GetProperty("conf").GetDouble()<0.8)return Reject();
            double span=words[last].GetProperty("end").GetDouble()-words[0].GetProperty("start").GetDouble();
            if(nameOnly ? span is <.30 or >1.35 : span is <.58 or >3.0)return Reject();
            int count=Math.Min(offset,((int)((span+1.15)*16000))*2);
            var check=new byte[count];
            Buffer.BlockCopy(ring,offset-count,check,0,count);
            try{return model.Confirm(check,count,phrase)?code:Reject();}
            finally{Array.Clear(check);}
        }
    }
    public void Dispose(){wake.Dispose();full.Dispose();Array.Clear(ring);}
}
