using System.Windows;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunShelfPanel
{
    // Short-lived, account-scoped undos never enter the profile, disk history or clipboard.
    private sealed record Removed(ShelfText[] Texts, Guid? Next = null, ShelfImport? Image = null)
    {
        internal int Bytes => Image?.Data.Length ?? Texts.Sum(t => t.Text.Length * sizeof(char));
    }
    private readonly DispatcherTimer undoTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<(Removed Entry, long Until)> deletions = [];
    private string? deletionMessage;
    private bool removing;
    internal Func<Guid, int> LinkCount { get; init; } = _ => 0;

    private void RememberDeleted(Removed item, string message)
    {
        undoTimer.Stop();
        deletions.Add((item, Environment.TickCount64 + 10_000));
        while (deletions.Count > 8 || deletions.Sum(d => d.Entry.Bytes) > 32 * 1024 * 1024)
            deletions.RemoveAt(0);
        Say(deletionMessage = message);
        RefreshUndo();
        undoTimer.Start();
    }

    private void RefreshUndo()
    {
        long now = Environment.TickCount64;
        deletions.RemoveAll(d => d.Until <= now);
        if (deletions.Count > 0)
        {
            var seconds = (deletions[^1].Until - now + 999) / 1000;
            UndoDelete.Content = $"되돌리기  {seconds}초";
            UndoDelete.Visibility = Visibility.Visible;
            return;
        }
        undoTimer.Stop();
        UndoDelete.Visibility = Visibility.Collapsed;
        if (Here && Status.Text == deletionMessage) Guide();
        deletionMessage = null;
    }

    private void RequestDelete(object item, bool fromEditor = false)
    {
        if (!Here || !ready || removing || copying || Modal != fromEditor) return;
        var links = LinkCount(item is ShelfPicture p ? p.Id : ((ShelfText)item).Id);
        var label = item switch { ShelfPicture => "이미지", ShelfText { Pinned: true } => "고정 문구", _ => "최근 기록" };
        if (!fromEditor && links == 0) { _ = DeleteItem(item, label); return; }
        var detail = item is ShelfPicture ? "추가할 때 사용한 원본 파일은 남아요." : "Windows 클립보드의 내용은 그대로 남아요.";
        if (links > 0) detail = $"삭제하면 연결된 키 {links}개에서 이 항목을 사용할 수 없어요. 키 배치는 유지됩니다. " + detail;
        Ask(links > 0 ? $"키에 연결된 {label} 삭제" : $"{label} 삭제", detail, "삭제",
            () => _ = DeleteItem(item, label));
    }

    private async Task DeleteItem(object item, string label, bool discardUnreadable = false)
    {
        if (!Here || removing || copying) return;
        removing = true;
        int at = revision;
        var preview = item is ShelfPicture p ? thumbnails.GetValueOrDefault(p.Id) : null;
        Removed? undo = null;
        bool unreadable = false;
        try
        {
            await Change(s =>
            {
                if (item is ShelfPicture picture)
                {
                    int index = Array.IndexOf(s.Pictures, picture);
                    if (index < 0) throw Stale();
                    if (!discardUnreadable)
                    {
                        try
                        {
                            var bytes = store.ReadPicture(picture);
                            undo = new([], Image: new(picture, bytes, preview ?? GeuttunShelfImages.Decode(bytes, 320), index));
                        }
                        catch (Exception error) when (Recoverable(error)) { unreadable = true; throw; }
                    }
                    return s with { Pictures = s.Pictures.Where(x => x.Id != picture.Id).ToArray() };
                }
                var text = (ShelfText)item;
                int position = Array.IndexOf(s.Texts, text);
                if (position < 0) throw Stale();
                undo = new([text], s.Texts.ElementAtOrDefault(position + 1)?.Id);
                return s with { Texts = s.Texts.Where(x => x.Id != text.Id).ToArray() };
            }, committed: () =>
            {
                if (item is ShelfPicture image) thumbnails.Remove(image.Id);
                if (undo == null) Say("읽을 수 없는 항목을 지웠어요.");
                else RememberDeleted(undo, label + " 삭제됨");
            });
        }
        finally { removing = false; }
        if (unreadable && Here && revision == at && !Modal)
            Ask("이미지를 읽을 수 없어요", "이 항목은 삭제하면 되돌릴 수 없어요. 보관함 목록에서만 지울까요?",
                "삭제", () => _ = DeleteItem(item, label, discardUnreadable: true));

        static InvalidOperationException Stale() => new("항목이 바뀌어 삭제하지 않았어요. 다시 확인해 주세요.");
    }

    private void AskClearHistory()
    {
        if (!Here || Modal || removing || copying) return;
        var seen = state.Texts.Where(t => !t.Pinned).ToHashSet();
        if (seen.Count == 0) return;
        Ask("최근 기록을 모두 지울까요?", "고정 문구와 이 창을 연 뒤 복사한 글은 유지됩니다.", "지우기", () => _ = Clear());
        async Task Clear()
        {
            if (!Here || removing) return;
            removing = true;
            ShelfText[] cleared = [];
            try
            {
                await Change(s =>
                {
                    cleared = s.Texts.Where(seen.Contains).ToArray();
                    return s with { Texts = s.Texts.Where(t => !seen.Contains(t)).ToArray() };
                }, committed: () =>
                {
                    if (cleared.Length == 0) { Say("지울 기록이 없어요."); return; }
                    RememberDeleted(new(cleared), $"최근 기록 {cleared.Length}개 삭제됨");
                });
            }
            finally { removing = false; }
        }
    }

    private async Task RestoreDeleted()
    {
        if (!Here || Modal || removing || copying) return;
        RefreshUndo();
        if (deletions.Count == 0) return;
        var entry = deletions[^1].Entry;
        removing = true;
        try
        {
            await Change(s =>
            {
                if (entry.Image != null) return s;
                var texts = s.Texts.ToList();
                // New copies and pinned items always win over old history. Never evict them on undo.
                int pins = texts.Count(t => t.Pinned);
                int recent = texts.Count - pins;
                int index = entry.Next is { } next ? texts.FindIndex(t => t.Id == next) : -1;
                foreach (var t in entry.Texts)
                {
                    if (texts.Any(x => x.Id == t.Id || x.Text == t.Text)) continue;
                    if (t.Pinned)
                    {
                        if (pins >= ShelfState.MaxPinned) continue;
                        texts.Insert(index >= 0 ? Math.Min(index, pins) : pins, t);
                        pins++;
                    }
                    else
                    {
                        if (recent >= ShelfState.MaxRecent || t.At <= DateTimeOffset.UtcNow.AddDays(-ShelfState.LifetimeDays)) continue;
                        texts.Insert(index >= pins ? index : texts.Count, t);
                        recent++;
                    }
                }
                if (texts.Count == s.Texts.Length) throw new InvalidOperationException("같은 문구가 있거나 보관 한도에 도달했어요.");
                return s with { Texts = texts.ToArray() };
            }, imports: entry.Image is { } image ? [image] : null, committed: () =>
            {
                deletions.RemoveAll(d => ReferenceEquals(entry, d.Entry));
                RefreshUndo();
                int count = entry.Image == null ? entry.Texts.Count(state.Texts.Contains) : 1;
                Say(count < entry.Texts.Length ? $"새 기록을 유지하고 {count}개를 복원했어요." : "삭제를 되돌렸어요.");
            });
        }
        finally { removing = false; }
    }
}
