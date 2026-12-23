using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ProPig.Habits;

internal enum GeuttunDeckBatchKind { Edit, Registration, Paste }

internal sealed class GeuttunDeckHistory
{
    private const int Limit = 100;
    private static readonly ConcurrentDictionary<string, GeuttunDeckHistory> Files = new(StringComparer.OrdinalIgnoreCase);
    internal static GeuttunDeckHistory For(string path) => Files.GetOrAdd(Path.GetFullPath(path), _ => new());

    // Save, replay and recovery share the in-process journal as well as a
    // file mutex. Bound the wait *before* the file mutex, too. Nested replay
    // calls re-enter this same monitor.
    internal readonly ref struct Lease(GeuttunDeckHistory journal)
    {
        public void Dispose() => Monitor.Exit(journal);
    }

    internal Lease Enter()
    {
        if (!Monitor.TryEnter(this, WidgetSettingsBusyException.TimeoutMs(true))) throw new WidgetSettingsBusyException();
        return new(this);
    }

    internal static void Forget(string deckFilePath)
    {
        if (!Files.TryGetValue(Path.GetFullPath(deckFilePath), out var history)) return;
        // Existing stores share this holder, including stores that reopen a view.
        lock (history) history.Clear();
    }

    internal readonly record struct FileRevision(WindowsLaunchTarget.FileIdentity? Identity, long Length, DateTime WriteTime);

    internal sealed record Entry(string Label, Layout Before, Layout After, bool Registration, object? EditGroup,
        GeuttunDeckStore.ProfileBundle? ProfilesBefore = null, GeuttunDeckStore.ProfileBundle? ProfilesAfter = null);

    internal sealed record Layout(int Version, string ActivePageId, string? SelectedMonitorId, GeuttunDeckPage[] Pages, GeuttunDeckGrid Grid, bool PinNext)
    {
        // History compares the visible layout. Replacing the page dictionaries on undo/redo
        // also needs the unprojected bindings from that exact side of the edit.
        private Dictionary<(string Page, int Slot), GeuttunDeckKey>? originals;

        internal static Layout Capture(GeuttunDeckState state, Layout? previous, IReadOnlyList<ReservedDeckKey> reserved)
        {
            // Share unchanged pages and immutable keys, including thumbnail strings, across edits.
            var pages = state.Pages.Select(page =>
            {
                var old = previous?.Pages.FirstOrDefault(p => p.Id == page.Id);
                if (old != null && SamePage(page, old)) return old;
                return page with
                {
                    Keys = page.Keys.ToDictionary(pair => pair.Key, pair =>
                        old?.Keys.GetValueOrDefault(pair.Key) is { } key && key == pair.Value ? key : pair.Value),
                    // Each read makes a new copy of the picture string; keep one copy per distinct background.
                    Background = old?.Background is { } kept && kept == page.Background ? kept : page.Background
                };
            }).ToArray();
            var layout = new Layout(state.Version, state.ActivePageId, state.SelectedMonitorId, pages,
                GeuttunDeckGrid.For(state), GeuttunDeckGrid.Pinned(state));
            if (reserved.Count == 0) return layout;
            // Inactive profiles may use identical page IDs. Use the active dictionaries
            // to select the bindings but never retain those dictionaries in history.
            var active = state.Pages.ToDictionary(p => p.Keys, p => p.Id);
            foreach (var key in reserved)
            {
                if (!key.Unchanged || !active.TryGetValue(key.Keys, out var page)) continue;
                var location = (page, key.Slot);
                var old = previous?.originals?.GetValueOrDefault(location);
                (layout.originals ??= [])[location] = old == key.Original ? old : key.Original;
            }
            return layout;
        }

        internal bool Matches(GeuttunDeckState state) =>
            Grid == GeuttunDeckGrid.For(state) && PinNext == GeuttunDeckGrid.Pinned(state) &&
            Pages.Length == state.Pages.Count && Pages.Zip(state.Pages, SamePage).All(equal => equal);

        private static bool SamePage(GeuttunDeckPage left, GeuttunDeckPage right) =>
            left.Id == right.Id && left.Name == right.Name && left.Background == right.Background && left.Group == right.Group && left.Keys.SequenceEqual(right.Keys);

        internal List<GeuttunDeckPage> CopyPages()
        {
            var pages = Pages.Select(page => page with { Keys = new(page.Keys) }).ToList();
            if (originals == null) return pages;
            var byId = pages.ToDictionary(page => page.Id);
            foreach (var ((page, slot), key) in originals) byId[page].Keys[slot] = key;
            return pages;
        }
    }

    private readonly List<Entry> entries = [];
    private int cursor;
    internal string? Profile { get; private set; }
    internal string? Fingerprint { get; set; }
    internal FileRevision? Revision { get; set; }
    internal Layout? Current => Peek(false)?.After ?? Peek(true)?.Before;

    internal Entry? Peek(bool redo)
    {
        var index = redo ? cursor : cursor - 1;
        return index >= 0 && index < entries.Count ? entries[index] : null;
    }

    internal void Record(string profile, Entry entry)
    {
        var previous = cursor == entries.Count ? Peek(redo: false) : null;
        if (previous is { EditGroup: not null } && ReferenceEquals(previous.EditGroup, entry.EditGroup) && Profile == profile)
        {
            // Keep the first snapshot while timed saves update the end of the same field edit.
            entries[cursor - 1] = previous with { After = entry.After };
            return;
        }
        entries.RemoveRange(cursor, entries.Count - cursor);
        entries.Add(entry);
        if (entries.Count > Limit) entries.RemoveAt(0);
        cursor = entries.Count;
        Profile = profile;
    }

    internal void Advance(bool redo, string profile)
    {
        cursor += redo ? 1 : -1;
        Profile = profile;
    }

    internal void Clear()
    {
        entries.Clear();
        cursor = 0;
        Profile = Fingerprint = null;
        Revision = null;
    }
}

internal sealed partial class GeuttunDeckStore
{
    private const string HistoryChanged = "그뚠뎃 배치 파일이 변경되어 되돌리기 기록을 지웠습니다. 최신 배치를 확인해 주세요.";
    private readonly GeuttunDeckHistory history;

    private GeuttunDeckHistory.FileRevision? ReadHistoryRevision()
    {
        var info = new FileInfo(FilePath);
        return info.Exists ? new(WindowsLaunchTarget.ReadFileIdentity(FilePath), info.Length, info.LastWriteTimeUtc) : null;
    }

    // In-place writes can preserve length, last-write time and even the Windows
    // change time. A matching revision is a fast rejection filter, not proof.
    private bool HistoryFileMatches() =>
        history.Revision is { } expected && history.Fingerprint is { } fingerprint &&
        ReadHistoryRevision() == expected && ReadFileFingerprint() == fingerprint &&
        ReadHistoryRevision() == expected;

    private string? ReadFileFingerprint()
    {
        try
        {
            using var reader = File.OpenRead(FilePath);
            return reader.Length <= MaxFileBytes ? Convert.ToHexString(SHA256.HashData(reader)) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A missing or unreadable file cannot match a committed history revision.
            return null;
        }
    }

    private InvalidOperationException StaleHistory()
    {
        history.Clear();
        return new(HistoryChanged);
    }

    private GeuttunDeckState EditLayout(Func<GeuttunDeckState, string> edit, bool registration = false, object? editGroup = null,
        List<ReservedDeckKey>? protectedSlots = null, bool forceSnapshot = false, bool destructive = false)
    {
        GeuttunDeckHistory.Layout? before = null;
        List<ReservedDeckKey> reserved = protectedSlots ?? [];
        string? label = null;
        bool changed = false;
        return displayed = Load(state =>
        {
            before = GeuttunDeckHistory.Layout.Capture(state, history.Current, reserved);
            label = edit(state);
            RefreshGroups(state);
            PreserveAppearanceEdits(reserved);
            changed = !before.Matches(state);
        }, () => changed, afterWrite: state =>
            history.Record(ActiveProfile(state), new(label!, before!,
                GeuttunDeckHistory.Layout.Capture(state, before, reserved), registration, editGroup)), historyKeys: reserved,
            forceSnapshot: forceSnapshot, destructive: destructive);
    }

    internal string? HistoryLabel(GeuttunDeckState state, bool redo = false, bool registrationOnly = false) =>
        HistoryEntry(state, redo, registrationOnly)?.Label;

    internal GeuttunDeckHistory.Entry? HistoryEntry(GeuttunDeckState state, bool redo = false, bool registrationOnly = false)
    {
        // A menu hint does not justify blocking the dispatcher during a save.
        if (!Monitor.TryEnter(history)) return null;
        try
        {
            return history.Profile == ActiveProfile(state) && history.Peek(redo) is { } entry &&
                (!registrationOnly || entry.Registration) && HistoryFileMatches() ? entry : null;
        }
        finally { Monitor.Exit(history); }
    }

    internal (GeuttunDeckState State, string Label)? ApplyHistory(bool redo, GeuttunDeckState? visible = null)
    {
        using (history.Enter())
        {
            if (history.Peek(redo) is not { } entry) return null;
            bool loaded = false;
            try
            {
                var expected = redo ? entry.Before : entry.After;
                var target = redo ? entry.After : entry.Before;
                var saved = Load(state =>
                {
                    loaded = true;
                    if (!expected.Matches(state)) throw StaleHistory();
                    if (visible != null && (ActiveProfile(visible) != ActiveProfile(state) || !expected.Matches(visible)))
                        throw new InvalidOperationException("화면을 표시한 뒤 그뚠뎃 배치가 바뀌었습니다. 최신 배치를 확인해 주세요.");
                    if (entry.ProfilesBefore is { } before && entry.ProfilesAfter is { } after)
                        (redo ? after : before).Restore(state, redo ? before : after);
                    else RestoreLayout(state, expected, target);
                }, afterWrite: s => history.Advance(redo, ActiveProfile(s)), replayingHistory: true,
                    keepProfileHistory: entry.ProfilesBefore != null, forceSnapshot: entry.ProfilesBefore != null,
                    notifyRouting: entry.ProfilesBefore != null);
                return (displayed = saved, entry.Label);
            }
            catch (Exception error) when (!loaded && error is
                (JsonException or InvalidDataException or FileNotFoundException or DirectoryNotFoundException))
            {
                throw StaleHistory();
            }
        }
    }

    private static void RestoreLayout(GeuttunDeckState state, GeuttunDeckHistory.Layout expected, GeuttunDeckHistory.Layout target)
    {
        if (target.Version >= 2) PrepareProfiles(state);
        else if (expected.Version >= 2 && state.SelectedMonitorId == target.SelectedMonitorId &&
            state.Profiles is [{ Id: OriginalProfile, Name: DefaultProfileName, Apps: null, LauncherProfileId: null }] &&
            !state.AutoProfilesLocked && state.AutoProfilesPaused == null && state.AutoProfileReturnId == null)
        {
            // Undo a schema promotion only if the newer schema contains no unrelated settings.
            state.Version = 1;
            state.ActiveProfileId = null;
            state.Profiles = null;
        }
        if ((state.ActivePageId == expected.ActivePageId && expected.ActivePageId != target.ActivePageId) ||
            target.Pages.All(page => page.Id != state.ActivePageId))
            state.ActivePageId = target.ActivePageId;
        AssignGrid(state, target.Grid, target.PinNext);
        state.Pages = target.CopyPages();
    }

    private static string KeyEditLabel(GeuttunDeckKey? before, GeuttunDeckKey? after)
    {
        if (after == null) return before == null ? "키 편집" : $"‘{before.Title}’ 삭제";
        if (before == null) return $"‘{after.Title}’ 추가";
        return before.Title == after.Title ? $"‘{after.Title}’ 편집" : $"‘{before.Title}’ 이름 변경";
    }

    private static string BatchLabel(GeuttunDeckBatchKind kind, IReadOnlyList<GeuttunDeckSlotChange> changes,
        Dictionary<int, GeuttunDeckKey> keys)
    {
        var modified = changes.Where(change => change.Expected != keys.GetValueOrDefault(change.Slot)).ToArray();
        return kind switch
        {
            GeuttunDeckBatchKind.Paste => modified is [var paste] && keys.TryGetValue(paste.Slot, out var pasted) ?
                $"‘{pasted.Title}’ 붙여넣기" : $"키 {modified.Length}개 붙여넣기",
            GeuttunDeckBatchKind.Registration => modified is [var registration] && keys.TryGetValue(registration.Slot, out var registered) ?
                $"‘{registered.Title}’ 등록" : $"키 {modified.Length}개 등록",
            _ when modified is [var a, var b] &&
                a.Expected == keys.GetValueOrDefault(b.Slot) && b.Expected == keys.GetValueOrDefault(a.Slot) => "키 자리 바꾸기",
            _ when modified is [{ } one] => KeyEditLabel(one.Expected, keys.GetValueOrDefault(one.Slot)),
            _ => $"키 {modified.Length}개 편집"
        };
    }
}
