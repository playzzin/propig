using System.IO;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void Link()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var store=new QuickLauncherStore(root.FullName,"test-user");
            var deck=store.LinkedDeck;
            var state=store.Add(0,null,"테스트",[new("문서","web","https://example.invalid/"){Icon="star"}]);
            var button=state.Groups.Single();
            var primary=deck.ActiveProfile(deck.Read());
            var page=deck.LinkPages().First(p=>p.Vacant.Length>2);
            var profile=deck.ActiveProfile(deck.AddProfile("작업"));
            var before=File.ReadAllBytes(store.FilePath);
            store.LinkToDeck(state.Revision,state.ActiveProfileId,button.Id,page,page.Vacant[0],false);
            var saved=deck.Read();
            var key=saved.Profiles!.Single(p=>p.Id==primary).Pages!.Single(p=>p.Id==page.Page).Keys[page.Vacant[0]];
            Pass(deck.ActiveProfile(saved)==profile && key.Target==state.ActiveProfileId+"/"+button.Id &&
                File.ReadAllBytes(store.FilePath).SequenceEqual(before),"link to inactive profile without switching or rewriting launcher");
            var deckBytes=File.ReadAllBytes(deck.FilePath);
            try { store.LinkToDeck(state.Revision,state.ActiveProfileId,button.Id,page,page.Vacant[0],true); throw new Exception(); }
            catch(InvalidOperationException) {}
            state=store.Read();
            Pass(state.Groups.Single().Id==button.Id && File.ReadAllBytes(deck.FilePath).SequenceEqual(deckBytes),
                "occupied slot rejects stale preview, second-store failure rolls back copy");
            var activePage=deck.LinkPages().First(p=>p.Profile==profile && p.Vacant.Length>0);
            store.LinkToDeck(state.Revision,state.ActiveProfileId,button.Id,activePage,activePage.Vacant[0],true);
            state=store.Read();
            var clone=state.Groups.Single(g=>g.Id!=button.Id);
            var newKey=deck.Read().Pages.Single(p=>p.Id==activePage.Page).Keys[activePage.Vacant[0]];
            state=store.Rename(state.Revision,button.Id,"변경");
            state=store.EditItem(state.Revision,button.Id,0,button.Items[0] with {Icon="music"});
            var choices=store.GroupChoices();
            Pass(choices.Single(c=>c.Target==key.Target) is {Name:"변경",Icon:"music"} &&
                choices.Single(c=>c.Target==newKey.Target).Icon=="star" && newKey.Target.EndsWith("/"+clone.Id),
                "dynamic name and icon, independent copy");
            state=store.Remove(state.Revision,button.Id);
            store.Add(state.Revision,null,"변경",button.Items);
            Pass(store.GroupChoices().All(c=>c.Target!=key.Target) && deck.UsesLauncherGroup(key.Target),
                "deleted link remains disconnected after same-name recreation");
        }
        finally { root.Delete(true); }
    }
}
