using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckLinkedGroups(string root)
    {
        var deck = new GeuttunDeckStore(root,"linked-runner",GeuttunDeckKind.XL);
        var store = deck.LinkedLauncher;
        var state = store.Add(0,null,"개발",[Web(FirstUrl)]);
        var group = state.Groups.Single();
        var link = store.GroupChoices().Single().Target;
        var key = new GeuttunDeckKey("그룹","launcher-group",link,"#25413D","arrow");
        var page = deck.Read().ActivePageId;
        deck.SetKey(page,15,key);
        Check(deck.Read().Version == GeuttunDeckStore.LinkedGroupVersion && !GeuttunDeckStore.ValidAction("launcher-group","../bad"),
            "Only local profile/group identifiers can be saved.");
        var path=Path.Combine(root,"portable.geuttun-xl.json");
        GeuttunDeckTransfer.Write(path,deck,()=>true);
        Check(!File.ReadAllText(path).Contains(group.Id) && GeuttunDeckTransfer.Read(path).Pages.Single(p=>p.Id==page).Keys[15].Action=="none"
            && deck.Read().Pages.Single(p=>p.Id==page).Keys[15]==key,"Portable keys retain artwork, never local links.");
        state=store.Rename(state.Revision,group.Id,"이름 변경");
        state=store.Add(state.Revision,group.Id,null,[Web(SecondUrl)]);
        state=store.AddProfile(state.Revision,"분리된 프로필");
        var calls=new ConcurrentQueue<ProcessStartInfo>();
        int prompts = 0;
        var canceled = Complete(store.RunLinkAsync(link, () => true, calls.Enqueue,
            confirm: _ => { prompts++; return GroupApproval.Cancel; }));
        Check(canceled.Canceled && calls.IsEmpty && prompts == 1, "Cancel before dispatching any item.");
        var result=Complete(store.RunLinkAsync(link,()=>true,calls.Enqueue,
            confirm: _ => { prompts++; return GroupApproval.Remember; }));
        Check(result.Requested==2 && calls.Select(c=>c.FileName).SequenceEqual([FirstUrl,SecondUrl]) &&
            store.Read().ActiveProfileId==state.ActiveProfileId,"A renamed, updated group runs without switching the dock.");
        calls.Clear();
        QuickLauncherStore.ForgetApprovals(store.FilePath);
        var linkedState = store.LinkedProfile(QuickLauncherStore.DefaultProfileId);
        Complete(QuickLauncherRunner.RunAsync(store, linkedState, group.Id, null, () => true, calls.Enqueue,
            linked: true, confirm: _ => throw new Exception("XL and launcher must share consent.")));
        Check(calls.Count == 2 && prompts == 2, "Remembered consent works in a new session.");
        calls.Clear();
        Check(Complete(new QuickLauncherStore(root,"not-linked").RunLinkAsync(link,()=>true,calls.Enqueue)).Canceled &&
            Complete(store.RunLinkAsync(link,()=>false,calls.Enqueue)).Canceled && calls.IsEmpty,"Account boundaries and expired views block links.");
        state=store.SelectProfile(state.Revision,QuickLauncherStore.DefaultProfileId);
        state=store.Remove(state.Revision,group.Id);
        store.Add(state.Revision,null,"이름 변경",[Web(FirstUrl)]);
        Check(Complete(store.RunLinkAsync(link,()=>true,calls.Enqueue)).Canceled && calls.IsEmpty,"No fallback to a same-name replacement.");
    }
}
