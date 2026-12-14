using System.Net;
using ProPig.Habits;
using Windows.Media.SpeechRecognition;

internal static partial class LauncherFeatureChecks
{
    private sealed class FakeHome : HttpMessageHandler
    {
        internal int Reads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            if(request.Method!=HttpMethod.Get || request.RequestUri!.AbsolutePath!="/api/states/light.test") throw new Exception();
            Reads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content=new StringContent("""{"entity_id":"light.test","state":"off"}""") });
        }
    }
    private static async Task HomeVoice()
    {
        VoiceChoice[] choices=[new(new("1","작업",[]),"청연 개발 환경"),new(new("2","영상 작업",[]),"편집"),
            new(new("3","AI 회의",[]),"편집")];
        Pass(VoiceChoice.Match(choices,"청연 개발 환경 열어").Single().Button.Id=="1" &&
            VoiceChoice.Match(choices,"영상 작업 시작").Single().Button.Id=="2" &&
            VoiceChoice.Match(choices,"AI 회의 열어").Single().Button.Id=="3","Korean command and alias matching");
        Pass(VoiceChoice.Match(choices,"편집").Length==2 &&
            VoiceChoice.NeedsChoice(1,SpeechRecognitionConfidence.Low) && VoiceChoice.NeedsChoice(2,SpeechRecognitionConfidence.High) &&
            VoiceChoice.Match(choices,"배포 승인").Length==0,"ambiguous, low confidence and unregistered commands");
        var cfg=new HomeSettings("https://fixture.invalid",["light.test","sensor.fixture"]);
        var fake=new FakeHome();
        using var client=new HttpClient(fake);
        var state=await cfg.Query(client,"light.test","fixture",default);
        Pass(state.State=="off" && state.Checked<=DateTimeOffset.Now && !cfg.CanControl("light.test",true,false) &&
            !cfg.CanControl("light.test",false,true) && !cfg.CanControl("sensor.fixture",true,true) &&
            cfg.CanControl("light.test",true,true),"allowlist status and light-only confirmation gate");
        foreach(var entity in new[]{"light.other","light.test"})
        {
            try { await cfg.Query(client,entity,"fixture",default,true); throw new Exception(); }
            catch(InvalidOperationException) {}
        }
        Pass(fake.Reads==1,"no device control requests");
    }
}
