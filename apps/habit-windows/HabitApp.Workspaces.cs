using Microsoft.Win32;
using System.Windows;
using System.Windows.Threading;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

// Only the latest burst can retry. A disconnected KVM must not leave a polling loop behind.
internal sealed class WorkspaceReconnect
{
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    internal static bool DeviceChanged(int message, nint code) =>
        message == 0x0219 && code is 7 or 0x8000 or 0x8004; // nodes changed, arrival or removal
    internal int Generation { get; private set; }
    private int retries;
    internal void Signal() { Generation++; retries=2; }
    internal bool Retry(int generation)
    {
        if(generation!=Generation || retries==0) return false;
        retries--;
        return true;
    }
}

internal sealed partial class HabitApp
{
    private readonly DispatcherTimer workspaceDebounce=new() { Interval=WorkspaceReconnect.Settle };
    private readonly WorkspaceReconnect workspaceReconnect=new();
    private bool workspaceSuspended;
    private WorkspaceDeckPlacement? activeDeckPlacement;
    private ProPigWindow? WorkspaceDeckWindow => WidgetWindow(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL)) as ProPigWindow;
    internal WorkspaceFrame? CurrentDeckFrame() => WorkspaceDeckWindow is {} w ?
        WorkspaceDeckPlacement.Capture(w, WindowsLaunchMonitor.ReadDisplays()) : null;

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
        workspaceDebounce.Tick-=WorkspaceStable;
        workspaceReconnect.Signal();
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
            workspaceSuspended=e.Mode==PowerModes.Suspend;
            QueueWorkspaceRefresh();
            if(workspaceSuspended) LauncherWorkspaceSession.CancelActive();
        },DispatcherPriority.Send);
    }
    private void DisplaysChanged(object? sender,EventArgs e) =>
        main.Dispatcher.InvokeAsync(QueueWorkspaceRefresh,DispatcherPriority.Send);

    private void QueueWorkspaceRefresh()
    {
        if(exiting || LauncherWorkspaceSession.Host!=this) return;
        displaySettling = true;
        workspaceReconnect.Signal();
        workspaceDebounce.Stop();
        searchLauncher?.ResetPendingDial(workspaceDebounce.Interval);
        if(WorkspaceDeckWindow is {} window) DeckView(window)?.ResetPendingPress();
        if(!workspaceSuspended) workspaceDebounce.Start();
    }

    private async void WorkspaceStable(object? sender,EventArgs e)
    {
        workspaceDebounce.Stop();
        int generation=workspaceReconnect.Generation;
        bool Current()=>!exiting && !workspaceSuspended && LauncherWorkspaceSession.Host==this &&
            generation==workspaceReconnect.Generation;
        if(!Current()) return;
        var store=new QuickLauncherStore(firebase.DataDirectory,firebase.Uid);
        bool settled = false;
        try
        {
            if (WorkspaceDeckWindow is { } deck) DeckView(deck)?.RefreshLaunchScreens();
            settled = RestoreConnectedWidgets();
        }
        catch (Exception error) when (WorkspaceRestore.Recoverable(error))
        {
            displaySettling = false;
            System.Diagnostics.Trace.TraceWarning("Display refresh unavailable ({0}).", error.GetType().Name);
        }
        if(await LauncherWorkspaceSession.Rearrange(store,false,()=>Current() && WorkspaceReady(store),automatic:true) && settled) return;
        if(Current() && workspaceReconnect.Retry(generation)) workspaceDebounce.Start();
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

    internal WorkspaceDeckPlacement? BeginWorkspaceDeck(QuickLauncherStore store, WorkspaceDeck deck)
    {
        if (!WorkspaceReady(store) || xlSummon != null) return null;
        var screens = WindowsLaunchMonitor.ReadDisplays();
        if (WorkspaceRestore.Target(screens, deck.Frame) == null) return null;
        var window = WorkspaceDeckWindow;
        if (window != null && (DeckView(window)?.IsEditing == true || window.IsLayoutLocked)) return null;
        var placement = new WorkspaceDeckPlacement(window == null ? null : WorkspaceDeckPlacement.Capture(window, screens),
            window?.IsWidgetCollapsed == true);
        try { store.LinkedDeck.SelectWorkspacePage(deck); }
        catch (Exception error) when (WorkspaceRestore.Recoverable(error)) { return null; }
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        if (window == null || !window.IsVisible) OpenDesktopWidget(DesktopSurface.GeuttunXL, entry.Label, activate:false, restore:true);
        window = WorkspaceDeckWindow;
        if (window == null) return null;
        DeckView(window)?.ReloadProfiles();
        return ApplyWorkspaceDeck(store, placement, deck, undo:false, start:true) ? placement : null;
    }

    internal bool ApplyWorkspaceDeck(QuickLauncherStore store, WorkspaceDeckPlacement placement, WorkspaceDeck deck,
        bool undo, bool start = false)
    {
        if (!WorkspaceReady(store) || xlSummon != null || WorkspaceDeckWindow is not {} window ||
            DeckView(window)?.IsEditing == true || (!start && activeDeckPlacement != placement)) return false;
        if (start) activeDeckPlacement = placement;
        var screens = WindowsLaunchMonitor.ReadDisplays();
        bool moved = undo ? placement.Undo(window, screens) : placement.Place(window, screens, deck.Frame);
        if (moved && RememberBounds(window)) SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
        return moved;
    }
}
