using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record GuestMemo(string Id, string Content, string Color, bool IsPinned, bool IsArchived, long UpdatedAt)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherFields { get; init; }
    public bool NeedsReview { get; init; }

    internal bool IsChecklist => OtherFields?.GetValueOrDefault("memoType") is { ValueKind: JsonValueKind.String } type &&
        type.GetString() == "checklist";
    internal IEnumerable<JsonElement> ExtraItems(string key) =>
        OtherFields?.GetValueOrDefault(key) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];

    internal static GuestMemo New(string id) => new(id, "", "sun", false, false, 0);
}

// Guest records have no synchronization contract. Account journals stay in their existing profiles.
internal sealed class GuestMemoStore(string directory)
{
    internal const int MaxContentLength = 4000;
    internal const string LegacyKeyPrefix = "geuttun-local-memo:v1:guest:";
    private static readonly JsonSerializerOptions LegacyJson = new(JsonSerializerDefaults.Web);
    private readonly WidgetSettingsFile<Journal> file = new(Path.Combine(directory, "guest-memos.json"));
    internal readonly SemaphoreSlim MigrationGate = new(1);
    internal bool Exists => file.Exists;
    internal event Action? Changed;

    private sealed class Journal
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, GuestMemo> Notes { get; set; } = new(StringComparer.Ordinal);
    }

    private static void Validate(Journal journal)
    {
        if (journal.Version != 1 || journal.Notes == null || journal.Notes.Any(pair =>
            !MemoWindowTarget.IsValidId(pair.Key) || pair.Value?.Id != pair.Key ||
            pair.Value.Content == null || !NativeGuestMemo.Colors.ContainsKey(pair.Value.Color ?? "")))
            throw new InvalidDataException("이 PC의 메모 저장 형식을 확인하지 못했어요.");
    }

    internal IReadOnlyDictionary<string, GuestMemo> Read() =>
        file.ReadOrUpdate(() => throw new FileNotFoundException("Guest memo migration has not finished."), inspect: Validate).Notes;

    internal void Initialize(Dictionary<string, string> legacy)
    {
        file.ReadOrUpdate(() =>
        {
            var journal = new Journal();
            foreach (var (key, value) in legacy)
            {
                var id = key.StartsWith(LegacyKeyPrefix, StringComparison.Ordinal) ? key[LegacyKeyPrefix.Length..] : "";
                if (!MemoWindowTarget.IsValidId(id)) throw new InvalidDataException("잘못된 메모 주소입니다.");
                using var row = JsonDocument.Parse(value);
                if (row.RootElement.ValueKind != JsonValueKind.Object ||
                    !row.RootElement.TryGetProperty("note", out var item))
                    throw new InvalidDataException("이전 메모의 형식을 확인하지 못했어요.");
                var note = item.Deserialize<GuestMemo>(LegacyJson);
                if (note?.Id != id) throw new InvalidDataException("이전 메모의 주소를 확인하지 못했어요.");
                var review = row.RootElement.TryGetProperty("conflict", out var conflict) && conflict.ValueKind == JsonValueKind.True;
                journal.Notes.Add(id, note with { NeedsReview = review });
            }
            return journal;
        }, inspect: Validate, persistNew: true);
    }

    internal GuestMemo Save(GuestMemo previous, GuestMemo next, bool creating)
    {
        if (next.Id != previous.Id || !MemoWindowTarget.IsValidId(next.Id) ||
            next.Content.Length > Math.Max(MaxContentLength, previous.Content.Length))
            throw new InvalidDataException("메모 주소 또는 글자 수를 확인해 주세요.");
        GuestMemo? saved = null;
        file.ReadOrUpdate(() => throw new FileNotFoundException("Guest memo migration has not finished."), journal =>
        {
            var current = journal.Notes.GetValueOrDefault(next.Id);
            bool Overlaps<T>(T before, T after, T observed) where T : IEquatable<T> =>
                !before.Equals(after) && !before.Equals(observed) && !after.Equals(observed);

            if (current == null ? !creating : creating ||
                Overlaps(previous.Content, next.Content, current.Content) || Overlaps(previous.Color, next.Color, current.Color) ||
                next.IsArchived && !previous.IsArchived && current.Content != previous.Content ||
                current.IsArchived && (next.Content != previous.Content || next.Color != previous.Color))
                throw new InvalidDataException("다른 창에서 메모가 바뀌었어요. 내용을 새 메모로 저장하거나 복사해 주세요.");

            var basis = current ?? previous;
            saved = basis with
            {
                Content = previous.Content != next.Content ? next.Content : basis.Content,
                Color = previous.Color != next.Color ? next.Color : basis.Color,
                IsArchived = previous.IsArchived != next.IsArchived ? next.IsArchived : basis.IsArchived,
                IsPinned = previous.IsPinned != next.IsPinned ? next.IsPinned : basis.IsPinned,
                NeedsReview = previous.NeedsReview != next.NeedsReview ? next.NeedsReview : basis.NeedsReview,
                UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            journal.Notes[next.Id] = saved;
        }, inspect: Validate);
        Changed?.Invoke();
        return saved!;
    }
}
