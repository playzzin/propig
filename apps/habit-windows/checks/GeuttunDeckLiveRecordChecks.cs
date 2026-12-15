using ProPig.Habits;

// Live habit, to-do and AI usage keys: text, fallbacks and sampling cadence without account data.
internal static class GeuttunDeckLiveRecordChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is not ["--xl-live-records"]) return false;
        DesktopLayerChecks.RunSta(Run);
        return true;
    }

    private static void Run()
    {
        Check(GeuttunDeckLiveFace.Habits(3, 5) == new GeuttunDeckLiveFace.Reading("3/5\n습관", "오늘 습관 5개 중 3개 완료") &&
            GeuttunDeckLiveFace.Habits(5, 5)!.Value.Spoken == "오늘 습관 5개 모두 완료" && GeuttunDeckLiveFace.Habits(0, 0) == null,
            "Habit keys show today's progress and fall back to the icon without habits.");
        Check(GeuttunDeckLiveFace.Todos(4) == new GeuttunDeckLiveFace.Reading("4\n남음", "오늘 일정 중 남은 할 일 4개") &&
            GeuttunDeckLiveFace.Todos(0).Spoken == "오늘 일정 중 남은 할 일 없음", "To-do keys count what is left on today's schedule.");
        Check(GeuttunDeckLiveFace.AiUsage("Codex", 61.6) == new GeuttunDeckLiveFace.Reading("Codex\n62%", "Codex 5시간 한도 62% 남음") &&
            GeuttunDeckLiveFace.AiUsage("Codex", 130)!.Value.Text.EndsWith("100%") &&
            GeuttunDeckLiveFace.AiUsage(null, 50) == null && GeuttunDeckLiveFace.AiUsage("Codex", double.NaN) == null,
            "AI usage keys show the tightest 5-hour limit and never an invalid value.");
        Check(GeuttunDeckLiveFace.Supports(new("습관", "widget", "habit-daily", "#000000", "star")) &&
            GeuttunDeckLiveFace.Supports(new("할 일", "widget", "todo", "#000000", "star")) &&
            GeuttunDeckLiveFace.Supports(new("할 일", "widget", "todo-planner", "#000000", "star")) &&
            GeuttunDeckLiveFace.LiveTarget("todo-planner") == "todo" &&
            !GeuttunDeckLiveFace.Supports(new("메모", "widget", "memo-workspace", "#000000", "note")) &&
            GeuttunDeckLiveFace.Supports(new("AI", "widget", "usage", "#000000", "star")) &&
            !GeuttunDeckLiveFace.Supports(new("AI", "widget", "usage", "#000000", "star", "data:image/png;base64,AA==")) &&
            !GeuttunDeckLiveFace.Supports(new("메모", "widget", "memo", "#000000", "note")),
            "Only record widgets without a custom picture use live faces.");

        int habitReads = 0, todoChecks = 0, todoReads = 0, usageReads = 0;
        bool failTodos = true, denyTodos = false;
        var uiThread = Environment.CurrentManagedThreadId;
        var backgroundRead = false;
        var sources = new GeuttunDeckLiveSources(
            () => { habitReads++; return GeuttunDeckLiveFace.Habits(1, 2); },
            () =>
            {
                todoChecks++;
                if (denyTodos) return null;
                return () =>
                {
                    todoReads++;
                    backgroundRead |= Environment.CurrentManagedThreadId != uiThread;
                    if (failTodos) throw new System.IO.IOException("locked");
                    return GeuttunDeckLiveFace.Todos(2);
                };
            },
            () => { usageReads++; throw new OperationCanceledException(); });
        void Settle(GeuttunDeckLiveSampler sampler)
        {
            sampler.PendingRead?.Wait(5_000);
            sampler.SampleNow();
        }
        using var sampler = new GeuttunDeckLiveSampler(() => true, () => { }, sources: sources);
        sampler.Start(sampleSystem: false, ["habit-daily"]);
        Check(habitReads == 1 && todoChecks == 0 && usageReads == 0, "Only the sources of keys on screen are read.");
        sampler.Start(sampleSystem: false, ["habit-daily", "todo", "usage", "memo"]);
        Settle(sampler);
        Check(todoChecks == 1 && todoReads == 1 && backgroundRead && usageReads == 1,
            "Adding record keys reads their sources; the to-do file is read off the UI thread.");
        Check(sampler.ReadingFor("habit-daily")?.Text == "1/2\n습관" && sampler.ReadingFor("todo") == null && sampler.ReadingFor("usage") == null,
            "A failing, cancelled or empty source shows the icon instead of a value.");
        sampler.Start(sampleSystem: false, ["usage", "todo", "habit-daily"]);
        Check(habitReads == 1, "Starting again with the same targets does not reread.");
        sampler.Stop();
        Check(!sampler.IsRunning && sampler.ReadingFor("habit-daily") == null, "Stopping clears record values so none look current later.");
        failTodos = false;
        sampler.Start(sampleSystem: false, ["todo", "habit-daily"]);
        Settle(sampler);
        Check(sampler.ReadingFor("todo")?.Text == "2\n남음" && habitReads == 2, "Restarting reads fresh values.");
        sampler.Start(sampleSystem: false, ["habit-daily"]);
        Check(sampler.ReadingFor("todo") == null, "Removing the to-do key stops showing its value.");
        sampler.Start(sampleSystem: false, ["habit-daily", "todo"]);
        Settle(sampler);
        denyTodos = true;
        sampler.Start(sampleSystem: false, ["habit-daily"]);
        sampler.Start(sampleSystem: false, ["habit-daily", "todo"]);
        Check(sampler.ReadingFor("todo") == null, "A denied or switched account clears the to-do value at once.");

        var throwing = new GeuttunDeckLiveSampler(() => throw new System.IO.IOException("cleanup file locked"), () => { }, sources: sources);
        throwing.Start(sampleSystem: false, ["habit-daily"]);
        Check(throwing.IsRunning, "The sampler starts while visible.");
        throwing.Dispose();

        using var withoutSources = new GeuttunDeckLiveSampler(() => true, () => { });
        withoutSources.Start(sampleSystem: false, ["habit-daily"]);
        Check(withoutSources.ReadingFor("habit-daily") == null, "Hosts without account data keep icon faces.");
        Console.WriteLine("PASS XL live record keys: habit progress, today's to-dos left, tightest 5-hour AI limit, picture opt-out, on-screen sources only, background to-do read, failure fallback and cadence.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
