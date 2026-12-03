using System.IO;

namespace ProPig.Habits;

// Habit contents are user data. Each owner has a separate journal, including the persistent local guest.
internal sealed class HabitLedger(string root, string? uid, Func<DateTimeOffset?>? resetGeneration = null)
{
    internal sealed record Edit(DateOnly Day, string Id, bool Value, Guid Revision, DateTimeOffset? ResetGeneration = null);
    internal sealed record RetainedHabits(DateTimeOffset ResetAt, Dictionary<DateOnly, Habit[]> Days);
    internal sealed class Book
    {
        public Habit[] Templates { get; set; } = [];
        public Dictionary<DateOnly, Habit[]> Dates { get; set; } = new();
        public List<Edit> Pending { get; set; } = [];
        public List<Edit> Retained { get; set; } = [];
        public List<RetainedHabits> RetainedCopies { get; set; } = [];
    }

    private static string PathFor(string root, string? uid) =>
        Path.Combine(root, "HabitRecords", PublicWidgetView.AccountProfileName(uid) + ".json");
    private readonly WidgetSettingsFile<Book> file = new(PathFor(root, uid));
    internal string FilePath => PathFor(root, uid);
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
        book.Retained.RemoveAll(edit => edit.Day == day && edit.Id == habit.Id);
        book.Pending.Add(new(day, habit.Id, value, Guid.NewGuid(), resetGeneration?.Invoke()));
    });

    internal void RetireBefore(DateTimeOffset reset, bool includeCopies = false)
    {
        if (!file.Exists) return;
        file.ReadOrUpdate(() => new(), book =>
        {
            if (includeCopies && book.RetainedCopies.All(copy => copy.ResetAt != reset))
                book.RetainedCopies.Add(new(reset, Rows(book, book.Dates.Keys.Append(FirebaseHabits.Today))
                    .ToDictionary(row => row.Key, row => row.Value.ToArray())));
            var old = book.Pending.Where(edit => edit.ResetGeneration == null || edit.ResetGeneration < reset).ToArray();
            book.Retained.AddRange(old);
            book.Pending.RemoveAll(old.Contains);
        });
    }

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
