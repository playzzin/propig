using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class LauncherPreferences
{
    public bool Indicators { get; set; }
    public bool DeckAssist { get; set; } = true;
    public bool AutoPose { get; set; }
}

internal partial class WindowsLaunchMonitor
{
    // Indicator probes do not read captions, documents, URLs, UIA or process arguments.
    internal static Dictionary<string,bool> OpenApplications(HashSet<string> targets, Action<string>? onActive = null)
    {
        var minimized=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        if(targets.Count==0) return minimized;
        var images=new Dictionary<uint,string?>();
        var foreground=GetForegroundWindow();
        EnumWindows((h,_)=>
        {
            GetWindowThreadProcessId(h,out var pid);
            if(!QuickVisible(h,pid,true)) return true;
            if(!images.TryGetValue(pid,out var image)) images[pid]=image=ReadProcess(pid)?.Image;
            if(image!=null && targets.Contains(image))
            {
                minimized[image]=IsIconic(h) && minimized.GetValueOrDefault(image,true);
                if (h==foreground) onActive?.Invoke(image);
            }
            return true;
        },0);
        return minimized;
    }
}

internal sealed class LauncherLoad
{
    private ulong previous,unused;
    private int count;
    internal bool Sample(ulong idle,ulong total)
    {
        bool high=previous!=0 && total>previous && idle>=unused && idle-unused<(total-previous)*.1;
        previous=total; unused=idle;
        count=high?count+1:0;
        return count>=3;
    }
}

internal enum LauncherSignal { Normal, Running, Minimized, Busy, Done, Attention, Disconnected, Unknown, Rest, High, Review, Foreground }

internal static class LauncherActivity
{
    internal static (string Mark,string Name,string Pose) Describe(LauncherSignal value) => value switch
    {
        LauncherSignal.Running=>("●","실행 중","geuttun-basic"),
        LauncherSignal.Foreground=>("●","현재 사용 중","geuttun-basic"),
        LauncherSignal.Minimized=>("━","최소화","geuttun-rest"),
        LauncherSignal.Busy=>("…","작업 중","geuttun-think"),
        LauncherSignal.Done=>("✓","완료","geuttun-cheer"),
        LauncherSignal.Attention=>("!","주의 필요","geuttun-rest"),
        LauncherSignal.Disconnected=>("×","연결 끊김","geuttun-rest"),
        LauncherSignal.Unknown=>("?","확인 불가","geuttun-basic"),
        LauncherSignal.Rest=>("☾","휴식","geuttun-rest"),
        LauncherSignal.High=>("↑","과부하","geuttun-think"),
        LauncherSignal.Review=>("◇","승인 대기","geuttun-wave"),
        _=>("","기본","geuttun-basic")
    };

    private sealed record Target(string Path,string? File,string? Group,bool Missing,Action<LauncherSignal> Draw,bool Face,bool Deck=false);
    private static string? foreground;
    private static bool Indicators(Target t) => t.Deck ? Prefs[t.Path].DeckAssist : Prefs[t.Path].Indicators;
    internal static bool Assisted(QuickLauncherStore store) =>
        Prefs.TryGetValue(store.FilePath,out var flags) ? flags.DeckAssist : LauncherPreferences.For(store).DeckAssist;
    private static readonly Dictionary<FrameworkElement,Target> Visible=new();
    // Keep only the two flags a visible badge needs. Drafts and command history stay out of this cache.
    private static readonly Dictionary<string,(bool Indicators,bool AutoPose,bool DeckAssist)> Prefs=new(StringComparer.OrdinalIgnoreCase);
    internal static int TrackedCount=>Visible.Count;
    internal static int CachedProfiles=>Prefs.Count;
    private static (bool Indicators,bool AutoPose,bool DeckAssist) ReadFlags(QuickLauncherStore store)
    {
        var settings=LauncherPreferences.For(store);
        return (settings.Indicators,settings.AutoPose,settings.DeckAssist);
    }
    private static readonly Dictionary<string,(LauncherSignal State,long Until,string? Group,Action? Open)> Notices=new();
    private static Dictionary<string,bool> apps=new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> missing=new(StringComparer.OrdinalIgnoreCase);
    private static LauncherLoad load=new();
    private static bool high,suspended,working;
    private static DispatcherTimer? timer;
    internal static bool Watching=>timer?.IsEnabled==true;
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);

    internal static void Update(QuickLauncherStore store)
    {
        if(!Visible.Values.Any(t=>t.Path==store.FilePath)) return;
        var flags=Prefs[store.FilePath]=ReadFlags(store);
        if(!flags.AutoPose && !flags.Indicators) Notices.Remove(store.FilePath);
        Sync();
    }
    internal static void Report(string path,LauncherSignal state,string? group=null,Action? open=null)
    {
        if(Application.Current is not {} app || !app.Dispatcher.CheckAccess()) return;
        if (!Prefs.TryGetValue(path,out var p) || !p.AutoPose && !p.Indicators) return;
        var seconds=state switch { LauncherSignal.Attention or LauncherSignal.Review=>120, LauncherSignal.Busy=>180, _=>4 };
        Notices[path]=(state,Environment.TickCount64+seconds*1000L,group,open);
        Paint();
    }
    internal static bool Open(string path)
    {
        if (!Notices.TryGetValue(path,out var message) || message.Until<=Environment.TickCount64 || message.Open==null) return false;
        Notices.Remove(path);
        Paint();
        LauncherTools.Safe(message.Open);
        return true;
    }
    private static void Sync(Target? added=null,bool removing=false)
    {
        bool needed=Visible.Values.Any(t=>Prefs.TryGetValue(t.Path,out var p) && (t.Face?p.AutoPose:Indicators(t) && (!t.Deck || t.File!=null)));
        if (!needed || suspended)
        {
            if(timer==null && (added!=null || removing)) { added?.Draw(LauncherSignal.Normal); return; }
            if(timer!=null)
            {
                timer.Stop();
                timer.Tick-=Tick;
                timer=null;
            }
            high=false;load=new();
            apps.Clear();missing.Clear();
        }
        else if(timer==null)
        {
            timer=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromSeconds(2) };
            timer.Tick+=Tick;
            timer.Start();
            lastRead=0;
        }
        if(!removing || timer==null) Paint(added);
    }
    private static long lastRead;
    private static async void Tick(object? sender,EventArgs e)
    {
        if(working || suspended || timer==null || sender!=timer) return;
        Paint();
        if(lastRead!=0 && Environment.TickCount64-lastRead<12000) return;
        lastRead=Environment.TickCount64;
        var keys=Visible.Values.Where(t=>t.File!=null && Indicators(t))
            .Select(t=>t.File!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool needsLoad=Visible.Values.Any(t=>t.Face && Prefs[t.Path].AutoPose);
        void SampleLoad()
        {
            high=needsLoad && GetSystemTimes(out var idle,out var kernel,out var user) && load.Sample(idle,kernel+user);
        }
        // Web-only profiles and idle character mode have no local executable to scan.
        if(keys.Count==0)
        {
            apps.Clear();
            missing.Clear();
            SampleLoad();
            if(needsLoad) Paint();
            return;
        }
        working=true;
        try
        {
            var result=await Task.Run(()=>
            {
                string? active=null;
                var windows=WindowsLaunchMonitor.OpenApplications(keys, path=>active=path);
                var gone=keys.Where(path=>path.Length>3 && path[1]==':' &&
                    new DriveInfo(path[..3]).DriveType==DriveType.Fixed && !File.Exists(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return (windows,gone,active);
            });
            if(sender!=timer || suspended) return;
            apps=result.windows;missing=result.gone;foreground=result.active;
            SampleLoad();
            Paint();
        }
        catch(Exception ex) when(WorkspaceRestore.Recoverable(ex))
        {
            if(sender==timer && !suspended) { apps.Clear();missing.Clear();Paint(); }
        }
        finally { working=false; }
    }
    internal static LauncherSignal Resolve(string? path,bool disconnected,Dictionary<string,bool> active,string? front=null) =>
        disconnected ? LauncherSignal.Disconnected :
        path!=null && active.TryGetValue(path,out var mini) ? mini?LauncherSignal.Minimized:
            string.Equals(path,front,StringComparison.OrdinalIgnoreCase)?LauncherSignal.Foreground:LauncherSignal.Running :
        path==null ? LauncherSignal.Unknown : LauncherSignal.Normal;

    private static void Paint(Target? added=null)
    {
        foreach (var path in Notices.Keys.ToArray())
            if(Notices[path].Until<=Environment.TickCount64) Notices.Remove(path);
        foreach(var t in added==null?Visible.Values.ToArray():new[]{added})
        {
            var p=Prefs[t.Path];
            var signal=LauncherSignal.Normal;
            if(!suspended && (t.Face?p.AutoPose:Indicators(t)))
            {
                if (Notices.TryGetValue(t.Path,out var n) && (t.Face || n.Group!=null && n.Group==t.Group)) signal=n.State;
                else if(t.Face) signal=high?LauncherSignal.High : SystemIdle()?LauncherSignal.Rest:LauncherSignal.Normal;
                else if (t.File!=null || t.Missing)
                    signal=Resolve(t.File,t.Missing || t.File!=null && missing.Contains(t.File),apps,foreground);
            }
            t.Draw(signal);
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Size,Tick; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref Input value);
    private static bool SystemIdle()
    {
        var info=new Input { Size=8 };
        return GetLastInputInfo(ref info) && unchecked((uint)Environment.TickCount-info.Tick)>180000;
    }
    private static void Power(object? sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode==PowerModes.StatusChange) return;
        Application.Current?.Dispatcher.InvokeAsync(()=>{ suspended=e.Mode==PowerModes.Suspend;Sync(); });
    }
    private static void Track(FrameworkElement element,QuickLauncherStore store,Target target)
    {
        void Refresh()
        {
            if(element.IsVisible && element.IsLoaded)
            {
                if(Visible.ContainsKey(element)) return;
                if(!Prefs.ContainsKey(store.FilePath))
                {
                    try { Prefs[store.FilePath]=ReadFlags(store); }
                    catch(Exception e) when(WorkspaceRestore.Recoverable(e)) { Prefs[store.FilePath]=new(); }
                }
                if(Visible.Count==0) { SystemEvents.PowerModeChanged+=Power;suspended=false; }
                Visible[element]=target;
            }
            else if(Visible.Remove(element))
            {
                if (Visible.Count==0) SystemEvents.PowerModeChanged-=Power;
                if (!Visible.Values.Any(t=>t.Path==target.Path)) { Notices.Remove(target.Path);Prefs.Remove(target.Path); }
            }
            else return;
            Sync(Visible.GetValueOrDefault(element),!Visible.ContainsKey(element));
        }
        element.Loaded+=(_,_)=>Refresh();
        element.IsVisibleChanged+=(_,_)=>Refresh();
        element.Unloaded+=(_,_)=>Refresh();
    }
    internal static void Face(FrameworkElement view,QuickLauncherStore store,Action<LauncherSignal> draw) =>
        Track(view,store,new(store.FilePath,null,null,false,draw,true));
    internal static void Badge(Grid grid,FrameworkElement button,QuickLauncherStore store,string? path,string? group,bool disconnected=false,bool above=false,bool deck=false)
    {
        if(path!=null && !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) path=null;
        var glyph=new TextBlock { FontSize=10,FontWeight=FontWeights.Bold,Foreground=Brushes.White,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
        var mark=new Border { Child=glyph,Height=14,Width=14,Margin=new(0,0,1,1),CornerRadius=new(7),IsHitTestVisible=false,
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=above?VerticalAlignment.Top:VerticalAlignment.Bottom,Visibility=Visibility.Collapsed };
        Grid.SetRowSpan(mark,Math.Max(1,grid.RowDefinitions.Count));
        LauncherSignal before=LauncherSignal.Normal;
        string? original=null,applied=null;
        Track(grid,store,new(store.FilePath,path,group,disconnected,state=>
        {
            if(before==state) return;
            before=state;
            var (icon,label,_)=Describe(state);
            glyph.Text=icon;
            mark.Background=state switch
            {
                LauncherSignal.Running=>Brushes.SeaGreen, LauncherSignal.Foreground=>Brushes.RoyalBlue,
                LauncherSignal.Disconnected=>Brushes.DarkOrange, LauncherSignal.Attention=>Brushes.Firebrick, _=>Brushes.DarkSlateGray
            };
            if(state==LauncherSignal.Normal) grid.Children.Remove(mark);
            else if(mark.Parent==null) { mark.Visibility=Visibility.Visible;grid.Children.Add(mark); }
            AutomationProperties.SetName(mark,label);
            AutomationProperties.SetItemStatus(button,state==LauncherSignal.Normal?"":label);
            var tip = button.ToolTip as ToolTip;
            if ((tip?.Tag is "LauncherHint" ? tip.Content : button.ToolTip) is string value)
            {
                if (value!=applied) original=value;
                applied=state==LauncherSignal.Normal?original:original+"\n"+label;
                if (tip != null) tip.Content = applied;
                else button.ToolTip = applied;
            }
        },false,deck));
    }
}
