using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal static class TodoProfileMigration
{
    internal static async Task ImportAsync(string directory, TodoStore store, ProPigWindow window, CancellationToken cancel)
    {
        if (store.Exists) return;
        if (store.AppliedGeneration != null)
        {
            store.Initialize(null);
            return;
        }
        var uid = JsonSerializer.Serialize(store.Uid);
        var journal = await LegacyWidgetProfile.ReadAsync<TodoJournal?>(directory, DesktopSurface.Todo, store.Uid, window, null,
            async (core, address, marker) =>
            {
                var script = $$"""
                    (() => {
                      if (location.href !== '{{address}}' || document.title !== '{{marker}}') return false;
                      const uid = {{uid}};
                      const name = 'geuttun-desktop-todos';
                      const fallback = () => {
                        if (uid === null) return null;
                        const prefix = `geuttun-todo:v1:${encodeURIComponent(uid)}:`;
                        const access = localStorage.getItem(prefix + 'access');
                        const cached = suffix => {
                          try {
                            const data = JSON.parse(localStorage.getItem(prefix + suffix));
                            return Number.isSafeInteger(data?.verifiedAt) && data.verifiedAt > 0 && Array.isArray(data.items)
                              ? data : null;
                          } catch { return null; }
                        };
                        const tasks = access === 'denied' ? null : cached('tasks');
                        const categories = access === 'denied' ? null : cached('categories');
                        return { version: 1, clientId: crypto.randomUUID(), sequence: 0, revision: 0,
                          tasks: (tasks?.items ?? []).map(item => ({ ...item, note: '' })), categories: categories?.items ?? [],
                          verifiedAt: tasks?.verifiedAt ?? null, revoked: access === 'denied', pending: [], conflicts: [] };
                      };
                      const read = async () => {
                        if (!(await indexedDB.databases()).some(item => item.name === name)) return fallback();
                        return new Promise((resolve, reject) => {
                          const open = indexedDB.open(name);
                          open.onupgradeneeded = () => open.transaction.abort();
                          open.onerror = () => reject();
                          open.onsuccess = () => {
                            const db = open.result;
                            try {
                              if (db.version !== 1) { db.close(); reject(); return; }
                              const tx = db.transaction('owners', 'readonly');
                              const request = tx.objectStore('owners').get(uid === null ? 'guest' : 'account:' + uid);
                              tx.onabort = tx.onerror = () => { db.close(); reject(); };
                              tx.oncomplete = () => {
                                db.close();
                                if (request.result === null) { reject(); return; }
                                try { resolve(request.result === undefined ? fallback() : request.result); }
                                catch { reject(); }
                              };
                            } catch { db.close(); reject(); }
                          };
                        });
                      };
                      void read().then(value => {
                        try { window['{{marker}}'] = { success: true, json: JSON.stringify(value) }; }
                        catch { window['{{marker}}'] = { success: false }; }
                      }, () => { window['{{marker}}'] = { success: false }; });
                      return true;
                    })()
                    """;
                if (await core.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(6), cancel) != "true")
                    throw new InvalidDataException("이전 할 일 프로필을 확인하지 못했어요.");
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
                try
                {
                    while (await timer.WaitForNextTickAsync(deadline.Token))
                    {
                        var response = await core.ExecuteScriptAsync($"window['{marker}'] ?? null").WaitAsync(deadline.Token);
                        if (response == "null") continue;
                        using var result = JsonDocument.Parse(response);
                        if (result.RootElement.GetProperty("success").GetBoolean() &&
                            result.RootElement.TryGetProperty("json", out var payload) && payload.GetString() is { } json)
                            return ParseLegacy(json, store.Uid);
                        break;
                    }
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
                throw new InvalidDataException("이전 할 일 저장소를 읽지 못했어요.");
            }, cancel);
        cancel.ThrowIfCancellationRequested();
        store.Initialize(journal);
    }

    internal static TodoJournal? ParseLegacy(string json, string? uid)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Null) return null;
        if (root.ValueKind != JsonValueKind.Object || Number("version") != 1 ||
            root.TryGetProperty("owner", out var owner) && owner.ValueKind != JsonValueKind.Null ||
            !root.TryGetProperty("clientId", out var client) || client.ValueKind != JsonValueKind.String || !TodoFirestore.ValidId(client.GetString()))
            throw new InvalidDataException("이전 할 일 저널의 소유자 또는 영수증 정보를 확인하지 못했어요.");
        var rev = Number("revision");
        var sequence = Number("sequence");
        if (sequence is < 0 or > 9_007_199_254_740_991 || rev is < 0 or > 9_007_199_254_740_991 ||
            !root.TryGetProperty("revoked", out var revoked) || revoked.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            uid == null && (revoked.GetBoolean() || sequence != 0))
            throw new InvalidDataException("이전 할 일 저널의 순서 또는 권한 정보를 확인하지 못했어요.");
        var journal = new TodoJournal { ClientId = client.GetString()!, Revision = rev, Sequence = sequence, Revoked = revoked.GetBoolean() };
        if (root.TryGetProperty("verifiedAt", out var verified) && verified.ValueKind == JsonValueKind.Number && verified.TryGetInt64(out var time))
            journal.VerifiedAt = time;

        journal.Tasks = ReadRows<QuickTodo>("tasks", TodoStore.Valid);
        journal.Categories = ReadRows<QuickTodoCategory>("categories", TodoStore.Valid);
        journal.Conflicts = ReadRows<TodoOperation>("conflicts", item => TodoStore.Valid(item) && (uid == null || item!.Sequence <= sequence), ReadOperation);
        var conflictSequences = Array("conflicts").Where(item => item.ValueKind == JsonValueKind.Object &&
            item.TryGetProperty("sequence", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _))
            .Select(item => item.GetProperty("sequence").GetInt64()).ToHashSet();
        var pendingRows = Array("pending");
        if (uid == null && (pendingRows.Length != 0 || journal.Conflicts.Count != 0))
            throw new InvalidDataException("게스트 저널에 계정 대기 작업이 있어요.");

        long previous = 0;
        foreach (var row in pendingRows)
        {
            var item = ReadOperation(row);
            if (!TodoStore.Valid(item) || item!.Sequence <= previous || item.Sequence > sequence ||
                conflictSequences.Contains(item.Sequence))
            {
                // A damaged operation may create a category or task used anywhere later in this
                // queue. Preserve the original ordered queue and keep its receipt from advancing.
                journal.LegacyPendingHeld = true;
                journal.Pending.Clear();
                for (var index = 0; index < pendingRows.Length; index++)
                    journal.ExcludedLegacyRows.Add($"pending[{index}]", pendingRows[index].GetRawText());
                break;
            }
            previous = item.Sequence;
            journal.Pending.Add(item);
        }
        return journal;

        long Number(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out var parsed) ? parsed : -1;

        JsonElement[] Array(string key) => root.TryGetProperty(key, out var list) && list.ValueKind == JsonValueKind.Array ?
            list.EnumerateArray().ToArray() : throw new InvalidDataException("이전 할 일 저널의 목록 구조를 확인하지 못했어요.");

        List<T> ReadRows<T>(string key, Func<T?, bool> valid, Func<JsonElement, T?>? read = null) where T : class
        {
            var items = new List<T>();
            var index = 0;
            foreach (var row in Array(key))
            {
                var item = (read ?? ReadRow<T>)(row);
                if (valid(item)) items.Add(item!);
                else journal.ExcludedLegacyRows.Add($"{key}[{index}]", row.GetRawText());
                index++;
            }
            return items;
        }
    }

    internal static IEnumerable<TodoOperation> ReadHeldOperations(Dictionary<string, string> rows, long previousSequence)
    {
        // The index is the source queue order. Treat ambiguous duplicate sequences as raw-only
        // records so a copy never applies two alternatives for one original operation.
        var operations = new List<TodoOperation>();
        for (var index = 0; rows.TryGetValue($"pending[{index}]", out var raw); index++)
        {
            using var item = JsonDocument.Parse(raw);
            var entry = ReadOperation(item.RootElement);
            if (TodoStore.Valid(entry) && entry!.Sequence <= previousSequence) operations.Add(entry);
        }
        var unique = operations.GroupBy(entry => entry.Sequence).Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet();
        return operations.Where(entry => unique.Contains(entry.Sequence));
    }

    private static TodoOperation? ReadOperation(JsonElement row)
    {
        var item = ReadRow<TodoOperation>(row);
        return item?.Change?.Type == "completion" &&
            (!row.TryGetProperty("change", out var change) || change.ValueKind != JsonValueKind.Object ||
             !change.TryGetProperty("completed", out var done) || done.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            ? null : item;
    }

    private static T? ReadRow<T>(JsonElement row) where T : class
    {
        try { return row.Deserialize<T>(TodoStore.WebJson); }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
    }
}
