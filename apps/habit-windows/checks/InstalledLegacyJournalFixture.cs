using System.IO;
using ProPig.Habits;

// The development-upgrade job compiles this fixture against the previous MSIX assembly.
internal static class InstalledLegacyJournalFixture
{
    internal static void Seed(string uid)
    {
        if (DesktopShortcut.CurrentApplicationId()?.StartsWith("ProPig.Habits.Development_", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Use the installed development package to create the legacy journals.");

        var root = FirebaseHabits.AppDirectory;
        var day = FirebaseHabits.Today;
        var notes = new AccountMemoStore(root, uid);
        notes.Initialize([], () => { });
        var empty = LocalMemo.New("old-memo");
        notes.Save(empty, empty with { Content = "Synthetic old memo" }, creating: true);

        var todo = new TodoStore(root, uid);
        todo.Initialize(null);
        var stamp = DateTimeOffset.UtcNow.ToString("O");
        todo.Save(TodoChange.Create(new QuickTodo("old-task", "Synthetic old task", "", "", day.ToString("yyyy-MM-dd"),
            "", TodoRepeat.Once(anytime: false), [], stamp, stamp)));

        var habit = new Habit("old-habit", "Synthetic old habit", "Fixture", 0x42D392, 1, false);
        var ledger = new HabitLedger(root, uid);
        ledger.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>> { [day] = [habit] });
        ledger.Set(day, habit, true);

        var cache = Path.Combine(root, "bucket-native-v1");
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, PublicWidgetView.AccountProfileName(uid) + ".json"), "{\"items\":[]}");
        Console.WriteLine("PASS the previous installed product wrote its own memo, to-do and habit journals.");
    }
}
