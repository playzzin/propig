using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class DeckMatch
{
    internal string? ProfileId, ProfileLabel;
    internal long? LauncherRevision;
    internal int? Member;
    internal bool Execute;
    internal bool SharedEdit;
    internal bool Launcher => LauncherRevision!=null;
    internal string? GroupSignature;
    public string Scope => ProfileLabel==null ? "" : ProfileLabel+" · "+(Launcher ? "런처" : "그뚠뎃");
    public string Destination => Key is { Action:"app" or "folder" or "file" or "web" } key ?
        key.Action=="web" && Uri.TryCreate(key.Target,UriKind.Absolute,out var address)
            ? address.GetLeftPart(UriPartial.Path) : key.Target : "";
    internal static void Annotate(IEnumerable<DeckMatch> rows,string id,string label)
    {
        foreach(var row in rows)
        {
            row.ProfileId=id; row.ProfileLabel=label;
            row.SearchText+=" "+label+" "+row.Scope;
            if (row.SearchText.Contains("Codex",StringComparison.OrdinalIgnoreCase)) row.SearchText+=" 코덱스";
            row.Detail=row.Scope+" · "+row.Detail;
        }
    }
}

internal sealed partial class QuickLauncherStore
{
    internal List<DeckMatch> UnifiedIndex(CancellationToken token)
    {
        var all=new List<DeckMatch>();
        var active=Read();
        foreach (var p in active.Profiles)
        {
            token.ThrowIfCancellationRequested();
            var state=active.ActiveProfileId==p.Id?active:LinkedProfile(p.Id);
            if (state.Revision!=active.Revision) throw new InvalidOperationException("검색 중 프로필이 바뀌었습니다.");
            all.AddRange(ProgramLibrary.Index(state));
        }
        var deck=LinkedDeck.Read();
        var profiles=LinkedDeck.Profiles(deck);
        var links=GroupChoices().ToDictionary(c=>c.Target);
        foreach(var p in profiles)
        {
            token.ThrowIfCancellationRequested();
            var copy=deck;
            if (p.Id!=LinkedDeck.ActiveProfile(deck))
            {
                var other=deck.Profiles!.Single(x=>x.Id==p.Id);
                copy=deck with { ActiveProfileId=p.Id, Pages=other.Pages!, ActivePageId=other.ActivePageId! };
            }
            var matches=DeckMatch.Index(copy,k=>k.Action==GeuttunDeckActions.Profile && !profiles.Any(v=>v.Id==k.Target),
                links,true,true);
            DeckMatch.Annotate(matches,p.Id,p.Name);
            all.AddRange(matches);
        }
        return all;
    }
}

internal sealed partial class HabitApp
{
    private QuickLauncherView? searchLauncher;
    internal void RouteResult(DeckMatch? match,bool edit,QuickLauncherStore store)
    {
        if (!WorkspaceReady(store)) return;
        var entry=match==null || match.Launcher ? WidgetEntry.QuickLauncher : WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        FindOrOpen(entry);
        main.Dispatcher.InvokeAsync(()=>
        {
            if (!WorkspaceReady(store) || WidgetWindow(entry) is not ProPigWindow w || !w.IsVisible) return;
            if (match==null) searchLauncher?.FindProgram();
            else if(match.Launcher) searchLauncher?.FromFinder(match,edit);
            else DeckView(w)?.FromFinder(match,edit);
        },DispatcherPriority.ContextIdle);
    }
}

internal sealed partial class QuickLauncherView
{
    internal void FromFinder(DeckMatch match,bool edit)
    {
        if (Position() is not {} at || match.ProfileId==null) return;
        try
        {
            var snapshot=store.LinkedProfile(match.ProfileId);
            var group=snapshot.Groups.FirstOrDefault(g=>g.Id==match.PageId);
            if (snapshot.Revision!=match.LauncherRevision || group==null ||
                LauncherWorkspace.Signature(group)!=match.GroupSignature) throw new InvalidOperationException("목록이 바뀌었어요. 다시 찾아 주세요.");
            if (store.Read().ActiveProfileId!=match.ProfileId)
            {
                if (store.LinkedDeck.Read().AutoProfilesLocked) throw new InvalidOperationException("프로필 잠금을 먼저 풀어 주세요.");
                store.SelectProfile(snapshot.Revision,match.ProfileId);
                HoldManualProfile();
            }
            if (state?.Revision!=store.Read().Revision || state.ActiveProfileId!=match.ProfileId) Reload();
            if (Position() is not {} next) return;
            RevealDockGroup(group.Id);
            if(match.Execute) _=Run(next,group.Id,match.Member);
            else if (edit && match.SharedEdit && group is { Workspace:null, Items.Count:1 }) QuickEditShortcut(next,group);
            else if (edit && match.RepairRequested && match.Member is int member && group.Workspace == null)
                EditMember(next, group, member, repair: true);
            else if (edit) EditGroup(next,group);
            else FocusGroup(group.Id);
        }
        catch(Exception e) when(Expected(e)) { Report(at,e); }
    }
}

internal sealed partial class GeuttunDeckView
{
    private async Task CopySearchItem(Guid id)
    {
        if (ShelfHost.Content is not GeuttunShelfPanel panel || !CanVisitShelf) return;
        var opened = revision;
        bool Valid() => CanLocate && !ShelfOpen && opened == revision;
        var result = await panel.UseKey(id.ToString("N"), Valid, copyOnly:true);
        if (Valid()) Say(result, result.StartsWith('!'));
    }

    internal void FromFinder(DeckMatch match,bool edit)
    {
        if (match.ShelfEntry is { } item)
        {
            if (!CanVisitShelf || !CanLocate) { Say("편집을 마친 뒤 보관함을 열어 주세요."); return; }
            if (match.Execute) { _ = CopySearchItem(item.Id); return; }
            OpenShelf(item.Image);
            if (ShelfOpen && ShelfHost.Content is GeuttunShelfPanel panel) panel.RevealItem(item.Id);
            return;
        }
        if (!CanLocate || match.ProfileId==null || !FlushInspectorEdit() || match.Hidden) return;
        WithFeedback(()=>
        {
            var snapshot=store.Read();
            if (store.ActiveProfile(snapshot)!=match.ProfileId)
            {
                if (snapshot.AutoProfilesLocked) throw new InvalidOperationException("프로필 잠금을 먼저 풀어 주세요.");
                snapshot=store.SelectProfile(match.ProfileId);
            }
            state=store.Locate(match.ProfileId,snapshot.ActivePageId,match);
            CloseInspector();
            ResetKeySelection();
            Display();
            if (match.Slot is not int index || index>=buttons.Count) return;
            if (match.Execute)
            {
                if (PressSourceAt(index) is {} source && !editing) Activate(source);
                else Say("편집을 마치면 실행할 수 있습니다.");
            }
            else if(edit && match is { RepairRequested: true, Key: { } missing }) _ = RepairPath(index, missing);
            else if(edit) EditSlot(index,focusName:true);
            else buttons[index].Focus();
        });
    }
}
