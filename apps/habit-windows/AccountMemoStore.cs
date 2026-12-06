using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed record MemoFields(string Content, string Color, bool IsPinned, bool IsArchived)
{
    internal static MemoFields From(LocalMemo note) => new(note.Content, note.Color, note.IsPinned, note.IsArchived);

    internal LocalMemo ApplyTo(LocalMemo note) => note with
    {
        Content = Content, Color = Color, IsPinned = IsPinned, IsArchived = IsArchived
    };
}

internal sealed record AccountMemoRevision(MemoFields? Base, string Revision, bool Pending, bool Conflict,
    bool Recovery = false, bool AwaitingPresence = false, LocalMemo? Attempt = null,
    LocalMemo? ObservedConflict = null, bool ObservedDeletion = false, DateTimeOffset? CloudVersion = null,
    DateTimeOffset? ResetGeneration = null, bool Retained = false);

internal sealed class AccountMemoStore(string directory, string uid, Func<DateTimeOffset?>? resetGeneration = null)
    : LocalMemoStore(Path.Combine(directory, "account-memos", PublicWidgetView.AccountProfileName(uid) + ".json"))
{
    internal string Uid { get; } = uid.Length > 0 ? uid : throw new ArgumentException("Account required.", nameof(uid));
    internal DateTimeOffset? AppliedGeneration => resetGeneration?.Invoke();
    internal string JournalPrefix => "geuttun-local-memo:v1:account:" + EncodedUid + ":";
    internal string DraftPrefix => "geuttun-memo-draft:v1:" + EncodedUid + ":";
    private string EncodedUid => Uri.EscapeDataString(Uid)
        .Replace("%21", "!").Replace("%27", "'").Replace("%28", "(").Replace("%29", ")").Replace("%2A", "*");

    protected override void ValidateJournal(Journal journal)
    {
        base.ValidateJournal(journal);
        if (journal.Owner != Uid || journal.AccountRevisions is not { } revisions || revisions.Count != journal.Notes.Count ||
            revisions.Any(pair => !journal.Notes.TryGetValue(pair.Key, out var note) || pair.Value is not { } row ||
                row.Revision == null || row.Conflict != note.NeedsReview ||
                row.ObservedConflict != null && (!row.Conflict || row.ObservedConflict.Id != pair.Key || row.ObservedConflict.Content == null ||
                    !NativeMemo.Colors.ContainsKey(row.ObservedConflict.Color ?? "")) ||
                row.Attempt != null && (!row.Pending || row.Attempt.Id != pair.Key || row.Attempt.Content == null ||
                    !NativeMemo.Colors.ContainsKey(row.Attempt.Color ?? "")) ||
                row.Base != null && (row.Base.Content == null || !NativeMemo.Colors.ContainsKey(row.Base.Color ?? ""))))
            throw new InvalidDataException("이 PC의 계정 메모 저널을 확인하지 못했어요.");
    }

    internal void Initialize(Dictionary<string, string?> rows, Action checkAccount)
    {
        checkAccount();
        InitializeJournal(journal =>
        {
            journal.Owner = Uid;
            journal.AccountRevisions = new(StringComparer.Ordinal);
            foreach (var (key, encoded) in rows.Where(pair => pair.Key.StartsWith(JournalPrefix, StringComparison.Ordinal)))
            {
                var id = LegacyId(key, JournalPrefix);
                if (encoded == null) continue;
                var row = ReadLegacyRow(encoded);
                if (row == null) { journal.UnreadableLegacyUtf16.Add(key, encoded); continue; }
                if (row.Note.Id != id) throw new InvalidDataException("이전 메모의 주소를 확인하지 못했어요.");
                Put(journal, row.Note, new(row.Base, row.Revision, row.Pending, row.Conflict, row.Recovery, row.AwaitingPresence));
            }
            foreach (var (key, encoded) in rows.Where(pair => pair.Key.StartsWith(DraftPrefix, StringComparison.Ordinal)))
            {
                var id = LegacyId(key, DraftPrefix);
                if (encoded == null) continue;
                var raw = DecodeLegacyRow(encoded);
                try
                {
                    using var json = JsonDocument.Parse(raw);
                    var draft = json.RootElement;
                    if (draft.ValueKind != JsonValueKind.Object || !Text(draft, "id", 1) || !Text(draft, "content") ||
                        draft.GetProperty("id").GetString() != id ||
                        draft.TryGetProperty("previousContent", out _) && !Text(draft, "previousContent"))
                    {
                        journal.UnreadableLegacyUtf16.Add(key, encoded);
                        continue;
                    }
                    ImportDraft(journal, id, draft);
                }
                catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
                {
                    journal.UnreadableLegacyUtf16.Add(key, encoded);
                }
            }
            checkAccount();
        });
    }

    private static void ImportDraft(Journal journal, string id, JsonElement draft)
    {
        string? Read(string field) => Text(draft, field) ? draft.GetProperty(field).GetString() : null;
        static string Color(string? input) => input != null && NativeMemo.Colors.ContainsKey(input) ? input : "sun";
        var content = Read("content")!;
        var color = Color(Read("color"));
        var previous = Read("previousContent");
        var existing = journal.Notes.GetValueOrDefault(id);
        if (existing?.Content == content && existing.Color == color) return;
        // Preserve an existing unresolved conflict as well as pending edits when an older draft differs.
        var recovery = existing != null && (journal.AccountRevisions![id].Pending ||
            journal.AccountRevisions[id].Conflict || existing.Content != previous);
        var note = (existing ?? LocalMemo.New(id)) with { Id = recovery ? NewId() : id, Content = content, Color = color };
        var basis = previous == null || recovery ? null : MemoFields.From(note with
        {
            Content = previous, Color = Color(Read("previousColor"))
        });
        Put(journal, note, new(basis, NewId(), !recovery, recovery, recovery, !recovery && basis == null));
    }

    private static string NewId() => Guid.NewGuid().ToString("D");

    private static void Put(Journal journal, LocalMemo note, AccountMemoRevision revision)
    {
        journal.AccountRevisions![note.Id] = revision;
        journal.Notes[note.Id] = note with { NeedsReview = revision.Conflict };
    }

    private static bool IsPending(LocalMemo note, MemoFields? basis) =>
        basis != null ? MemoFields.From(note) != basis : !string.IsNullOrWhiteSpace(note.Content);

    protected override LocalMemo RecordEdit(Journal journal, LocalMemo saved, LocalMemo? current)
    {
        var revisions = journal.AccountRevisions!;
        var row = revisions.GetValueOrDefault(saved.Id) ?? new(null, NewId(), false, false, AwaitingPresence: true);
        if (row.Retained) throw new InvalidOperationException("보관된 메모입니다. 새 메모로 작성해 주세요.");
        revisions[saved.Id] = row with
        {
            Revision = row.Conflict ? row.Revision : NewId(),
            Pending = !row.Recovery && (row.Attempt != null || IsPending(saved, row.Base)),
            ResetGeneration = row.Pending || row.Conflict ? row.ResetGeneration : resetGeneration?.Invoke()
        };
        return saved with { NeedsReview = row.Conflict };
    }

    internal LocalMemo SaveConflictCopy(string id, LocalMemo expected)
    {
        LocalMemo? copy = null;
        ChangeJournal(journal =>
        {
            var row = journal.AccountRevisions!.GetValueOrDefault(id);
            if (row?.Conflict != true || row.Retained || !journal.Notes.TryGetValue(id, out var current) ||
                MemoFields.From(current) != MemoFields.From(expected) || string.IsNullOrWhiteSpace(current.Content))
                throw new InvalidDataException("복구할 메모가 바뀌었어요. 목록에서 다시 열어 주세요.");
            if (row.Attempt != null)
                throw new InvalidDataException("계정 동기화 결과를 확인한 뒤 사본을 저장해 주세요.");
            var copyId = row.Recovery ? id : MemoWindowTarget.IsValidId(row.Revision) && row.Revision != id ? row.Revision :
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id + ":" + row.Revision)));
            if (copyId != id && journal.Notes.ContainsKey(copyId))
                throw new InvalidDataException("사본 주소에 다른 메모가 있어요.");
            copy = current with { Id = copyId, IsArchived = false, NeedsReview = false, UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            Put(journal, copy, new(null, NewId(), true, false, AwaitingPresence: true, ResetGeneration: resetGeneration?.Invoke()));
            if (copyId == id) return;
            if (row.ObservedConflict is { } observed)
                Put(journal, observed, new(MemoFields.From(observed), NewId(), false, false, CloudVersion: row.CloudVersion));
            else if (!row.ObservedDeletion && row.Base != null)
                Put(journal, row.Base.ApplyTo(current), new(row.Base, NewId(), false, false));
            else
            {
                journal.Notes.Remove(id);
                journal.AccountRevisions!.Remove(id);
            }
        });
        NotifyChanged();
        return copy!;
    }

    internal string[] PendingIds(string? retryId) => ReadJournal().AccountRevisions!
        .Where(pair => pair.Value.Pending && (!pair.Value.Conflict || !pair.Value.Recovery && pair.Key == retryId))
        .Select(pair => pair.Key).ToArray();

    internal bool HasRemovedCopies(IReadOnlyDictionary<string, LocalMemo?> notes, DateTimeOffset readTime,
        IReadOnlyCollection<string>? changedIds)
    {
        if (changedIds != null && changedIds.All(notes.ContainsKey)) return false;
        var revisions = ReadJournal().AccountRevisions!;
        return (changedIds ?? (IReadOnlyCollection<string>)revisions.Keys).Any(id =>
            !notes.ContainsKey(id) && revisions.GetValueOrDefault(id) is { AwaitingPresence: false } row &&
            !Protected(row, readTime));
    }

    internal void RetireBefore(DateTimeOffset reset, bool includeCopies)
    {
        if (!Exists) return;
        var changed = false;
        ChangeJournal(journal =>
        {
            foreach (var (id, row) in journal.AccountRevisions!.ToArray())
            {
                if (row.Retained || !includeCopies && !row.Pending && !row.Conflict ||
                    row.ResetGeneration >= reset || row.CloudVersion >= reset && !row.Pending && !row.Conflict) continue;
                Put(journal, journal.Notes[id], row with { Retained = true, Pending = false, Attempt = null });
                changed = true;
            }
        }, () => changed);
        if (changed) NotifyChanged();
    }

    internal (LocalMemo Note, AccountMemoRevision Revision)? TakeAttempt(string id, string? retryId, Action checkAccount)
    {
        (LocalMemo, AccountMemoRevision)? attempt = null;
        var changed = false;
        ChangeJournal(journal =>
        {
            checkAccount();
            var revisions = journal.AccountRevisions!;
            var row = revisions.GetValueOrDefault(id);
            if (row?.Pending != true || row.Recovery || row.Conflict && id != retryId) return;
            var note = row.Attempt ?? journal.Notes[id];
            if (row.Attempt == null)
            {
                revisions[id] = row = row with { Attempt = note };
                changed = true;
            }
            attempt = (note, row);
        }, () => changed);
        return attempt;
    }

    internal void FinishAttempt(string id, LocalMemo attempted, MemoFirestore.Outcome outcome, Action checkAccount)
    {
        var changed = false;
        ChangeJournal(journal =>
        {
            checkAccount();
            var row = journal.AccountRevisions!.GetValueOrDefault(id);
            // An old response cannot settle a different attempt or a resolved conflict.
            if (row?.Attempt is not { } sent || MemoFields.From(sent) != MemoFields.From(attempted)) return;
            var current = journal.Notes[id];
            if (outcome.Conflict)
                Put(journal, current, row with { Conflict = true, Attempt = null, ObservedConflict = outcome.Remote,
                    ObservedDeletion = outcome.Deleted, CloudVersion = outcome.Version ?? row.CloudVersion });
            else
            {
                var remote = outcome.Remote!;
                var committed = MemoFields.From(remote);
                var merged = remote with
                {
                    Content = current.Content == sent.Content ? remote.Content : current.Content,
                    Color = current.Color == sent.Color ? remote.Color : current.Color,
                    IsPinned = current.IsPinned == sent.IsPinned ? remote.IsPinned : current.IsPinned,
                    IsArchived = current.IsArchived == sent.IsArchived ? remote.IsArchived : current.IsArchived
                };
                Put(journal, merged, row with { Base = committed, Pending = IsPending(merged, committed),
                    Conflict = false, AwaitingPresence = false, Attempt = null, ObservedConflict = null, ObservedDeletion = false,
                    CloudVersion = outcome.Version ?? row.CloudVersion });
            }
            changed = true;
        }, () => changed);
        if (changed) NotifyChanged();
    }

    private static bool Protected(AccountMemoRevision row, DateTimeOffset? readTime) =>
        row.Pending || row.Conflict || row.Recovery || row.Retained || readTime.HasValue && row.CloudVersion > readTime;

    internal void CacheRemote(IReadOnlyDictionary<string, LocalMemo?> remote, Action checkAccount, DateTimeOffset? readTime = null,
        IReadOnlyCollection<string>? changedIds = null)
    {
        var changed = false;
        ChangeJournal(journal =>
        {
            checkAccount();
            var revisions = journal.AccountRevisions!;
            var ids = changedIds ?? revisions.Keys.Union(remote.Keys, StringComparer.Ordinal).ToArray();
            foreach (var id in ids)
            {
                var row = revisions.GetValueOrDefault(id);
                if (row != null && Protected(row, readTime)) continue;
                if (!remote.TryGetValue(id, out var note))
                {
                    if (row is not { AwaitingPresence: false }) continue;
                    revisions.Remove(id);
                    journal.Notes.Remove(id);
                    changed = true;
                    continue;
                }
                if (note == null) continue;
                if (journal.Notes.TryGetValue(id, out var existing) &&
                    MemoFields.From(existing) == MemoFields.From(note) && existing.UpdatedAt == note.UpdatedAt &&
                    JsonSerializer.Serialize(existing.Fields) == JsonSerializer.Serialize(note.Fields) &&
                    !revisions[id].AwaitingPresence) continue;
                Put(journal, note, new(MemoFields.From(note), NewId(), false, false, CloudVersion: readTime));
                changed = true;
            }
        }, () => changed);
        if (changed) NotifyChanged();
    }
}
