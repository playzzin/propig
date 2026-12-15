using System.Diagnostics;

using System.Windows;
using System.Windows.Controls;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private void AiRoom(At at)
    {
        if(!Valid(at)) return;
        var prefs=LauncherPreferences.For(store);
        var dialog=Dialog("AI 단톡방",585,646,Window.GetWindow(this));
        var status=Text("연결 전 · 작업 상태와 비용 확인 불가",true);
        var body=Body(dialog,status);
        var link=Input("에이지트 방 바로가기 · 인증 정보 없는 https 주소",prefs.RoomLink??"",2048);
        link.Width=276;
        Uri? Address()
        {
            var value=GeuttunDeckDropTargets.Web(link.Text.Trim());
            if(value is not { Scheme:"https",UserInfo:"",Query:"",Fragment:"" }) return null;
            return value;
        }
        body.Children.Add(Text("에이지트",false,17));
        body.Children.Add(Row(link,Action("바로가기 저장",()=>
        {
            if(!Valid(at)) return;
            var url=Address();
            if(url==null && link.Text.Trim()!="") { status.Text="인증 정보와 쿼리가 없는 https 링크를 입력하세요.";return; }
            LauncherPreferences.For(store,p=>p.RoomLink=url?.AbsoluteUri);
            status.Text="이 PC에 저장했습니다.";
        }),Action("열기",()=>
        {
            if(Valid(at) && Address() is {} url) Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute=true })?.Dispose();
        })));
        var rooms=LauncherTools.Pick("대화방",[]);
        var peers=LauncherTools.Pick("대화 상대",[]);
        var result=new TextBox { IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=164,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new(3) };
        result.SetResourceReference(FrameworkElement.StyleProperty,"WidgetManagerSearch");
        var draft=Input("요청 초안",prefs.AiDraft??"",3000);
        draft.AcceptsReturn=true;draft.TextWrapping=TextWrapping.Wrap;draft.Height=96;
        var review=Check("요청과 확인할 답변만");
        var copyMention=Action("멘션 포함 복사",()=>{},true);
        copyMention.IsEnabled=false;
        CancellationTokenSource? pending=null;
        AigitFeed? feed=null;
        string? selected=null;
        bool alive=true;
        bool Ready()=>alive && Valid(at) && dialog.IsVisible;
        dialog.Closed+=(_,_)=>{alive=false;pending?.Cancel();};
        void ShowFeed()
        {
            if(feed==null) return;
            var person=peers.SelectedIndex<=0?null:peers.SelectedItem as string;
            var requests=(LauncherPreferences.For(store).Requests??[]).Where(r=>r.Room==selected && (person==null||r.Peer==person));
            var summaries=requests.Select(r=>feed is {} f && r.Reply(f) is {} answer ?
                $"확인 필요 · {r.Peer} · {r.Id[..8]}\n{answer.Text}" :
                (r.Expired(DateTimeOffset.UtcNow)?"응답 미확인 · 시간 초과":"복사한 초안 · 답변 미확인")+" · "+r.Peer+" · "+r.Id[..8]);
            var messages=feed.Messages.Where(m=>person==null || m.Owner || m.From==person)
                .Select(m=>$"#{m.Number}  {(m.Owner?"방 주인 · 요청":m.From+" · 참고")}\n{m.Text}");
            result.Text=string.Join("\n\n",review.IsChecked==true?summaries:summaries.Concat(messages));
            copyMention.IsEnabled=pending==null && person!=null;
        }
        async Task Execute(Func<CancellationToken,Task> action)
        {
            if(pending!=null || !Ready()) return;
            using var stop=new CancellationTokenSource();
            pending=stop;
            rooms.IsEnabled=peers.IsEnabled=copyMention.IsEnabled=false;
            status.Text="에이지트 확인 중…";
            try { await action(stop.Token); }
            catch(OperationCanceledException) { status.Text="조회를 중단했거나 시간이 초과됐습니다. 다시 읽어 주세요."; }
            catch(Exception e) when(WorkspaceRestore.Recoverable(e) || e is KeyNotFoundException or IndexOutOfRangeException or FormatException)
            { status.Text="연결 또는 응답 확인 필요 · 에이지트에서 확인하세요. 초안 복사는 가능합니다."; }
            finally
            {
                pending=null;
                rooms.IsEnabled=peers.IsEnabled=true;
                copyMention.IsEnabled=feed!=null && peers.SelectedIndex>0;
            }
        }
        async Task Read(CancellationToken token)
        {
            if(rooms.SelectedItem is not AigitRoom room) { status.Text="방을 선택하세요.";return; }
            var value=await AigitClient.Call("aigit_read",new {room=room.Id,wait_seconds=0},token);
            if(!Ready() || token.IsCancellationRequested) return;
            var peer=peers.SelectedItem as string;
            feed=AigitFeed.Parse(room.Id,value);
            selected=room.Id;
            peers.ItemsSource=new[]{"전체 참가자"}.Concat(feed.Participants).ToArray();
            peers.SelectedIndex=Array.IndexOf(feed.Participants,peer)+1;
            ShowFeed();
            status.Text=$"{DateTime.Now:HH:mm:ss} · 최근 글 기준 · 실행 상태와 비용 확인 불가";
        }
        rooms.SelectionChanged+=(_,_)=>{ feed=null;selected=null;result.Clear();peers.ItemsSource=null;copyMention.IsEnabled=false; };
        peers.SelectionChanged+=(_,_)=>LauncherTools.Safe(ShowFeed);
        review.Click+=(_,_)=>LauncherTools.Safe(ShowFeed);
        var connect=Action("방 목록 연결",()=>_ = Execute(async token=>
        {
            var value=await AigitClient.Call("aigit_rooms",new{},token);
            if(!Ready() || token.IsCancellationRequested) return;
            rooms.ItemsSource=AigitRoom.Parse(value);
            if(rooms.Items.Count>0) rooms.SelectedIndex=0;
            status.Text = rooms.Items.Count == 0
                ? value.Trim() == "방이 없습니다" ? "연결됨 · 열린 방이 없습니다. 초안은 이 PC에 저장할 수 있어요."
                    : "방 목록 형식을 확인하지 못했어요. 에이지트에서 확인하세요."
                : $"방 {rooms.Items.Count}개 · 읽을 방을 고르세요.";
        }));
        connect.ToolTip="설치된 에이지트의 로컬 연결 모듈 실행\n"+AigitClient.Module;
        body.Children.Add(Row(connect,rooms,Action("읽기 · 새로고침",()=>_ = Execute(Read)),Action("중단",()=>pending?.Cancel())));
        body.Children.Add(Row(peers,review));
        body.Children.Add(result);
        body.Children.Add(Text("요청 초안  ·  채팅은 참고용이며 PC에서 실행하지 않습니다.",true));
        var workspaces=state!.Groups.Where(g=>g.Workspace!=null).ToArray();
        if(workspaces.Length>0)
        {
            var source=LauncherTools.Pick("작업 환경 선택",workspaces.Select(g=>g.Name));
            var insert=Action("배치 요약 넣기",()=>
            {
                if(!Ready() || source.SelectedIndex<0) return;
                var prompt=AigitRequest.WorkspacePrompt(workspaces[source.SelectedIndex]);
                string next=string.IsNullOrWhiteSpace(draft.Text)?prompt:draft.Text.TrimEnd()+Environment.NewLine+prompt;
                if(next.Length>draft.MaxLength) {status.Text="초안을 줄인 뒤 다시 넣어 주세요.";return;}
                draft.Text=next;
                draft.Focus();draft.CaretIndex=next.Length;
                status.Text="창과 화면 개수만 담았습니다. 전송 전 초안을 검토하세요.";
            });
            insert.ToolTip="창 제목, 폴더, 웹 주소, 화면 이름을 포함하지 않습니다.";
            body.Children.Add(Row(source,insert));
        }
        body.Children.Add(draft);
        copyMention.Click+=(_,_)=>LauncherTools.Safe(()=>
        {
            if (!Ready() || pending!=null || selected==null || rooms.SelectedItem is not AigitRoom room ||
                room.Id!=selected || peers.SelectedIndex<1 || peers.SelectedItem is not string peer || feed?.Participants.Contains(peer)!=true) return;
            string text=draft.Text.Trim();
            if(text.Length==0 || text.Contains('@')) { status.Text="내용을 입력하고 추가 멘션은 제외하세요.";return; }
            var request=AigitRequest.New(selected,peer,text);
            LauncherPreferences.RememberRequest(store,request,()=>Clipboard.SetText(request.Message(text)));
            ShowFeed();
            status.Text="멘션과 요청 번호를 복사했습니다. 전송은 에이지트에서 직접 하세요.";
        });
        void SaveDraft()
        {
            if (!Ready()) return;
            string next=draft.Text;
            LauncherPreferences.For(store,p=>
            {
                if(p.AiDraft!=prefs.AiDraft && p.AiDraft!=next)
                    throw new InvalidOperationException("저장된 초안이 바뀌었습니다. 입력 내용을 복사한 뒤 다시 열어 주세요.");
                p.AiDraft=next;
            });
            prefs.AiDraft=next;
            status.Text="초안을 이 PC에 저장했습니다.";
        }
        var save=Action("초안 저장",SaveDraft);
        save.ToolTip="Ctrl+S";
        draft.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key!=System.Windows.Input.Key.S || System.Windows.Input.Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.Control) return;
            e.Handled=true;
            LauncherTools.Safe(SaveDraft);
        };
        body.Children.Add(Row(save,Action("복사",()=>{ if(Ready() && draft.Text.Length>0) Clipboard.SetText(draft.Text); }),copyMention));
        dialog.ShowDialog();
    }
}
