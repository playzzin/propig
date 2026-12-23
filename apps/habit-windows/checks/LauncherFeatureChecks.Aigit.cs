using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    // Deliberately opt in. Only headers are requested and no names, identifiers or text go to logs.
    private static async Task RoomsReadOnly()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(42));
        var list = await AigitClient.Call("aigit_rooms", new { }, deadline.Token);
        var rooms = AigitRoom.Parse(list);
        Pass(rooms.Length != 0 || list.Trim() == "방이 없습니다", "installed AIGIT returned a readable room list");
        if (rooms.Length == 0) { Console.WriteLine("SKIP no active room header"); return; }
        var id = rooms[0].Id;
        var text = await AigitClient.Call("aigit_read", new { room = id, after = int.MaxValue, wait_seconds = 0 }, deadline.Token);
        var feed = AigitFeed.Parse(id, text);
        Pass(feed.Room == id && feed.Messages.Count == 0, "connected room header parsed without requesting chat history");
    }

    private static async Task PipeChecks()
    {
        const string notice = """{"jsonrpc":"2.0","method":"notifications/message"}""" + "\n";
        static string Reply(int id, string value) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"name\":\"" + value + "\"}}\n";
        static AigitClient.Replies Pipe(string contents) => new(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(contents)));
        var title = new string('한', 1800);
        var read = Pipe(notice + Reply(1, "에이지트") + notice + Reply(2, title));
        Pass((await read.Read(1, default)).GetProperty("name").GetString() == "에이지트" &&
            (await read.Read(2, default)).GetProperty("name").GetString() == title,
            "AIGIT notifications, batched replies and Korean split between pipe reads");
        foreach (var bad in new[] { Reply(2, "wrong"), Reply(1, "cut").TrimEnd(), new string('x', 524289),
            string.Concat(Enumerable.Repeat(notice, 33)) + Reply(1, "noise"),
            """{"jsonrpc":"2.0","id":1,"result":{"isError":true}}""" + "\n" })
        {
            try { await Pipe(bad).Read(1, default); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Accepted a mismatched, truncated, oversized or failed reply.");
        }
        Pass(true, "AIGIT rejects mismatched, incomplete, oversized and error replies");
        try { await Pipe(Reply(1, "stale")).Read(1, new CancellationToken(true)); }
        catch (OperationCanceledException) { Pass(true, "AIGIT cancellation discards buffered output"); return; }
        throw new InvalidOperationException("Ignored cancellation.");
    }

    private static void Rooms()
    {
        PipeChecks().GetAwaiter().GetResult();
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
