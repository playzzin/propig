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
        Check(GeuttunDeckLiveFace.Todos(4) == new GeuttunDeckLiveFace.Reading("4\n남음", "오늘 남은 할 일 4개") &&
            GeuttunDeckLiveFace.Todos(0).Spoken == "오늘 남은 할 일 없음", "To-do keys count what is left today.");
        Check(GeuttunDeckLiveFace.AiUsage("Codex", 61.6) == new GeuttunDeckLiveFace.Reading("Codex\n62%", "Codex 한도 62% 남음") &&
            GeuttunDeckLiveFace.AiUsage("Codex", 130)!.Value.Text.EndsWith("100%") &&
            GeuttunDeckLiveFace.AiUsage(null, 50) == null && GeuttunDeckLiveFace.AiUsage("Codex", double.NaN) == null,
            "AI usage keys show the tightest remaining limit and never an invalid value.");
        Check(GeuttunDeckLiveFace.Supports(new("습관", "widget", "habit-daily", "#000000", "star")) &&
            GeuttunDeckLiveFace.Supports(new("할 일", "widget", "todo", "#000000", "star")) &&
            GeuttunDeckLiveFace.Supports(new("AI", "widget", "usage", "#000000", "star")) &&
            !GeuttunDeckLiveFace.Supports(new("AI", "widget", "usage", "#000000", "star", "data:image/png;base64,AA==")) &&
            !GeuttunDeckLiveFace.Supports(new("메모", "widget", "memo", "#000000", "note")),
            "Only record widgets without a custom picture use live faces.");

        int habitReads = 0, todoReads = 0, usageReads = 0;
        bool failTodos = true;
        var sources = new GeuttunDeckLiveSources(
            () => { habitReads++; return GeuttunDeckLiveFace.Habits(1, 2); },
            () => { todoReads++; if (failTodos) throw new System.IO.IOException("locked"); return GeuttunDeckLiveFace.Todos(2); },
            () => { usageReads++; return null; });
        using var sampler = new GeuttunDeckLiveSampler(() => true, () => { }, sources: sources);
        sampler.Start(sampleSystem: false, sampleRecords: true);
        Check(habitReads == 1 && todoReads == 1 && usageReads == 1, "Starting reads every record source once.");
        Check(sampler.ReadingFor("habit-daily")?.Text == "1/2\n습관" && sampler.ReadingFor("todo") == null && sampler.ReadingFor("usage") == null,
            "A failing or empty source shows the icon instead of a value.");
        sampler.Start(sampleSystem: false, sampleRecords: true);
        Check(habitReads == 1, "Starting again with the same targets does not reread.");
        sampler.Stop();
        Check(!sampler.IsRunning && sampler.ReadingFor("habit-daily") == null, "Stopping clears record values so none look current later.");
        failTodos = false;
        sampler.Start(sampleSystem: false, sampleRecords: true);
        Check(sampler.ReadingFor("todo")?.Text == "2\n남음" && habitReads == 2, "Restarting reads fresh values.");
        sampler.Start(sampleSystem: false, sampleRecords: false);
        Check(sampler.ReadingFor("todo") == null, "Removing the last record key stops showing record values.");

        using var withoutSources = new GeuttunDeckLiveSampler(() => true, () => { });
        withoutSources.Start(sampleSystem: false, sampleRecords: true);
        Check(withoutSources.ReadingFor("habit-daily") == null, "Hosts without account data keep icon faces.");
        Console.WriteLine("PASS XL live record keys: habit progress, to-dos left, tightest AI limit, picture opt-out, failure fallback and cadence.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
