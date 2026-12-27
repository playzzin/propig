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
    // A bare local call has its own intent. Whether a start may share the screen and the voice is up to the settings.
    internal const int Call = 3;
    // "스카이다이브" alone, and with 실행. 켜 줘 and 꺼 줘 sound too alike for a
    // PC microphone, so they only compete in the grammar below. Both decoders above must
    // report the same intent, then this grammar of sound-alikes must agree too.
    const string NameGrammar="""
    ["SKYDIVE","SKYDIVE 켜 줘","SKYDIVE 켜줘","SKYDIVE 실행","SKYDIVE 꺼 줘","SKYDIVE 중지",
     "스카이다이빙","스카이다이빙 켜 줘","스카이라이프","스카이 라이프","스카이","서비스","구글 드라이브",
     "스카이 닫아","스카이 열어","닫아","열어","자비스","자비스 가","하드 드라이브","드라이브","하이파이브","나이스 다이브","나이스","라이브 방송","스타벅스","뭐야",
     "하지 마","말고","처럼","가","를","는","라고","좋아","<UNK>"]
    """;
    readonly Speech full, wake, names;
    readonly record struct Heard(long At,int Code,bool Bare,double Span);
    Heard? longName, shortName;
    long clock;
    static int Intent(string phrase)=>phrase switch
    {
        "SKYDIVE" or "SKYDIVE 실행" => 1,
        _ => 0
    };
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
        try { names=new Speech(path,NameGrammar,full); }
        catch { wake.Dispose(); full.Dispose(); throw; }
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
        int code = named == 1 ? (legacy == 0 ? Call : 0)
            : named==0 ? legacy : legacy==0 || named==legacy ? named : 0;
        clock+=size/32;
        if (code != 0) { longName=shortName=null; return code; }
        Note(text,ref longName);
        Note(shortText,ref shortName);
        return Named();
    }

    void Note(string? text,ref Heard? slot)
    {
        if(text==null)return;
        using var doc=JsonDocument.Parse(text);
        var phrase=doc.RootElement.GetProperty("text").GetString();
        if(string.IsNullOrEmpty(phrase))return;
        int code=Intent(phrase);
        double span=0;
        bool bare=phrase=="SKYDIVE";
        if(code!=0 && doc.RootElement.TryGetProperty("result",out var words) && words.GetArrayLength()>0)
        {
            var first=words[0];
            var last=words[words.GetArrayLength()-1];
            span=last.GetProperty("end").GetDouble()-first.GetProperty("start").GetDouble();
            if(first.GetProperty("conf").GetDouble()<.7 || last.GetProperty("conf").GetDouble()<.45 ||
                (bare ? span is <.45 or >1.6 : span is <.58 or >3.0))code=0;
        }
        else code=0;
        slot=new(clock,code,bare,span);
    }

    int Named()
    {
        if(longName is not { } a || shortName is not { } b)return 0;
        long gap=Math.Abs(a.At-b.At);
        if(a.Code==0 || a.Code!=b.Code || a.Bare!=b.Bare || gap>1500)return 0;
        longName=shortName=null;
        int count=Math.Min(offset,(int)((Math.Max(a.Span,b.Span)+1.55+gap/1000.0)*16000)*2);
        var check=new byte[count];
        Buffer.BlockCopy(ring,offset-count,check,0,count);
        try
        {
            var phrase=names.Hear(check,count);
            return phrase!=null && Intent(phrase)==a.Code && phrase=="SKYDIVE"==a.Bare ? a.Code : 0;
        }
        finally{Array.Clear(check);}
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
    public void Dispose(){names.Dispose();wake.Dispose();full.Dispose();Array.Clear(ring);}
}
