using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;
namespace XeneonDashboard;

sealed class Spectrum
{
    // Only the default playback endpoint, never a recording endpoint. Emit 48 magnitudes.
    public record Bars(long stamp,int[] levels);
    public volatile Bars? Current;
    long total;
    public long Frames=>Interlocked.Read(ref total);
    WasapiLoopbackCapture? source;
    MMDevice? device;
    volatile bool ended;
    public bool Available=>source!=null&&!ended;
    public void EnsureOutput()
    {
        try{
            using var devices=new MMDeviceEnumerator();
            var output=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
            if(Available&&device?.ID==output.ID){output.Dispose();return;}
            Stop();
            device=output;
            var loop=source=new WasapiLoopbackCapture(output);
            var fmt=loop.WaveFormat;
            int stride=fmt.BlockAlign,channels=fmt.Channels,bits=fmt.BitsPerSample;
            bool fp=fmt.Encoding==WaveFormatEncoding.IeeeFloat||(bits==32&&fmt.Encoding==WaveFormatEncoding.Extensible);
            int hz=fmt.SampleRate;
            if(bits!=16&&bits!=32&&bits!=24){Stop();return;}
            long prior=0;
            var fft=new Complex[Size];
            loop.DataAvailable+=(_,e)=>{
                if(source!=loop||e.BytesRecorded<stride*64)return;
                var tick=Environment.TickCount64;
                if(tick-prior<42)return;
                prior=tick;
                try{
                    int count=e.BytesRecorded/stride;
                    int frames=Math.Min(Size,count);
                    int start=(count-frames)*stride;
                    var buf=e.Buffer;
                    float Sample(int k)=>bits switch {
                        16=>BitConverter.ToInt16(buf,k)/32768f,
                        24=>((buf[k]<<8)|(buf[k+1]<<16)|(buf[k+2]<<24))/2147483648f,
                        _=>fp?BitConverter.ToSingle(buf,k):BitConverter.ToInt32(buf,k)/2147483648f
                    };
                    for(int j=0;j<frames;j++){
                        int n=start+j*stride;
                        float x=Sample(n);
                        if(channels>=2)x=(x+Sample(n+bits/8))*.5f;
                        fft[j].X=x*Window[frames==Size?j:(int)((long)j*Size/frames)];fft[j].Y=0;
                    }
                    Array.Clear(fft,frames,Size-frames);
                    var bars=Analyse(fft,hz);
                    if(source==loop)Current=new Bars(Interlocked.Increment(ref total),bars);
                }finally{Array.Clear(fft);}
            };
            loop.RecordingStopped+=(_,_)=>{if(source==loop)ended=true;};
            ended=false;
            loop.StartRecording();
        }catch{Stop();}
    }
    public const int Size=4096;
    static readonly float[] Window=Enumerable.Range(0,Size).Select(i=>(float)FastFourierTransform.HannWindow(i,Size)).ToArray();
    internal static int[] Analyse(Complex[] fft,int sampleRate)
    {
        FastFourierTransform.FFT(true,12,fft);
        int[] bars=new int[48];
        int Bin(int i)=>Math.Clamp((int)Math.Round(38*Math.Pow(15500d/38,i/48d)*Size/sampleRate),1,Size/2-1);
        for(int b=0;b<bars.Length;b++){
            int first=Bin(b),end=Math.Max(first+1,Bin(b+1));
            double power=0;
            for(int k=first;k<end;k++){
                float re=fft[k].X,im=fft[k].Y;
                power=Math.Max(power,re*re+im*im);
            }
            double db=10*Math.Log10(power+1e-12);
            bars[b]=(int)Math.Clamp((db+79+b*.18)*1.65,0,100);
        }
        return bars;
    }
    public void Stop()
    {
        var loop=source;source=null;
        try{loop?.StopRecording();}catch{}
        try{loop?.Dispose();}catch{}
        try{device?.Dispose();}catch{}
        device=null;Current=null;
    }
}