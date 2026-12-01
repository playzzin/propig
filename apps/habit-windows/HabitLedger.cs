using System.IO;

namespace ProPig.Habits;

// Habit contents are user data. Each owner has a separate journal, including the persistent local guest.
internal sealed class HabitLedger(string root, string? uid)
{
    internal sealed record Edit(DateOnly Day, string Id, bool Value, Guid Revision);
    internal sealed class Book
    {
        public Habit[] Templates { get; set; } = [];
        public Dictionary<DateOnly, Habit[]> Dates { get; set; } = new();
        public List<Edit> Pending { get; set; } = [];
    }

    private readonly WidgetSettingsFile<Book> file = new(Path.Combine(root, "HabitRecords", PublicWidgetView.AccountProfileName(uid) + ".json"));
    internal Book Read() => file.ReadOrUpdate(() => new());

    internal static IReadOnlyDictionary<DateOnly, IReadOnlyList<Habit>> Rows(Book book, IEnumerable<DateOnly> days) =>
        days.Distinct().ToDictionary(day => day, day =>
        {
            var rows = book.Dates.GetValueOrDefault(day) ?? book.Templates;
            var edits = book.Pending.Where(edit => edit.Day == day).ToDictionary(edit => edit.Id);
            return (IReadOnlyList<Habit>)rows.Select(habit => edits.TryGetValue(habit.Id, out var edit)
                ? habit with { Checked = edit.Value } : habit).ToArray();
        });

    internal Book AddGuest(string name)
    {
        if (uid != null || string.IsNullOrWhiteSpace(name) || name.Length > 80) throw new InvalidOperationException();
        return file.ReadOrUpdate(() => new(), book =>
        {
            if (book.Templates.Length >= 5) throw new InvalidOperationException("게스트 습관은 다섯 개까지 추가할 수 있습니다.");
            var habit = new Habit(Guid.NewGuid().ToString("N"), name.Trim(), "이 PC의 습관", 0x42D392, book.Templates.Length + 1, false);
            book.Templates = [.. book.Templates, habit];
            foreach (var day in book.Dates.Keys.ToArray()) book.Dates[day] = [.. book.Dates[day], habit];
        });
    }

    internal Book Set(DateOnly day, Habit habit, bool value) => file.ReadOrUpdate(() => new(), book =>
    {
        if (day > FirebaseHabits.Today || !book.Templates.Any(row => row.Id == habit.Id)) throw new InvalidOperationException();
        if (uid == null)
        {
            book.Dates[day] = (book.Dates.GetValueOrDefault(day) ?? book.Templates).Select(row =>
                row.Id == habit.Id ? row with { Checked = value } : row).ToArray();
            return;
        }
        book.Pending.RemoveAll(edit => edit.Day == day && edit.Id == habit.Id);
        book.Pending.Add(new(day, habit.Id, value, Guid.NewGuid()));
    });

    internal Book Merge(IReadOnlyDictionary<DateOnly, IReadOnlyList<Habit>> server, IEnumerable<Edit>? confirmed = null) =>
        file.ReadOrUpdate(() => new(), book =>
    {
        if (confirmed != null)
        {
            var acknowledged = confirmed.Where(edit => server.GetValueOrDefault(edit.Day)?.Any(row =>
                row.Id == edit.Id && row.Checked == edit.Value) == true).Select(edit => edit.Revision).ToHashSet();
            book.Pending.RemoveAll(edit => acknowledged.Contains(edit.Revision));
        }
        foreach (var (day, rows) in server) book.Dates[day] = rows.ToArray();
        if (server.Values.FirstOrDefault() is { } rowsForDay)
            book.Templates = rowsForDay.Select(row => row with { Checked = false }).ToArray();
    });
}
