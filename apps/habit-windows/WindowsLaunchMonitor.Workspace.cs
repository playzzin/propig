using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Screen = ProPig.Habits.WindowsLaunchMonitor.Display;

namespace ProPig.Habits;

internal partial class WindowsLaunchMonitor
{
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(nint handle, ref WindowPlacement value);
    [DllImport("user32.dll",EntryPoint="SetForegroundWindow")] private static extern bool FocusWorkspace(nint handle);

    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint window);

    internal static DateTime? Born(uint pid) => ReadProcess(pid)?.Started;

    internal static WorkspaceFrame? Frame(nint handle, Screen[] screens)
    {
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            var placement = new WindowPlacement { Length=Marshal.SizeOf<WindowPlacement>() };
            if (!GetWindowPlacement(handle,ref placement)) return null;
            var screen = screens.FirstOrDefault(s=>s.Handle==MonitorFromWindow(handle,2));
            if (screen == null || screen.Work.Width<1 || screen.Work.Height<1) return null;
            // WINDOWPLACEMENT uses workspace coordinates for non-tool windows.
            var rect = placement.Normal.Area;
            if ((GetWindowLongW(handle,-20)&0x80)==0)
                rect.Offset(screen.Work.Left-screen.Bounds.Left,screen.Work.Top-screen.Bounds.Top);
            var result = WorkspaceFrame.Capture(screen,rect,IsIconic(handle)?2:IsZoomed(handle)?3:1,
                IsIconic(handle) && (placement.Flags&2)!=0);
            return result.Valid ? result : null;
        }
        finally { if (dpi!=0) SetThreadDpiAwarenessContext(dpi); }
    }

    internal static bool ApplyFrame(nint handle, Screen screen, WorkspaceFrame frame)
    {
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (!frame.Valid || frame.Display!=screen.Id) return false;
            var rect=frame.Fit(screen);
            if ((GetWindowLongW(handle,-20)&0x80)==0)
                rect.Offset(screen.Bounds.Left-screen.Work.Left,screen.Bounds.Top-screen.Work.Top);
            var placement = new WindowPlacement
            {
                Length=Marshal.SizeOf<WindowPlacement>(), Flags=4 | (frame.RestoreMax?2:0), // async across input queues
                Show=frame.Show==2 ? 6 : frame.Show==1 ? 4 : 3,
                Normal=new Rect { Left=rect.Left,Top=rect.Top,Right=rect.Right,Bottom=rect.Bottom }
            };
            // On the owning UI thread WPF processes WM_DPICHANGED before this call returns.
            // Its suggested size preserves DIPs, whereas workspaces store physical pixels.
            bool own = frame.Show == 1 && GetWindowThreadProcessId(handle, out var pid) != 0 &&
                pid == Environment.ProcessId;
            uint before = own ? GetDpiForWindow(handle) : 0;
            if (!SetWindowPlacement(handle,ref placement)) return false;
            if (before == 0 || before == GetDpiForWindow(handle)) return true;
            if (Frame(handle, [screen]) is not { Show: 1 } observed) return false;
            if (WorkspaceFrame.Near(frame.Fit(screen), observed.Fit(screen))) return true;
            if (!observed.DpiResize(screen, frame.Fit(screen), before, GetDpiForWindow(handle))) return false;
            return SetWindowPlacement(handle,ref placement) && Frame(handle, [screen]) is { Show: 1 } corrected &&
                WorkspaceFrame.Near(frame.Fit(screen), corrected.Fit(screen));
        }
        finally { if (dpi!=0) SetThreadDpiAwarenessContext(dpi); }
    }

    internal static bool StillSame(WorkspaceWindow window)
    {
        var h=window.Handle;
        var title=new StringBuilder(512);
        var kind=new StringBuilder(128);
        return QuickVisible(h,window.Pid,true) && Born(window.Pid)==window.Born &&
            GetWindowText(h,title,title.Capacity)>0 && title.ToString()==window.Caption &&
            GetClassName(h,kind,kind.Capacity)>0 &&
            LauncherWorkspace.Identity(window.Item,kind.ToString(),title.ToString())==window.Identity;
    }
    internal static bool Focus(WorkspaceWindow w) => StillSame(w) && !IsIconic(w.Handle) && FocusWorkspace(w.Handle);
}

internal static partial class QuickLauncherOpenWindows
{
    private static readonly SemaphoreSlim WorkspaceReader = new(1,1);
    internal static async Task<WorkspaceScan> ReadWorkspace(CancellationToken cancel)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        var token=timeout.Token;
        await WorkspaceReader.WaitAsync(token).ConfigureAwait(false);
        var result=new TaskCompletionSource<WorkspaceScan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>
        {
            try { result.TrySetResult(Inspect(token)); }
            catch (Exception error) { result.TrySetException(error); }
            finally { WorkspaceReader.Release(); }
        }) { IsBackground=true,Name="그뚠뎃 · 작업 창 확인" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return await result.Task.WaitAsync(token).ConfigureAwait(false);
    }

    private static WorkspaceScan Inspect(CancellationToken token)
    {
        var screens=WindowsLaunchMonitor.ReadDisplays();
        var raw=WindowsLaunchMonitor.QuickLauncherWindows(token,true);
        var windows=new List<WorkspaceWindow>();
        bool browser=false;
        Dictionary<nint,string?>? folders=null;
        foreach (var w in raw)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var kind=WindowKind(w.Executable,w.ClassName,w.Title);
                if (kind==null || w.Title.Length>=511) continue;
                browser |= kind=="web";
                if (WindowsLaunchMonitor.Born(w.Pid) is not {} born ||
                    WindowsLaunchMonitor.Frame(w.Handle,screens) is not {} frame) continue;
                string? path=w.Executable;
                if (kind=="web") path=ChromeAddress(w,token);
                if (kind=="folder")
                {
                    folders ??= WindowsLaunchMonitor.ExplorerFolders(raw.Where(t=>WindowKind(t.Executable,t.ClassName,t.Title)=="folder")
                        .Select(t=>t.Handle).ToHashSet(),token);
                    path=folders.GetValueOrDefault(w.Handle);
                }
                if (path==null) continue;
                var item=QuickLauncherStore.FromEntry(new(kind!="web",path));
                var window=new WorkspaceWindow(w.Handle,w.Pid,born,item,LauncherWorkspace.Identity(item,w.ClassName,w.Title),w.Title,frame);
                if (item.Action==kind && WindowsLaunchMonitor.StillSame(window)) windows.Add(window);
            }
            catch(Exception error) when (Expected(error)) { /* inaccessible or unsupported */ }
        }
        return new(screens,windows,raw.Count<256,browser);
    }
}
