using System.Windows;
using System.Windows.Controls;
using Windows.Media.SpeechRecognition;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed partial class LauncherPreferences
{
    public Dictionary<string,string>? VoiceNames { get; set; }
}

internal sealed record VoiceChoice(LauncherGroup Button,string? Alias)
{
    internal IEnumerable<string> Forms()
    {
        foreach(var label in new[]{Button.Name,Alias}.Where(v=>!string.IsNullOrWhiteSpace(v)).Distinct())
            foreach(var end in new[]{""," 열어"," 시작"," 실행"," 열어 줘"}) yield return label+end;
    }
    internal static VoiceChoice[] Match(VoiceChoice[] choices,string phrase)
    {
        static string Key(string text)=>string.Concat(text.TrimEnd('.','!','?').Where(c=>!char.IsWhiteSpace(c))).ToUpperInvariant();
        string key=Key(phrase);
        return choices.Where(c=>c.Forms().Any(f=>Key(f)==key)).ToArray();
    }
    internal static bool NeedsChoice(int count,SpeechRecognitionConfidence confidence)=>
        count!=1 || confidence is not (SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium);
    internal static async Task<SpeechRecognitionResult> Listen(VoiceChoice[] choices,CancellationToken stop)
    {
        using var speech=new SpeechRecognizer(new Windows.Globalization.Language("ko-KR"));
        speech.Constraints.Add(new SpeechRecognitionListConstraint(choices.SelectMany(c=>c.Forms()).Distinct().ToArray(),"launcher"));
        if((await speech.CompileConstraintsAsync().AsTask(stop)).Status!=SpeechRecognitionResultStatus.Success)
            throw new InvalidOperationException("한국어 음성 인식을 준비할 수 없습니다.");
        return await speech.RecognizeAsync().AsTask(stop);
    }
}

internal sealed partial class QuickLauncherView
{
    private void ShowVoice(At at)
    {
        if(!Valid(at)) return;
        var current=state!;
        var dialog=Dialog("음성으로 찾기",495,514,Window.GetWindow(this));
        var body=Body(dialog);
        var prefs=LauncherPreferences.For(store);
        var groups=current.Groups.Where(g=>g.Items.Count>0).ToArray();
        string Key(LauncherGroup g)=>current.ActiveProfileId+"/"+g.Id;
        VoiceChoice[] Choices()=>groups.Select(g=>new VoiceChoice(g,prefs.VoiceNames?.GetValueOrDefault(Key(g)))).ToArray();
        var phrase=Input("직접 입력하거나 말하기","",96);
        phrase.Width=264;
        var message=Text("버튼을 누르고 한 번 말하세요. 실행할 항목은 직접 확인합니다.",true);
        var list=new StackPanel();
        var mic=Action("눌러서 말하기",()=>{},true);
        var cancel=Action("중단",()=>{});
        cancel.IsEnabled=false;
        CancellationTokenSource? live=null;
        var alias=Input("이 버튼을 부를 별칭","",48);
        var select=LauncherTools.Pick("등록된 버튼",groups.Select(g=>$"{g.Slot+1} · {g.Name}"));
        void SyncName()=>alias.Text=select.SelectedIndex<0?"":prefs.VoiceNames?.GetValueOrDefault(Key(groups[select.SelectedIndex]))??"";
        select.SelectionChanged+=(_,_)=>SyncName();
        SyncName();
        body.Children.Add(Text("한국어 음성 명령",false,17));
        body.Children.Add(Row(mic,cancel));
        body.Children.Add(message);
        body.Children.Add(Row(phrase,Action("찾기",()=>Find(SpeechRecognitionConfidence.Low))));
        body.Children.Add(list);
        body.Children.Add(Text("버튼 이름과 함께 사용할 별칭",true));
        body.Children.Add(Row(select,alias,Action("저장",()=>
        {
            if(!Valid(at) || select.SelectedIndex<0) return;
            string name=alias.Text.Trim(),key=Key(groups[select.SelectedIndex]);
            if(name.Length>0 && !GeuttunDeckTargets.ValidLabel(name)) throw new ArgumentException("별칭을 확인하세요.");
            prefs=LauncherPreferences.For(store,p=>
            {
                p.VoiceNames??=[];
                if(name.Length>0) p.VoiceNames[key]=name;else p.VoiceNames.Remove(key);
            });
            message.Text="별칭을 저장했습니다.";
        })));
        void Find(SpeechRecognitionConfidence confidence)
        {
            if(!Valid(at)) return;
            list.Children.Clear();
            var candidates=VoiceChoice.Match(Choices(),phrase.Text);
            message.Text=candidates.Length==0?"일치하는 버튼이 없습니다. 이름이나 별칭을 확인하세요.":
                VoiceChoice.NeedsChoice(candidates.Length,confidence)?"실행할 버튼을 직접 선택하세요.":"실행 대상을 확인하세요.";
            foreach(var c in candidates)
            {
                var row=c.Button;
                var run=Action($"{row.Slot+1} · {row.Name} 열기",()=>
                {
                    if(!Valid(at) || live!=null || !dialog.IsVisible) return;
                    dialog.Close();
                    _=Run(at,row.Id,null);
                });
                list.Children.Add(run);
                list.Children.Add(Text(string.Join(" · ",row.Items.Select(i=>i.Title)),true,11));
            }
        }
        phrase.TextChanged+=(_,_)=>list.Children.Clear();
        mic.IsEnabled=groups.Length>0;
        cancel.Click+=(_,_)=>live?.Cancel();
        mic.Click+=async (_,_) =>
        {
            if(live!=null || !Valid(at)) return;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            live=timeout;
            mic.IsEnabled=false;cancel.IsEnabled=true;
            list.Children.Clear();
            message.Text="듣고 있어요…";
            try
            {
                var result=await VoiceChoice.Listen(Choices(),timeout.Token);
                if(timeout.IsCancellationRequested || !Valid(at) || !dialog.IsVisible) return;
                if(result.Status!=SpeechRecognitionResultStatus.Success) { message.Text="인식하지 못했습니다. 다시 말하거나 입력하세요.";return; }
                phrase.Text=result.Text;
                Find(result.Confidence);
            }
            catch(OperationCanceledException) { message.Text="음성 인식을 중단했습니다."; }
            catch(Exception e) when(e is not OutOfMemoryException)
            { message.Text="마이크 권한 또는 한국어 음성 인식을 확인하세요. 직접 입력할 수도 있습니다."; }
            finally { live=null;mic.IsEnabled=true;cancel.IsEnabled=false; }
        };
        dialog.Closed+=(_,_)=>live?.Cancel();
        dialog.ShowDialog();
    }
}
