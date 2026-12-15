using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record TodoRepeat(string Mode, int[] Weekdays, int[] MonthDays, string[] Dates)
{
    internal static TodoRepeat Once(bool anytime) => new(anytime ? "unscheduled" : "once", [], [], []);
}

internal sealed record QuickTodo(string Id, string Title, string Note, string CategoryId, string StartDate,
    string Time, TodoRepeat Recurrence, string[] CompletedDates, string CreatedAt, string UpdatedAt)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
    internal const string Anytime = "__anytime__";
    internal bool IsAnytime => Recurrence.Mode == "unscheduled";
    internal bool Occurs(string key)
    {
        if (key == Anytime) return IsAnytime;
        if (IsAnytime || !DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return false;
        if (Recurrence.Mode == "dates") return Recurrence.Dates.Contains(key);
        if (string.CompareOrdinal(key, StartDate) < 0 || StartDate.Length == 0) return false;
        return Recurrence.Mode switch
        {
            "daily" => true,
            "weekly" => Recurrence.Weekdays.Contains((int)date.DayOfWeek),
            "monthly" => Recurrence.MonthDays.Contains(date.Day),
            _ => key == StartDate
        };
    }

    internal QuickTodo SetCompleted(string key, bool completed) => this with
    {
        CompletedDates = (completed ? CompletedDates.Append(key) : CompletedDates.Where(date => date != key))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
    };
}

internal sealed record QuickTodoCategory(string Id, string Label, string Color, string CreatedAt, string UpdatedAt)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

internal sealed record TodoChange(string Type, QuickTodo? Task = null, QuickTodoCategory? Category = null,
    string? DateKey = null, bool Completed = false)
{
    internal static TodoChange Create(QuickTodo task) => new("task", Task: task);
    internal static TodoChange Create(QuickTodoCategory category) => new("category", Category: category);
    internal static TodoChange Complete(QuickTodo task, string key, bool done) => new("completion", task, DateKey: key, Completed: done);
}

internal sealed record TodoOperation(long Sequence, TodoChange Change, List<QuickTodo>? DependentTasks = null,
    bool LegacyCopy = false, DateTimeOffset? ResetGeneration = null);
internal sealed record RetainedTodos(DateTimeOffset ResetAt, List<QuickTodo> Tasks, List<QuickTodoCategory> Categories);
internal sealed record TodoLegacyReceipt(string ClientId, long PreviousSequence, long ConfirmedSequence, string? Result);

internal sealed class TodoJournal
{
    [JsonRequired] public int Version { get; init; } = 1;
    public string? Owner { get; set; }
    [JsonRequired] public string ClientId { get; set; } = Guid.NewGuid().ToString();
    [JsonRequired] public long Sequence { get; set; }
    [JsonRequired] public long Revision { get; set; }
    public long? VerifiedAt { get; set; }
    public bool Revoked { get; set; }
    [JsonRequired] public List<QuickTodo> Tasks { get; set; } = [];
    [JsonRequired] public List<QuickTodoCategory> Categories { get; set; } = [];
    [JsonRequired] public List<TodoOperation> Pending { get; set; } = [];
    [JsonRequired] public List<TodoOperation> Conflicts { get; set; } = [];
    public List<TodoOperation> Retained { get; set; } = [];
    public List<RetainedTodos> RetainedCopies { get; set; } = [];
    public Dictionary<string, string> ExcludedLegacyRows { get; set; } = [];
    public bool LegacyPendingHeld { get; set; }
    public bool LegacyResumeRequested { get; set; }
    public TodoLegacyReceipt? ArchivedLegacyReceipt { get; set; }
    public DateTimeOffset? CommittedThrough { get; set; }

    internal TodoJournal WithPending()
    {
        var result = new TodoJournal { Tasks = [.. Tasks], Categories = [.. Categories], Conflicts = Conflicts, Revoked = Revoked };
        foreach (var item in Pending) result.Apply(item.Change);
        return result;
    }

    internal void Apply(TodoChange change)
    {
        if (change.Category is { } category)
        {
            if (!Categories.Any(item => item.Id == category.Id)) Categories.Add(category);
            return;
        }
        var task = change.Task!;
        var index = Tasks.FindIndex(item => item.Id == task.Id);
        if (change.Type == "task")
        {
            if (index < 0) Tasks.Insert(0, task);
            return;
        }
        var completed = (index < 0 ? task : Tasks[index]).SetCompleted(change.DateKey!, change.Completed);
        if (index < 0) Tasks.Insert(0, completed);
        else Tasks[index] = completed;
    }
}

internal sealed class TodoStore(string root, string? uid, Action? checkSession = null,
    Func<DateTimeOffset?>? resetGeneration = null)
{
    internal static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private readonly string owner = uid == null ? "guest" : "account:" + uid;
    private static string PathFor(string root, string? uid) => Path.Combine(root, "NativeTodo",
        uid == null ? "guest.json" : "account-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uid))) + ".json");
    internal string FilePath => PathFor(root, uid);
    internal DateTimeOffset? AppliedGeneration => resetGeneration?.Invoke();
    private readonly WidgetSettingsFile<TodoJournal> file = new(PathFor(root, uid));
    internal bool Exists => file.Exists;
    internal string? Uid => uid;
    internal event Action? Changed;

    private void Validate(TodoJournal journal)
    {
        if (journal.Version != 1 || !TodoFirestore.ValidId(journal.ClientId) ||
            journal.Owner != owner || journal.Sequence < 0 || journal.Revision < 0 || journal.ExcludedLegacyRows == null ||
            journal.Pending == null || journal.Conflicts == null || journal.Tasks == null || journal.Categories == null ||
            uid == null && (journal.Pending.Count != 0 || journal.Conflicts.Count != 0 || journal.Revoked || journal.LegacyPendingHeld ||
                journal.LegacyResumeRequested || journal.ArchivedLegacyReceipt != null) ||
            !journal.Tasks.All(Valid) || !journal.Categories.All(Valid) ||
            !journal.Pending.All(Valid) || !journal.Conflicts.All(Valid) ||
            !journal.Pending.Select(entry => entry.Sequence).SequenceEqual(journal.Pending.Select(entry => entry.Sequence).Distinct().Order()) ||
            journal.Conflicts.Select(entry => entry.Sequence).Concat(journal.Pending.Select(entry => entry.Sequence)).Any(seq => seq > journal.Sequence))
            throw new InvalidDataException("할 일 저장 형식을 확인할 수 없어요.");
    }

    internal static bool Valid(QuickTodo? task) => task != null && TodoFirestore.ValidId(task.Id) &&
        task.Title != null && task.Note != null && task.Time != null && task.CategoryId != null && task.StartDate != null &&
        task.CreatedAt != null && task.UpdatedAt != null && task.CompletedDates != null && task.Recurrence is { } repeat &&
        repeat.Mode is "unscheduled" or "once" or "daily" or "weekly" or "monthly" or "dates" &&
        repeat.Dates != null && repeat.Weekdays != null && repeat.MonthDays != null;
    internal static bool Valid(QuickTodoCategory? item) => item != null && TodoFirestore.ValidId(item.Id) &&
        item.Label != null && item.Color != null && item.CreatedAt != null && item.UpdatedAt != null;
    internal static bool Valid(TodoOperation? entry) => entry is { Sequence: > 0, Change: { } change } &&
        (entry.DependentTasks?.All(Valid) ?? true) && (change.Type switch
        {
            "category" => Valid(change.Category) && change.Task == null,
            "task" => Valid(change.Task) && change.Category == null,
            "completion" => Valid(change.Task) && change.Category == null && !string.IsNullOrEmpty(change.DateKey),
            _ => false
        });

    internal void Initialize(TodoJournal? source)
    {
        checkSession?.Invoke();
        var journal = source ?? new();
        journal.Owner = owner;
        file.ReadOrUpdate(() => journal, inspect: state => Validate(state), persistNew: true,
            shouldWrite: () => { checkSession?.Invoke(); return true; });
        Changed?.Invoke();
    }

    internal TodoJournal Read() => file.ReadOrUpdate(() => throw new IOException("할 일 이관을 먼저 완료해 주세요."),
        inspect: state => { checkSession?.Invoke(); Validate(state); });

    private void Change(Func<TodoJournal, bool> change)
    {
        var changed = false;
        file.ReadOrUpdate(() => throw new IOException("할 일 이관을 먼저 완료해 주세요."),
            inspect: state => { checkSession?.Invoke(); Validate(state); },
            change: state => { if (changed = change(state)) state.Revision++; },
            shouldWrite: () => { checkSession?.Invoke(); return changed; });
        if (changed) Changed?.Invoke();
    }

    private void Append(TodoJournal state, TodoChange change)
    {
        if (state.Revoked) throw new InvalidOperationException("계정 연결을 확인해 주세요.");
        if (uid == null) state.Apply(change);
        else state.Pending.Add(new(++state.Sequence, change, ResetGeneration: resetGeneration?.Invoke()));
    }

    internal void Save(TodoChange change) => Change(state => { Append(state, change); return true; });

    internal bool UndoCompletion(QuickTodo expected, string key)
    {
        bool applied = false;
        Change(state =>
        {
            // Re-read under the journal lock. A stale click must not resurrect a deleted task.
            var current = state.WithPending().Tasks.FirstOrDefault(t => t.Id == expected.Id && t.CreatedAt == expected.CreatedAt);
            if (state.Revoked || current == null || !current.Occurs(key) || !current.CompletedDates.Contains(key)) return false;
            Append(state, TodoChange.Complete(current, key, false));
            return applied = true;
        });
        return applied;
    }

    internal void RetireBefore(DateTimeOffset reset, bool includeCopies = false)
    {
        if (!Exists) return;
        Change(state =>
        {
            bool Older(TodoOperation op) => op.ResetGeneration == null || op.ResetGeneration < reset;
            var retired = state.Pending.Concat(state.Conflicts).Where(Older).ToArray();
            var savedCopy = includeCopies && state.RetainedCopies.All(copy => copy.ResetAt != reset);
            if (savedCopy)
            {
                var copy = state.WithPending();
                state.RetainedCopies.Add(new(reset, copy.Tasks, copy.Categories));
            }
            state.Retained.AddRange(retired);
            state.Pending.RemoveAll(Older);
            state.Conflicts.RemoveAll(Older);
            var held = state.LegacyPendingHeld;
            state.LegacyPendingHeld = state.LegacyResumeRequested = false;
            return savedCopy || held || retired.Length != 0;
        });
    }

    internal void RequestLegacyResume() => Change(state =>
    {
        if (!state.LegacyPendingHeld || state.LegacyResumeRequested || state.Revoked) return false;
        return state.LegacyResumeRequested = true;
    });

    internal void ResumeLegacy(string client, TodoFirestore.Receipt receipt) => Change(state =>
    {
        if (!state.LegacyPendingHeld || !state.LegacyResumeRequested || state.Revoked || state.ClientId != client) return false;
        var previousSequence = state.Pending.Count == 0 ? state.Sequence : state.Pending[0].Sequence - 1;
        state.ArchivedLegacyReceipt = new(client, previousSequence, receipt.Sequence, receipt.Result);
        var old = new TodoJournal();
        foreach (var entry in TodoProfileMigration.ReadHeldOperations(state.ExcludedLegacyRows, previousSequence))
        {
            if (entry.Sequence > receipt.Sequence || entry.Sequence == receipt.Sequence && receipt.Result == "conflict")
                old.Apply(entry.Change);
        }
        foreach (var category in old.Categories)
        {
            var dependents = old.Tasks.Where(task => task.CategoryId == category.Id)
                .Select(task => task with { Id = Guid.NewGuid().ToString() }).ToList();
            state.Conflicts.Add(new(++state.Sequence, TodoChange.Create(category), dependents, LegacyCopy: true));
        }
        foreach (var task in old.Tasks.Where(task => old.Categories.All(category => category.Id != task.CategoryId)))
            state.Conflicts.Add(new(++state.Sequence, TodoChange.Create(task), LegacyCopy: true));

        // Every new edit was saved locally while sending was suspended. Keep its identity and order,
        // and retire the previous receipt address without advancing or overwriting it.
        state.ClientId = Guid.NewGuid().ToString();
        state.LegacyPendingHeld = state.LegacyResumeRequested = false;
        return true;
    });

    internal void Deny() => Change(state =>
    {
        if (state.Revoked) return false;
        state.Revoked = true;
        state.Tasks.Clear();
        state.Categories.Clear();
        state.VerifiedAt = null;
        return true;
    });

    internal bool Receive(List<QuickTodo> tasks, List<QuickTodoCategory> categories, DateTimeOffset seen)
    {
        var accepted = false;
        Change(state =>
        {
            if (state.CommittedThrough > seen) return false;
            state.Tasks = tasks;
            state.Categories = categories;
            state.VerifiedAt = seen.ToUnixTimeMilliseconds();
            state.CommittedThrough = seen;
            state.Revoked = false;
            return accepted = true;
        });
        return accepted;
    }

    internal void Acknowledge(string client, TodoOperation sent, TodoFirestore.Outcome result) => Change(state =>
    {
        if (state.Revoked || state.ClientId != client || state.Pending.FirstOrDefault()?.Sequence != sent.Sequence) return false;
        state.Pending.RemoveAt(0);
        if (result.Result == "applied" && result.Time is { } time &&
            (state.CommittedThrough == null || state.CommittedThrough < time))
        {
            if (result.Applied?.Task is { } task)
            {
                state.Tasks.RemoveAll(item => item.Id == task.Id);
                state.Tasks.Add(task);
            }
            else if (result.Applied != null) state.Apply(result.Applied);
            state.CommittedThrough = time;
        }
        if (result.Result == "conflict") RecoverDependencies(state, sent);
        return true;
    });

    private static void RecoverDependencies(TodoJournal state, TodoOperation sent)
    {
        var backup = new TodoJournal();
        if (sent.Change.Type != "category") backup.Apply(sent.Change);
        state.Pending.RemoveAll(item =>
        {
            var next = item.Change;
            var dependent = sent.Change.Category is { } category && next.Type == "task" && next.Task?.CategoryId == category.Id ||
                next.Type == "completion" && backup.Tasks.Any(task => task.Id == next.Task?.Id);
            if (dependent) backup.Apply(next);
            return dependent;
        });
        state.Conflicts.Add(sent.Change.Type == "category" ? sent with { DependentTasks = backup.Tasks }
            : new(sent.Sequence, TodoChange.Create(backup.Tasks[0]), ResetGeneration: sent.ResetGeneration));
    }

    internal void Resolve(long sequence, bool copy) => Change(state =>
    {
        var conflict = state.Conflicts.FirstOrDefault(item => item.Sequence == sequence);
        if (conflict == null || state.Revoked) return false;
        if (!copy && conflict.LegacyCopy)
        {
            state.Conflicts.Remove(conflict);
            return true;
        }
        var stamp = DateTimeOffset.UtcNow.ToString("O");
        var id = Guid.NewGuid().ToString();
        var categoryId = "";
        if (copy && conflict.Change.Category is { } category)
        {
            categoryId = id;
            Append(state, TodoChange.Create(category with { Id = id, CreatedAt = stamp, UpdatedAt = stamp }));
        }
        else if (copy && conflict.Change.Task is { } task)
        {
            if (conflict.Change.Type == "completion") task = task.SetCompleted(conflict.Change.DateKey!, conflict.Change.Completed);
            Append(state, TodoChange.Create(task with { Id = id, CreatedAt = stamp, UpdatedAt = stamp }));
        }
        foreach (var task in conflict.DependentTasks ?? []) Append(state, TodoChange.Create(task with { CategoryId = categoryId }));
        state.Conflicts.Remove(conflict);
        return true;
    });
}
