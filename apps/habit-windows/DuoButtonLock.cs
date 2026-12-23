using System.Text.Json;

namespace ProPig.Habits;

// Compare before and after under the settings mutex. Cut, move, bulk edits, layout
// history, drag and deletion all use this guard, including inactive profiles.
internal sealed partial class GeuttunDeckStore
{
    private sealed record ProtectedKey(string Profile,string Page,int Slot,GeuttunDeckKey Original);
    private List<ProtectedKey>? LockedButtons(GeuttunDeckState state)
    {
        List<ProtectedKey>? result=null;
        void Inspect(string profile,IEnumerable<GeuttunDeckPage> pages)
        {
            foreach(var page in pages)
                foreach(var (slot,key) in page.Keys)
                    if (key.ButtonLocked) (result??=[]).Add(new(profile,page.Id,slot,key));
        }
        Inspect(ActiveProfile(state),state.Pages);
        if (state.Profiles != null)
            foreach(var profile in state.Profiles)
                if (profile.Pages is {} list) Inspect(profile.Id,list);
        return result;
    }
    private void CheckLockedButtons(List<ProtectedKey>? locked,GeuttunDeckState state)
    {
        if (locked == null) return;
        foreach(var item in locked)
        {
            var pages = item.Profile==ActiveProfile(state) ? state.Pages : state.Profiles?.Find(p=>p.Id==item.Profile)?.Pages;
            var key = pages?.FirstOrDefault(p=>p.Id==item.Page)?.Keys.GetValueOrDefault(item.Slot);
            if (key != item.Original && key != (item.Original with { ButtonLocked=false }))
                throw new InvalidOperationException($"{item.Slot+1}번 버튼이 잠겨 있어요. 우클릭 메뉴에서 잠금을 먼저 풀어 주세요.");
        }
    }
}

internal sealed partial class QuickLauncherStore
{
    private sealed record ProtectedGroup(string Profile,string Group,string Body);
    private static string LockBody(LauncherGroup group) => JsonSerializer.Serialize(group with { ButtonLocked=false });
    private static List<ProtectedGroup>? LockedButtons(ProfilesFile data)
    {
        List<ProtectedGroup>? result=null;
        foreach(var profile in data.Profiles!)
            foreach(var group in profile.Groups)
                if (group.ButtonLocked) (result??=[]).Add(new(profile.Id,group.Id,LockBody(group)));
        return result;
    }
    private static void CheckLockedButtons(List<ProtectedGroup>? locked,ProfilesFile data)
    {
        if (locked == null) return;
        foreach(var item in locked)
        {
            var group = data.Profiles!.FirstOrDefault(p=>p.Id==item.Profile)?.Groups.Find(g=>g.Id==item.Group);
            if (group==null || LockBody(group)!=item.Body)
                throw new InvalidOperationException("잠긴 버튼은 변경할 수 없어요. 런처에서 우클릭한 뒤 잠금을 풀어 주세요.");
        }
    }
    internal LauncherState LockButton(long revision,string id,bool value) => Access(revision,groups =>
    {
        var current = Find(groups,id);
        if (current.ButtonLocked==value) return false;
        groups[groups.IndexOf(current)]=current with { ButtonLocked=value };
        return true;
    });
}

internal sealed partial class GeuttunDeckView
{
    private void ToggleKeyLock(int slot,GeuttunDeckKey key)
    {
        if (!CanLocate || !FlushInspectorEdit() || Page?.Keys.GetValueOrDefault(slot)!=key) return;
        var at=RegistrationAt(slot,GeuttunDeckBatchKind.Edit);
        string label=key.ButtonLocked ? "버튼 잠금 해제" : "버튼 잠금";
        if (CommitSlotChanges(at,[new(slot,key,key with { ButtonLocked=!key.ButtonLocked })],false,label))
            ShowLayoutNotice($"{slot+1}번 · {label}");
    }
}

internal sealed partial class QuickLauncherView
{
    private void ToggleGroupLock(At at,LauncherGroup group)
    {
        if (!Valid(at) || busy) return;
        try
        {
            var label=group.ButtonLocked ? "버튼 잠금 해제" : "버튼 잠금";
            state=RememberEdit(at,()=>store.LockButton(at.Revision,group.Id,!group.ButtonLocked),label);
            RenderGroups();
            Say(label,offerUndo:true);
        }
        catch(Exception error) when (Expected(error)) { Report(at,error); }
    }
}
