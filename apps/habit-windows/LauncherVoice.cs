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
            {
                foreach(var end in new[]{""," 열어"," 시작"," 실행"," 열어 줘"}) yield return label+end;
                if(Button.Workspace!=null)
                    foreach(var end in new[]{" 환경 열어"," 환경 열어 줘"," 작업 환경 열어"}) yield return label+end;
            }
    }
    private static string Key(string text)=>string.Concat(text.TrimEnd('.','!','?').Where(c=>!char.IsWhiteSpace(c))).ToUpperInvariant();
    internal static bool AliasConflict(VoiceChoice[] choices,LauncherGroup button,string name,IEnumerable<string> pages)
    {
        if(name.Length==0) return false;
        var taken=choices.Where(c=>c.Button.Id!=button.Id).SelectMany(c=>c.Forms())
            .Concat(pages.Select(p=>"그뚠뎃 "+p+" 페이지 보여줘")).Append("방금 배치 되돌려")
            .Select(Key).ToHashSet();
        return Key(name).Length==0 || new VoiceChoice(button with { Name=name },null).Forms().Any(f=>taken.Contains(Key(f)));
    }
    internal static string Summary(LauncherGroup g)
    {
        string targets=g.Workspace is {} w ? string.Join(" · ",w.Seats.Select(s=>s?.Alias)
            .Append(w.Deck?.Alias).Where(a=>!string.IsNullOrWhiteSpace(a)).Distinct()) : "";
        return $"{g.Slot+1}번 버튼   ·   항목 {g.Items.Count}개"+(targets.Length==0?"":"   ·   "+targets);
    }

    internal static VoiceChoice[] Match(VoiceChoice[] choices,string phrase)
    {
        string key=Key(phrase);
        return choices.Where(c=>c.Forms().Any(f=>Key(f)==key)).ToArray();
    }
    internal static bool NeedsChoice(int count,SpeechRecognitionConfidence confidence)=>
        count!=1 || confidence is not (SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium);
    internal static async Task<SpeechRecognitionResult> Listen(VoiceChoice[] choices,CancellationToken stop,IEnumerable<string> pages)
    {
        using var speech=new SpeechRecognizer(new Windows.Globalization.Language("ko-KR"));
        speech.Constraints.Add(new SpeechRecognitionListConstraint(choices.SelectMany(c=>c.Forms()).Concat(pages).Append("방금 배치 되돌려").Distinct().ToArray(),"launcher"));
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
        var dialog=Dialog("자비스 · 음성으로 찾기",570,486,Window.GetWindow(this));
        var body=Body(dialog);
        var prefs=LauncherPreferences.For(store);
        var groups=current.Groups.Where(g=>g.Items.Count>0).ToArray();
        string Key(LauncherGroup g)=>current.ActiveProfileId+"/"+g.Id;
        VoiceChoice[] Choices()=>groups.Select(g=>new VoiceChoice(g,prefs.VoiceNames?.GetValueOrDefault(Key(g)))).ToArray();
        var commands=GeuttunCommand.Catalog(store,current,prefs);
        bool engine=GeuttunCommand.BundledHash!=null && System.IO.File.Exists(GeuttunCommand.Bundled);
        var phrase=Input("직접 입력하거나 말하기","",96);
        phrase.Width=264;
        var message=Text("찾은 항목을 직접 눌러야 실행됩니다.",true);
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
        body.Children.Add(Heading(engine?"자비스   ·   현재 프로필":"버튼 이름과 별칭 찾기"));
        var samples=Row(Text("예시",true));
        var find=Action("찾기",()=>{},true);
        bool canListen = false;
        find.IsDefault=true;
        find.Click+=async (_,_)=>await FindAsync(null);
        body.Children.Add(Row(phrase,find,mic,cancel));
        var speechHint = Text("한국어 음성 지원을 확인하고 있어요.", true, 12);
        body.Children.Add(speechHint);
        dialog.Loaded += async (_, _) =>
        {
            var supported = await Task.Run(LauncherDeviceCheck.SupportsKorean);
            if (!dialog.IsVisible || !Valid(at)) return;
            canListen = supported != false && (engine || groups.Length > 0);
            mic.IsEnabled = canListen && live == null;
            speechHint.Text = supported switch
            {
                false => "이 PC에는 한국어 명령 인식이 없어요. 이름을 입력하거나 아래 예시를 선택하세요.",
                null => "한국어 지원을 확인할 수 없어요. 직접 입력하거나 말하기를 시도하세요.",
                _ => canListen ? "" : "먼저 런처에 버튼을 등록하세요."
            };
            speechHint.Visibility = speechHint.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            mic.ToolTip = canListen ? "누른 뒤 한 번만 듣습니다." : speechHint.Text;
            ToolTipService.SetShowOnDisabled(mic, true);
        };
        void Example(string title,string command)
        {
            var b=Action(title,()=>{ if(live==null) {phrase.Text=command;phrase.Focus();phrase.SelectAll();} });
            b.ToolTip=command;
            samples.Children.Add(b);
        }
        if(groups.FirstOrDefault(g=>g.Workspace!=null) is {} work)
            Example("작업 환경",work.Name+" 환경 열어");
        if(groups.FirstOrDefault(g=>g.Workspace==null) is {} group)
            Example("실행 그룹",group.Name+" 열어");
        if(engine && commands.FirstOrDefault(c=>c.Kind=="page") is {} page)
            Example("페이지","그뚠뎃 "+page.Title+" 페이지 보여줘");
        if(engine) Example("되돌리기","방금 배치 되돌려");
        if(samples.Children.Count>1) body.Children.Add(samples);
        if(!engine) body.Children.Add(Text("명령 엔진 없이 런처 버튼을 찾습니다.",true));
        body.Children.Add(message);
        dialog.Loaded+=(_,_)=>phrase.Focus();
        body.Children.Add(list);
        body.Children.Add(Heading("내가 부를 이름"));
        body.Children.Add(Row(select,alias,Action("저장",()=>
        {
            if(!Valid(at) || live!=null || select.SelectedIndex<0) return;
            string name=alias.Text.Trim(),key=Key(groups[select.SelectedIndex]);
            if(name.Length>0 && !GeuttunDeckTargets.ValidLabel(name)) throw new ArgumentException("별칭을 확인하세요.");
            if(VoiceChoice.AliasConflict(Choices(),groups[select.SelectedIndex],name,
                commands.Where(c=>c.Kind=="page").Select(c=>c.Title)))
            {
                message.Text="다른 버튼이나 명령과 겹칩니다. 다른 별칭을 입력하세요.";
                alias.Focus();
                return;
            }
            prefs=LauncherPreferences.For(store,p=>
            {
                p.VoiceNames??=[];
                if(name.Length>0) p.VoiceNames[key]=name;else p.VoiceNames.Remove(key);
            });
            commands=GeuttunCommand.Catalog(store,current,prefs);
            list.Children.Clear();
            message.Text="별칭을 저장했습니다.";
        })));
        async Task FindAsync(SpeechRecognitionConfidence? confidence)
        {
            if(!Valid(at) || live!=null || !dialog.IsVisible) return;
            if(!engine) { Find(confidence??SpeechRecognitionConfidence.Low); return; }
            list.Children.Clear();
            using var stop=new CancellationTokenSource();
            live=stop;
            var text=phrase.Text;
            find.IsEnabled=mic.IsEnabled=false;
            samples.IsEnabled=false;
            message.Text="현재 프로필에서 찾는 중…";
            cancel.IsEnabled=true;
            try
            {
                var result=await GeuttunCommand.Interpret(text,commands,stop.Token);
                if(!Valid(at) || !dialog.IsVisible || text!=phrase.Text) return;
                if(stop.IsCancellationRequested) {message.Text="명령을 취소했습니다."; return;}
                message.Text=result.Message;
                if(result.Match is not {} command) return;
                if(confidence is {} score && VoiceChoice.NeedsChoice(1,score))
                    message.Text="인식이 불확실해요. 입력한 말과 대상을 확인하세요.";
                if(command.Kind=="undo" && !LauncherWorkspaceSession.CanUndo(store))
                { message.Text="이 계정에 되돌릴 배치가 없습니다."; return; }
                var label=command.Kind switch
                {
                    "undo"=>command.Title,
                    "page"=>"그뚠뎃 · "+command.Title+" 페이지 보기",
                    "workspace"=>command.Title+" · 작업 환경 복원",
                    _=>command.Title+" · 열기"
                };
                var candidate=new StackPanel();
                if(command.Kind is "group" or "workspace" && groups.FirstOrDefault(g=>g.Id==command.Id) is {} source)
                {
                    candidate.Children.Add(Text(VoiceChoice.Summary(source)));
                    candidate.Children.Add(Text(string.Join("  ·  ",source.Items.Select(i=>i.Title)),true,12));
                }
                candidate.Children.Add(Action(label,()=>
                {
                    if(!Valid(at) || !dialog.IsVisible || phrase.Text!=text || live!=null) return;
                    var next=store.Read();
                    var host=LauncherWorkspaceSession.Host;
                    if(next.Revision!=at.Revision || next.ActiveProfileId!=current.ActiveProfileId ||
                        host?.WorkspaceReady(store)!=true ||
                        command.Kind!="undo" && !GeuttunCommand.Catalog(store,next,LauncherPreferences.For(store)).Contains(command))
                        throw new InvalidOperationException("프로필이나 별칭이 바뀌었습니다. 다시 찾아 주세요.");
                    if(command.Kind=="undo" && !LauncherWorkspaceSession.CanUndo(store))
                    { message.Text="이 계정에 되돌릴 배치가 없습니다.";return; }
                    dialog.Close();
                    if(command.Kind=="page") host.ShowCommandPage(store,command);
                    else if(command.Kind=="undo") _=LauncherWorkspaceSession.Rearrange(store,true,()=>Valid(at));
                    else _=Run(at,command.Id,null);
                },true));
                list.Children.Add(Card(candidate));
            }
            finally {live=null;samples.IsEnabled=find.IsEnabled=true;mic.IsEnabled=canListen;cancel.IsEnabled=false;}
        }
        void Find(SpeechRecognitionConfidence confidence)
        {
            if(!Valid(at)) return;
            list.Children.Clear();
            var text=phrase.Text;
            var candidates=VoiceChoice.Match(Choices(),text);
            message.Text=candidates.Length==0?"일치하는 버튼이 없습니다. 이름이나 별칭을 확인하세요.":
                VoiceChoice.NeedsChoice(candidates.Length,confidence)?"실행할 버튼을 직접 선택하세요.":"실행 대상을 확인하세요.";
            foreach(var c in candidates)
            {
                var row=c.Button;
                var run=Action($"{row.Slot+1} · {row.Name} 열기",()=>
                {
                    if(!Valid(at) || live!=null || !dialog.IsVisible || phrase.Text!=text) return;
                    var now=store.Read();
                    if(now.Revision!=at.Revision || now.ActiveProfileId!=current.ActiveProfileId ||
                        LauncherPreferences.For(store).VoiceNames?.GetValueOrDefault(Key(row))!=c.Alias)
                        throw new InvalidOperationException("프로필이나 별칭이 바뀌었습니다. 다시 찾아 주세요.");
                    dialog.Close();
                    _=Run(at,row.Id,null);
                });
                var suggestion=new StackPanel();
                suggestion.Children.Add(Text(VoiceChoice.Summary(row)));
                suggestion.Children.Add(Text(string.Join(" · ",row.Items.Select(i=>i.Title)),true,12));
                suggestion.Children.Add(run);
                list.Children.Add(Card(suggestion));
            }
        }
        phrase.TextChanged+=(_,_)=>{list.Children.Clear();message.Text="찾은 항목을 직접 눌러야 실행됩니다.";};
        mic.IsEnabled=false;
        cancel.Click+=(_,_)=>live?.Cancel();
        mic.Click+=async (_,_) =>
        {
            if(!canListen || live!=null || !Valid(at)) return;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            live=timeout;
            phrase.IsReadOnly=true;
            samples.IsEnabled=find.IsEnabled=mic.IsEnabled=false;cancel.IsEnabled=true;
            list.Children.Clear();
            message.Text="듣고 있어요…";
            try
            {
                var result=await VoiceChoice.Listen(Choices(),timeout.Token,
                    commands.Where(c=>c.Kind=="page").Select(c=>"그뚠뎃 "+c.Title+" 페이지 보여줘"));
                if(timeout.IsCancellationRequested || !Valid(at) || !dialog.IsVisible) return;
                if(result.Status!=SpeechRecognitionResultStatus.Success) { message.Text="인식하지 못했습니다. 다시 말하거나 입력하세요.";return; }
                phrase.Text=result.Text;
                live=null;
                await FindAsync(result.Confidence);
            }
            catch(OperationCanceledException) { message.Text="음성 인식을 중단했습니다."; }
            catch(Exception e) when(e is not OutOfMemoryException)
            { message.Text="마이크 권한 또는 한국어 음성 인식을 확인하세요. 직접 입력할 수도 있습니다."; }
            finally { live=null;phrase.IsReadOnly=false;samples.IsEnabled=find.IsEnabled=true;mic.IsEnabled=canListen;cancel.IsEnabled=false; }
        };
        dialog.Closed+=(_,_)=>live?.Cancel();
        dialog.ShowDialog();
    }
}
