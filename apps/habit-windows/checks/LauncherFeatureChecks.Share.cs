using ProPig.Habits;
using System.Text;

internal static partial class LauncherFeatureChecks
{
    private static void Share()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var source=new QuickLauncherStore(dir.FullName,"share-source");
            var item=new LauncherItem("비공개","web","https://fixture.invalid/private?token=abcdef");
            var original=source.SaveWorkspace(0,null,2,"개인 작업",[item],
                new(LauncherWorkspace.Here,"★",[new(LauncherWorkspace.Key(item),LauncherWorkspace.Digest("window"),
                    new(Screens[0].Id,0,0,1,1,1),"private")],0,null,true));
            var deck=source.LinkedDeck;
            var profile=deck.Read();
            var key=new GeuttunDeckKey("링크",GeuttunDeckActions.LauncherGroup,
                original.ActiveProfileId+"/"+original.Groups.Single().Id,"#27554F","grid");
            profile=deck.SetKey(profile.ActivePageId,0,key);
            var share=LauncherShare.Create(original,new("midnight","geuttun-cheer","pink"),profile,true,true,true,true,false,false);
            var path=Path.Combine(dir.FullName,"test"+LauncherShare.Extension);
            share.Write(path);
            var text=File.ReadAllText(path);
            Pass(!text.Contains("private") && !text.Contains("token") && !text.Contains("share-source") &&
                !text.Contains(LauncherWorkspace.Here) && !text.Contains(Screens[0].Id) && !text.Contains(original.Groups[0].Id),
                "sharing omits targets, secrets, layout and original IDs");
            foreach(var data in new[]{Encoding.UTF8.GetBytes(text.Replace("\"Version\":1","\"Version\":2")),
                Encoding.UTF8.GetBytes(text.Replace("\"Version\":1","\"Version\":1,\"Command\":\"bad\"")),new byte[4*1024*1024+1]})
            {
                try { LauncherShare.Parse(data); throw new Exception("hostile bundle accepted"); }
                catch(InvalidDataException) { }
            }
            var bundle=LauncherShare.Read(path);
            var target=new QuickLauncherStore(dir.FullName,"share-target");
            try { target.ImportShare(0,bundle,[],null,true,true); throw new Exception(); }
            catch(ArgumentException) { }
            Pass(target.Read().Revision==0 && bundle.Links.Length==1,"preview, missing target and strict schema");
            var receipt=target.ImportShare(0,bundle,new(){[(2,0)]=Items[1]},null,true,true);
            var linked=target.LinkedDeck.Read();
            Pass(receipt.State.Groups.Single().Workspace!=null && target.ReadAppearance().Tint=="pink" &&
                linked.Pages.Single().Keys[0].Target==receipt.State.ActiveProfileId+"/"+receipt.State.Groups.Single().Id,
                "workspace theme and relinked deck copy");
            Pass(receipt.Undo().Groups.Count==0 && target.LinkedDeck.Profiles(target.LinkedDeck.Read()).Count==1 &&
                target.ReadAppearance().Tint!="pink","bundle rollback without launching");

            var collision = new QuickLauncherStore(dir.FullName, "share-restore");
            var pending = collision.ImportShare(0, bundle, new() { [(2,0)] = Items[1] }, null, true, true);
            var file = collision.FilePath;
            var replacement = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(file))!;
            replacement["Profiles"]![0]!["Name"] = "다른 창에서 저장";
            File.WriteAllText(file + ".new", replacement.ToJsonString());
            File.Move(file + ".new", file, true);
            var latest = File.ReadAllBytes(file);
            var deckBytes = File.ReadAllBytes(collision.LinkedDeck.FilePath);
            try { pending.Undo(); throw new Exception("A stale import undo replaced the other window's data."); }
            catch (QuickLauncherStore.HistoryConflict) { }
            Pass(latest.SequenceEqual(File.ReadAllBytes(file)) && deckBytes.SequenceEqual(File.ReadAllBytes(collision.LinkedDeck.FilePath)) &&
                collision.ReadAppearance().Tint == "pink", "same-revision restore prevents undo across launcher, deck and theme");
        }
        finally { dir.Delete(true); }
    }
}
