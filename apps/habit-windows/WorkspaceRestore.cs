using System.IO;
using Screen = ProPig.Habits.WindowsLaunchMonitor.Display;

namespace ProPig.Habits;

internal record WorkspaceStep(int Index, string Name, string Status, bool Failed=false, bool Requested=false, bool OnlyPlace=false);
internal record WorkspaceMove(WorkspaceWindow Before, WorkspaceWindow After, WorkspaceFrame Home, bool Existing, bool Pending=false);
internal record WorkspaceResult(WorkspaceStep[] Steps, WorkspaceMove[] Moves, bool Canceled)
{
    internal LauncherRunResult Summary()
    {
        int failed=Steps.Count(s=>s.Failed);
        return new(Steps.Count(s=>s.Requested),failed,Canceled,Canceled ? "복원을 중단했습니다. 열린 창은 유지됩니다." :
            failed==0 ? $"작업 환경 {Steps.Length}개 복원 완료" : $"{failed}개 확인 필요 · 작업 결과에서 다시 시도하세요.")
            { FailedIndices=Steps.Where(s=>s.Failed && s.Index>=0).Select(s=>s.Index).ToArray() };
    }
}

internal record WorkspaceChoice(WorkspaceWindow? Selected=null,bool Launch=false);
internal delegate WorkspaceChoice ChooseWindow(LauncherItem item,WorkspaceSeat seat,WorkspaceScan scan,
    WorkspaceWindow[] candidates,bool allowLaunch);

internal class WorkspaceOps
{
    internal virtual Task<WorkspaceScan> Scan(CancellationToken token) => QuickLauncherOpenWindows.ReadWorkspace(token);
    internal virtual Task<bool> ValidTarget(LauncherItem item) => Task.Run(() => item.Action=="web" ?
        GeuttunDeckDropTargets.Web(item.Target)!=null : QuickLauncherRunner.Resolve(item)!=null);
    internal virtual Task Wait(CancellationToken token) => Task.Delay(300,token);
    internal virtual Task<bool> Move(WorkspaceWindow w, Screen screen, WorkspaceFrame frame, CancellationToken token) =>
        Task.Run(() =>
        {
            bool changingDisplay = w.Frame.Display != screen.Id && frame.Show == 1;
            uint before = changingDisplay ? WindowsLaunchMonitor.GetDpiForWindow(w.Handle) : 0;
            var desired = frame.Fit(screen);
            bool corrected = false;
            int consecutive = 0;
            WorkspaceFrame? previous = null;
            if (!WindowsLaunchMonitor.StillSame(w) || token.IsCancellationRequested ||
                !WindowsLaunchMonitor.ApplyFrame(w.Handle,screen,frame)) return false;
            for (int i=0;i<18 && !token.IsCancellationRequested;i++)
            {
                if (!WindowsLaunchMonitor.StillSame(w)) return false;
                var observed = WindowsLaunchMonitor.Frame(w.Handle, [screen]);
                // SetWindowPlacement is asynchronous across processes. A first exact observation
                // can precede the target's own WM_DPICHANGED handler.
                consecutive = observed == previous ? consecutive + 1 : 1;
                if (observed != null && observed.Show == frame.Show && (!changingDisplay || consecutive >= 2))
                {
                    // Require 200 ms of stable geometry on a different display. In particular,
                    // WPF can still be completing its first layout after more than one sample.
                    if (WorkspaceFrame.Near(desired, observed.Fit(screen)) &&
                        (!changingDisplay || corrected || consecutive >= 5)) return true;
                    if (!corrected && observed.DpiResize(screen, desired, before, WindowsLaunchMonitor.GetDpiForWindow(w.Handle)))
                    {
                        if (!WindowsLaunchMonitor.StillSame(w) || token.IsCancellationRequested ||
                            WindowsLaunchMonitor.Frame(w.Handle, [screen]) != observed ||
                            !WindowsLaunchMonitor.ApplyFrame(w.Handle, screen, frame)) return false;
                        corrected = true;
                    }
                }
                previous = observed;
                if (token.WaitHandle.WaitOne(50)) break;
            }
            return false;
        },token);
    internal virtual void Focus(WorkspaceWindow w) => WindowsLaunchMonitor.Focus(w);
}

internal sealed class WorkspaceRestore(WorkspaceOps ops)
{
    internal static Screen? Target(Screen[] screens, WorkspaceFrame home) =>
        screens.FirstOrDefault(s=>s.Id==home.Display) ?? screens.FirstOrDefault(s=>s.Primary);

    internal async Task<WorkspaceResult> Restore(LauncherGroup group, Func<bool> current, Func<int,Task<bool>> launch,
        Func<LauncherItem,bool> ask, Func<WorkspaceDeck,bool> deck, CancellationToken token, WorkspaceStep[]? retry=null, ChooseWindow? choose=null)
    {
        var plan=group.Workspace!;
        var steps=new List<WorkspaceStep>();
        var moves=new List<WorkspaceMove>();
        WorkspaceWindow? focus=null;
        var claimed=new HashSet<nint>();
        bool canceled=false;
        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (!current()) throw new OperationCanceledException();
        }
        try
        {
            Check();
            if (plan.Machine!=LauncherWorkspace.Here || !plan.Bound(group))
                return new([new(-2,group.Name,"이 PC에서 창과 화면을 다시 연결하세요.",true)],[],false);
            var scan=await ops.Scan(token);
            Check();
            if (!scan.Complete || scan.Screens.Length==0)
                return new([new(-2,group.Name,"화면 또는 창 목록 미확인 · 건너뜀",true)],[],false);
            for (int i=0;i<group.Items.Count;i++)
            {
                var prior=retry?.FirstOrDefault(s=>s.Index==i && s.Failed);
                if (retry!=null && prior==null) continue;
                Check();
                var item=group.Items[i];
                var name=item.Title;
                bool issued=false;
                void Step(string status,bool failure=false,bool placement=false) =>
                    steps.Add(new(i,name,status,failure,issued,placement));
                try
                {
                    if (!await ops.ValidTarget(item).WaitAsync(TimeSpan.FromSeconds(5),token)) { Step("실행 실패 · 경로 수정",true); continue; }
                    Check();
                    if (plan.Seats[i] is not {} seat)
                    {
                        // Original group entries without a selected window retain their normal launch behavior.
                        issued=await launch(i);
                        Step(issued?"실행 요청":"실행 실패",!issued);
                        continue;
                    }
                    if (i!=0) scan=await ops.Scan(token);
                    Check();
                    var (window,uncertain)=scan.Match(item,seat);
                    if (!scan.Complete || scan.Screens.Length==0 || window!=null && claimed.Contains(window.Handle))
                    { Step("창 구분 불가 · 건너뜀",true,true); continue; }
                    async Task<WorkspaceWindow?> Revalidate(WorkspaceWindow selected)
                    {
                        scan=await ops.Scan(token);
                        Check();
                        return scan.Complete && scan.Screens.Length>0 ?
                            scan.Candidates(seat).FirstOrDefault(selected.SameLife) : null;
                    }
                    if (window==null && uncertain && choose!=null &&
                        scan.Candidates(seat) is {Length:>0} possible)
                    {
                        var available=possible.Where(w=>!claimed.Contains(w.Handle)).ToArray();
                        var choice=available.Length==0 ? new WorkspaceChoice() :
                            choose(item,seat,scan,available,prior?.OnlyPlace!=true);
                        Check();
                        if (choice.Selected is {} picked && available.Contains(picked))
                        {
                            window=await Revalidate(picked);
                            if (window==null)
                            { Step("창이 바뀌었습니다 · 다시 선택",true,true); continue; }
                        }
                        else if (choice.Launch && prior?.OnlyPlace!=true) uncertain=false;
                        else { Step("창 선택 보류",true,prior?.OnlyPlace==true); continue; }
                    }
                    var original=window!=null;
                    if (window==null)
                    {
                        if (prior?.OnlyPlace==true || uncertain && !ask(item))
                        { Step("창 구분 불가 · 건너뜀",true,prior?.OnlyPlace==true); continue; }
                        Check();
                        var before=scan.Windows.Select(w=>w.Handle).ToHashSet();
                        issued=await launch(i);
                        if (!issued) { Step("실행 실패 · 경로 수정",true); continue; }
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(9));
                        try
                        {
                            for (int tick=0;tick<30;tick++)
                            {
                                await ops.Wait(timeout.Token);
                                Check();
                                scan=await ops.Scan(timeout.Token);
                                // Never move a pre-existing window, even if its caption changed during launch.
                                if (!scan.Complete || scan.Screens.Length==0) continue;
                                var fresh=scan.Candidates(seat).Where(w=>!before.Contains(w.Handle)).ToArray();
                                if (fresh is not [var created]) continue;
                                window=created;
                                break;
                            }
                        }
                        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested) { window=null; }
                        if (window!=null && scan.Match(item,seat).Window!=window)
                        {
                            // Another project can appear while the requested app is starting.
                            var picked=choose?.Invoke(item,seat,scan,[window],false).Selected;
                            Check();
                            window=picked==window ? await Revalidate(window) : null;
                        }
                    }
                    var screen=Target(scan.Screens,seat.Frame);
                    string action=issued?"실행 요청":"기존 창 재사용";
                    if (screen==null || window==null || !claimed.Add(window.Handle))
                    { Step(action+" · 위치 미확인",true,true); continue; }
                    Check();
                    var target=seat.Frame with { Display=screen.Id };
                    bool moved=await ops.Move(window,screen,target,token);
                    if (!moved) { Step(action+" · 위치 미확인",true,true); continue; }
                    var after=window with { Frame=WorkspaceFrame.Capture(screen,target.Fit(screen),target.Show,target.RestoreMax) };
                    moves.Add(new(window,after,seat.Frame,original,Pending: screen.Id != seat.Frame.Display));
                    if (plan.Focus==i) focus=after;
                    bool temporary=screen.Id!=seat.Frame.Display;
                    Step(action+(temporary?" · 임시 배치 · 화면 변경":" · 배치 확인"),temporary,true);
                }
                catch (UnauthorizedAccessException) { Step("접근 권한 부족 · 건너뜀",true,issued); }
                catch (TimeoutException) { Step("경로 확인 제한 시간 초과",true,issued); }
                catch (Exception e) when (Recoverable(e)) { Step(issued?"실행 요청 · 위치 미확인":"실행 실패",true,issued); }
            }
            Check();
            if (plan.Deck is {} targetDeck && (retry==null || retry.Any(s=>s.Index==-1 && s.Failed)))
            {
                var ok=deck(targetDeck);
                bool missing=scan.Screens.All(s=>s.Id!=targetDeck.Frame.Display);
                steps.Add(new(-1,"그뚠뎃",!ok?"위치 미확인":missing?"임시 배치 · 화면 변경":"배치 확인",!ok||missing,false,true));
            }
            if (focus!=null && current() && !token.IsCancellationRequested) ops.Focus(focus);
        }
        catch (OperationCanceledException) { canceled=true; }
        catch (Exception e) when (Recoverable(e)) { steps.Add(new(-2,group.Name,"창 확인 실패 · 건너뜀",true)); }
        return new(steps.ToArray(),moves.ToArray(),canceled);
    }

    internal static bool Recoverable(Exception e) => e is IOException or InvalidDataException or InvalidOperationException or
        UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or
        System.Runtime.InteropServices.COMException or TimeoutException or NotSupportedException or System.Text.Json.JsonException;

    // Placement only. Never start an application during undo, monitor changes or resume.
    internal async Task<WorkspaceMove[]> Reflow(WorkspaceMove[] moves,bool undo,Func<bool> current,CancellationToken token)
    {
        if (moves.Length==0) return [];
        var scan=await ops.Scan(token);
        // During a KVM switch a partial scan must not consume the last valid placement or its undo.
        if (!scan.Complete || scan.Screens.Length==0)
            throw new InvalidOperationException("화면이 연결되면 다시 감지하세요.");
        var next=new List<WorkspaceMove>();
        foreach (var move in moves)
        {
            if (!current() || token.IsCancellationRequested) break;
            var live=scan.Windows.FirstOrDefault(w=>move.After.SameLife(w));
            var home=undo?move.Before.Frame:move.Home;
            if (undo && !move.Existing) continue;
            if (live==null || Target(scan.Screens,home) is not {} screen)
            {
                if(!undo) next.Add(move with {Pending=true});
                continue;
            }
            var last=scan.Screens.FirstOrDefault(s=>s.Id==move.After.Frame.Display);
            var frame=home with { Display=screen.Id };
            bool there=live.Frame.Display==screen.Id && live.Frame.Show==frame.Show &&
                WorkspaceFrame.Near(live.Frame.Fit(screen),frame.Fit(screen));
            // Windows may already have moved a window home before the debounce elapsed.
            // Keep its original undo position without pulling back manually moved windows.
            if ((undo || !there) && last!=null && (live.Frame.Display!=last.Id || live.Frame.Show!=move.After.Frame.Show ||
                !WorkspaceFrame.Near(live.Frame.Fit(last),move.After.Frame.Fit(last)))) continue;
            bool applied=there;
            if (!applied)
            {
                try { applied=await ops.Move(live,screen,frame,token); }
                catch(Exception e) when(!undo && Recoverable(e)) { /* Retry only the same live window. */ }
            }
            if (applied)
                next.Add(move with { Pending=!undo && screen.Id != home.Display,
                    After=live with { Frame=WorkspaceFrame.Capture(screen,frame.Fit(screen),frame.Show,frame.RestoreMax) } });
            else if (!undo) next.Add(move with {Pending=true});
        }
        return next.ToArray();
    }
}
