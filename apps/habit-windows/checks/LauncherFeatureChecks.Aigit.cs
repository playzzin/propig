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
            Pass(request.Reply(feed with {Room="other"})==null &&
                request.Reply(feed with {Messages=[new(1,"참가자A",request.Id+"x")]})==null,
                "AIGIT ignores a different room and partial request ids");
            bool blocked=false,overwritten=false;
            try { LauncherPreferences.RememberRequest(store,AigitRequest.New(room.Id,"참가자A","초안"),()=>overwritten=true); }
            catch(InvalidOperationException) { blocked=true; }
            Pass(blocked && !overwritten && request.Expired(request.Sent.AddMinutes(11)) && store.Read().Groups.Count==0,"AIGIT duplicate guard, expiry, no commands");
            try { LauncherPreferences.RememberRequest(store,AigitRequest.New(room.Id,"참가자B","새 초안"),()=>throw new IOException()); }
            catch(IOException) { }
            Pass(LauncherPreferences.For(store).Requests is [var kept] && kept.Id==request.Id,
                "failed clipboard write creates no request");
            Save(store);
            string safe=AigitRequest.WorkspacePrompt(store.Read().Groups.Single());
            Pass(safe.Contains("창 3개, 화면 4개") && !safe.Contains("청연") && !safe.Contains("제논") &&
                !safe.Contains("Fixture") && !safe.Contains("erp.invalid"),"AI workspace draft omits names, aliases, folders and URLs");
            LauncherPreferences.For(store,p=>p.AiDraft="로컬 초안");
            Pass(LauncherPreferences.For(store).AiDraft=="로컬 초안","AIGIT offline draft");
        }
        finally { dir.Delete(true); }
    }
}
