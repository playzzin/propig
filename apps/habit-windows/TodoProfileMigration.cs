using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal static class TodoProfileMigration
{
    internal static async Task ImportAsync(string directory, TodoStore store, ProPigWindow window, CancellationToken cancel)
    {
        if (store.Exists) return;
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
                            return JsonSerializer.Deserialize<TodoJournal>(json, TodoStore.WebJson);
                        break;
                    }
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
                throw new InvalidDataException("이전 할 일 저장소를 읽지 못했어요.");
            }, cancel);
        cancel.ThrowIfCancellationRequested();
        store.Initialize(journal);
    }
}
