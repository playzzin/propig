using Microsoft.Win32;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly DispatcherTimer workspaceDebounce=new() { Interval=TimeSpan.FromSeconds(2) };
    private ProPigWindow? placedDeck;
    private WorkspaceFrame? oldDeckFrame, placedFrame;
    private bool temporaryDeck,oldDeckFolded;
    private ProPigWindow? WorkspaceDeckWindow => WidgetWindow(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL)) as ProPigWindow;
    internal WorkspaceFrame? CurrentDeckFrame() => WorkspaceDeckWindow is {} w ?
        WindowsLaunchMonitor.Frame(new WindowInteropHelper(w).Handle,WindowsLaunchMonitor.ReadDisplays()) : null;

    internal bool WorkspaceReady(QuickLauncherStore store) => !exiting && !suspendingWidgets && SessionRestored &&
        !editingLayout && !applyingSavedLayout && !ActiveCleanupPending() &&
        store.FilePath==QuickLauncherStore.PathFor(firebase.DataDirectory,firebase.Uid);
    private void StartWorkspaces(bool startup)
    {
        LauncherWorkspaceSession.Host=this;
        SystemEvents.DisplaySettingsChanged+=DisplaysChanged;
        SystemEvents.PowerModeChanged+=PowerChanged;
        workspaceDebounce.Tick+=WorkspaceStable;
        if (startup) _=ResumeOnce();
    }
    private void StopWorkspaces()
    {
        ReleaseSearch();
        workspaceDebounce.Stop();
        SystemEvents.DisplaySettingsChanged-=DisplaysChanged;
        SystemEvents.PowerModeChanged-=PowerChanged;
        if (LauncherWorkspaceSession.Host!=this) return;
        LauncherWorkspaceSession.Host=null;
        LauncherWorkspaceSession.Reset();
    }
    private void PowerChanged(object? sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode==PowerModes.StatusChange) return;
        main.Dispatcher.InvokeAsync(()=>
        {
            if(exiting) return;
            searchLauncher?.ResetPendingDial();
            if(WorkspaceDeckWindow is {} window) DeckView(window)?.ResetPendingPress();
            if(e.Mode==PowerModes.Suspend) LauncherWorkspaceSession.CancelActive();
            else DisplaysChanged(sender,e);
        },DispatcherPriority.Send);
    }
    private void DisplaysChanged(object? sender,EventArgs e) => main.Dispatcher.InvokeAsync(()=>
    {
        if (exiting) return;
        workspaceDebounce.Stop();
        workspaceDebounce.Start();
    });
    private void WorkspaceStable(object? sender,EventArgs e)
    {
        if (LauncherWorkspaceSession.Busy) return;
        workspaceDebounce.Stop();
        var store=new QuickLauncherStore(firebase.DataDirectory,firebase.Uid);
        _=LauncherWorkspaceSession.Rearrange(store,false,()=>WorkspaceReady(store),automatic:true);
    }

    private async Task ResumeOnce()
    {
        try
        {
            var store=new QuickLauncherStore(firebase.DataDirectory,firebase.Uid);
            var settings=LauncherPreferences.For(store);
            if (!settings.Resume || !WorkspaceReady(store) || settings.Last==null ||
                !LauncherGroupChoice.Valid(settings.Last)) return;
            var ids=settings.Last.Split('/');
            var state=store.LinkedProfile(ids[0]);
            if (state.Groups.FirstOrDefault(g=>g.Id==ids[1]) is not { Workspace: {} plan } group ||
                plan.Machine!=LauncherWorkspace.Here || LauncherWorkspace.Signature(group)!=settings.Signature) return;
            var dialog=Dialog("마지막 작업 복원",370,190);
            var label=LauncherTools.Text("");
            Body(dialog,Row(Action("취소",()=>dialog.DialogResult=false),Action("지금 복원",()=>dialog.DialogResult=true,true))).Children.Add(label);
            int left=10;
            var tick=new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
            void Update() => label.Text=$"‘{group.Name}’ 작업을 {left}초 후 복원합니다.";
            Update();
            tick.Tick+=(_,_)=> { if (!WorkspaceReady(store)) dialog.DialogResult=false;
                else if (--left==0) dialog.DialogResult=true; else Update(); };
            dialog.Closed+=(_,_)=>tick.Stop();
            tick.Start();
            if (dialog.ShowDialog()==true && WorkspaceReady(store) && LauncherPreferences.For(store).Resume)
                await QuickLauncherRunner.RunAsync(store,state,group.Id,null,()=>WorkspaceReady(store),linked:true);
        }
        catch (Exception e) when (WorkspaceRestore.Recoverable(e)) { /* No automatic retries. */ }
    }

    private bool DeckUnchanged(WorkspaceFrame? live,WindowsLaunchMonitor.Display[] screens)
    {
        if (live==null || placedFrame==null) return false;
        var d=screens.FirstOrDefault(s=>s.Id==placedFrame.Display);
        return d==null || live.Display==d.Id && live.Show==placedFrame.Show && WorkspaceFrame.Near(live.Fit(d),placedFrame.Fit(d));
    }

    internal bool PlaceWorkspaceDeck(QuickLauncherStore store,WorkspaceDeck deck,bool first)
    {
        if (!WorkspaceReady(store) || xlSummon!=null) return false;
        var screens=WindowsLaunchMonitor.ReadDisplays();
        var target=WorkspaceRestore.Target(screens,deck.Frame);
        if (target==null) return false;
        var window=WorkspaceDeckWindow;
        if (window!=null && (DeckView(window)?.IsEditing==true || window.IsLayoutLocked)) return false;
        if (first)
        {
            if (window?.IsLayoutLocked==true) return false;
            oldDeckFolded=window?.IsWidgetCollapsed==true;
            oldDeckFrame=CurrentDeckFrame();
            var library=store.LinkedDeck;
            var state=library.Read();
            if (state.AutoProfilesLocked && library.ActiveProfile(state)!=deck.Profile) return false;
            var pages=library.ActiveProfile(state)==deck.Profile ? state.Pages :
                state.Profiles?.FirstOrDefault(p=>p.Id==deck.Profile)?.Pages;
            if (pages?.Any(p=>p.Id==deck.Page && !p.IsGroup)!=true) return false;
            if (library.ActiveProfile(state)!=deck.Profile) state=library.SelectProfile(deck.Profile);
            if (state.ActivePageId!=deck.Page) library.SelectPage(deck.Page);
            var entry=WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
            if (window==null || !window.IsVisible) OpenDesktopWidget(DesktopSurface.GeuttunXL,entry.Label,activate:false,restore:true);
            window=WorkspaceDeckWindow;
            if (window==null) return false;
            DeckView(window)?.ReloadProfiles();
        }
        else if (window==null || !window.IsVisible || window!=placedDeck || !DeckUnchanged(CurrentDeckFrame(),screens)) return false;
        if (window.IsLayoutLocked) return false;
        placedDeck=window;
        temporaryDeck=target.Id!=deck.Frame.Display;
        window.SetWidgetCollapsed(false);
        placedFrame=temporaryDeck ? new(target.Id,.08,.6,.84,.4,1) : deck.Frame;
        if (!WindowsLaunchMonitor.ApplyFrame(new WindowInteropHelper(window).Handle,target,placedFrame)) return false;
        if(temporaryDeck)
        {
            window.SetWidgetCollapsed(true);
            var size=CurrentDeckFrame();
            if(size!=null)
                WindowsLaunchMonitor.ApplyFrame(new WindowInteropHelper(window).Handle,target,size with
                    { Display=target.Id,Y=Math.Max(0,1-size.Height-.01) });
        }
        placedFrame=CurrentDeckFrame();
        return placedFrame?.Display==target.Id;
    }

    internal void UndoWorkspaceDeck()
    {
        var screens=WindowsLaunchMonitor.ReadDisplays();
        if (placedDeck!=null && placedDeck==WorkspaceDeckWindow && !placedDeck.IsLayoutLocked && oldDeckFrame!=null &&
            DeckUnchanged(CurrentDeckFrame(),screens) && screens.FirstOrDefault(d=>d.Id==oldDeckFrame.Display) is {} target)
        {
            placedDeck.SetWidgetCollapsed(false);
            temporaryDeck=false;
            WindowsLaunchMonitor.ApplyFrame(new WindowInteropHelper(placedDeck).Handle,target,oldDeckFrame);
            placedDeck.SetWidgetCollapsed(oldDeckFolded);
        }
    }
}
