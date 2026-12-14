using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void Rooms()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var store=new QuickLauncherStore(dir.FullName,null);
            var room=AigitRoom.Parse("📌 room_1  AI 회의  · 2명 · 2026\nuntrusted").Single();
            var request=AigitRequest.New(room.Id,"참가자A","초안");
            var feed=AigitFeed.Parse(room.Id,"「AI 회의」 room_1 · 참가자 참가자A, 참가자B\n#1 [방 주인] 확인\n#2 [참가자B] "+request.Id+
                "\n#3 [참가자A] "+request.Id+" 참고\n#4 [참가자A] PC 명령");
            Pass(feed.Messages.First().Owner && !feed.Messages.Last().Owner && feed.Participants.Length==2 &&
                request.Reply(feed)?.Number==3 && request.Message("초안").StartsWith("@참가자A "),"AIGIT room, live-format peers, owner display and correlated mention");
            LauncherPreferences.RememberRequest(store,request);
            bool blocked=false;
            try { LauncherPreferences.RememberRequest(store,AigitRequest.New(room.Id,"참가자A","초안")); }
            catch(InvalidOperationException) { blocked=true; }
            Pass(blocked && request.Expired(request.Sent.AddMinutes(11)) && store.Read().Groups.Count==0,"AIGIT duplicate guard, expiry, no commands");
            LauncherPreferences.For(store,p=>p.AiDraft="로컬 초안");
            Pass(LauncherPreferences.For(store).AiDraft=="로컬 초안","AIGIT offline draft");
        }
        finally { dir.Delete(true); }
    }
}
