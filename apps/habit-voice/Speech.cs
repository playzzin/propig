using System.Runtime.InteropServices;
using System.Text.Json;

sealed class Speech:IDisposable
{
    const string D="libvosk";
    [DllImport(D)] static extern void vosk_set_log_level(int n);
    [DllImport(D)] static extern IntPtr vosk_model_new([MarshalAs(UnmanagedType.LPUTF8Str)]string file);
    [DllImport(D)] static extern IntPtr vosk_recognizer_new_grm(IntPtr model,float rate,[MarshalAs(UnmanagedType.LPUTF8Str)]string words);
    [DllImport(D)] static extern void vosk_model_free(IntPtr model);
    // Give the verification pass acoustic competitors for both the product
    // and the verb. Only an exact match to the first pass can trigger an action.
    const string VerificationGrammar = """
    ["SKYDIVE 시작","SKYDIVE 종료","스카이다이빙 시작","스카이다이빙 종료","스카이","하이파이브","아이",
     "시작","종료","정지","시작 하지 마","종료 하지 마","시작 말고","종료 말고","컴퓨터","열어",
     "꺼 줘","켜 줘","취소","실행","중지","음성 비서","자비스","자비스 그만","그만","서비스","자비",
     "아비스","장비","차비스","자비스 처럼","자비스 그만 하지 마","자비스 말고","지금","안 돼","가","를","는","라고","<UNK>"]
    """;
    const string LongVerificationGrammar = """
    ["SKYDIVE 시작","SKYDIVE 종료","스카이다이빙 시작","스카이다이빙 종료","스카이","하이파이브","아이",
     "시작","종료","정지","시작 하지 마","종료 하지 마","시작 말고","종료 말고","컴퓨터","열어",
     "꺼 줘","켜 줘","취소","실행","중지","음성 비서","<UNK>"]
    """;
    readonly bool ownsModel;
    [DllImport(D)] static extern void vosk_recognizer_free(IntPtr rec);
    [DllImport(D)] static extern int vosk_recognizer_accept_waveform(IntPtr rec,byte[] buf,int size);
    [DllImport(D)] static extern IntPtr vosk_recognizer_partial_result(IntPtr rec);
    [DllImport(D)] static extern IntPtr vosk_recognizer_final_result(IntPtr rec);
    [DllImport(D)] static extern IntPtr vosk_recognizer_result(IntPtr rec);
    [DllImport(D)] static extern void vosk_recognizer_set_words(IntPtr rec,int yes);
    IntPtr m,rec,verifier;
    internal Speech(string dir,string grammar, Speech? shared=null){
        vosk_set_log_level(-1);
        ownsModel=shared==null;
        m=shared?.m??vosk_model_new(dir);
        if(m==0)throw new InvalidDataException();
        rec=vosk_recognizer_new_grm(m,16000,grammar);
        if(rec==0){Dispose();throw new InvalidDataException();}
        vosk_recognizer_set_words(rec,1);
    }
    internal bool Confirm(byte[] buffer,int len,string expected){
        if(verifier==0)verifier=vosk_recognizer_new_grm(m,16000,ownsModel?LongVerificationGrammar:VerificationGrammar);
        if(verifier==0||vosk_recognizer_accept_waveform(verifier,buffer,len)<0)return false;
        using var doc=JsonDocument.Parse(Marshal.PtrToStringUTF8(vosk_recognizer_final_result(verifier))!);
        string? text=doc.RootElement.GetProperty("text").GetString();
        return string.Equals(text, expected, StringComparison.Ordinal);
    }
    // One-shot reading of a finished phrase, for grammars given by the caller.
    internal string? Hear(byte[] buffer,int len){
        if(vosk_recognizer_accept_waveform(rec,buffer,len)<0)return null;
        using var doc=JsonDocument.Parse(Marshal.PtrToStringUTF8(vosk_recognizer_final_result(rec))!);
        return doc.RootElement.GetProperty("text").GetString();
    }
    internal string? Read(byte[] data,int len,bool final=false){
        var status=vosk_recognizer_accept_waveform(rec,data,len);
        if(status<0)throw new IOException();
        if(final && status==0)
        {
            var partial=Marshal.PtrToStringUTF8(vosk_recognizer_partial_result(rec));
            if(partial?.Contains("SKYDIVE",StringComparison.Ordinal)==true)return null;
        }
        if(!final&&status==0)return null;
        return Marshal.PtrToStringUTF8(final?vosk_recognizer_final_result(rec):vosk_recognizer_result(rec));
    }
    public void Dispose(){
        if(verifier!=0)vosk_recognizer_free(verifier);
        if(rec!=0)vosk_recognizer_free(rec);
        if(ownsModel && m!=0)vosk_model_free(m);
        rec=0;m=0;verifier=0;
    }
}
