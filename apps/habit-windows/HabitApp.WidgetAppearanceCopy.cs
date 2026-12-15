using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private WidgetAppearanceTransfer CreateAppearanceTransfer(WidgetSettingsTarget source)
    {
        var owner = firebase.Uid;
        bool Current() => !exiting && !suspendingWidgets && SessionRestored && !ActiveCleanupPending() &&
            firebase.Uid == owner && CanConfigure(source);
        IEnumerable<(WidgetSettingsTarget Target, string Label)> Targets()
        {
            if (!Current()) yield break;
            foreach (var entry in AvailableWidgets())
                if (entry.Id != source.PlacementId) yield return (new(entry), entry.Label);
            foreach (var (entry, note) in managedNotes)
                if (note.PlacementId != source.PlacementId && CanConfigure(note)) yield return (note, entry.Label);
        }
        IReadOnlyList<WidgetAppearanceRecipient> List() => Targets().Select(x =>
            new WidgetAppearanceRecipient(x.Target.PlacementId, x.Label, WidgetWindow(x.Target) != null)).ToArray();
        Dictionary<string, WidgetSettingsTarget> Eligible() =>
            Targets().ToDictionary(item => item.Target.PlacementId, item => item.Target, StringComparer.Ordinal);
        void Refresh(IEnumerable<string> changed, Dictionary<string, WidgetSettingsTarget> eligible)
        {
            foreach (var id in changed)
                if (eligible.TryGetValue(id, out var target))
                    WidgetWindow(target)?.ApplyPresentation(savedLayout.Placement(id));
            NotifyDeviceLayoutChanged();
            ScheduleWidgetTabRefresh();
            manager.Refresh();
        }
        static bool StorageError(Exception e) => e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or TimeoutException;
        const string writeFailed = "저장하지 못했습니다. 선택은 유지됩니다. 다시 시도해 주세요.";
        WidgetAppearanceResult Apply(IReadOnlyCollection<string> requested)
        {
            if (!Current()) return new("계정이나 창이 바뀌었습니다. 설정을 다시 여세요.");
            var eligible = Eligible();
            var ids = requested.Where(eligible.ContainsKey).Distinct(StringComparer.Ordinal).ToArray();
            if (ids.Length == 0) return new("적용할 위젯을 선택하세요.");
            if (!FlushPlacement()) return new(writeFailed);
            Dictionary<string, WidgetAppearanceCopy.Change>? changed = null;
            try { savedLayout = layoutStore.ReadOrUpdate(doc => changed = WidgetAppearanceCopy.Apply(doc, source.PlacementId, ids)); }
            catch (Exception e) when (StorageError(e)) { return new(writeFailed); }
            if (changed == null || changed.Count == 0) return new("선택한 위젯은 이미 같은 투명도 설정을 사용합니다.");
            Refresh(changed.Keys, eligible);
            return new($"{changed.Count}개 위젯에 적용했습니다.", () =>
            {
                if (!Current()) return new("계정이나 창이 바뀌어 되돌리지 않았습니다.");
                var now = Eligible();
                if (!FlushPlacement()) return new(writeFailed, true);
                List<string> restored = [];
                try { savedLayout = layoutStore.ReadOrUpdate(doc =>
                    restored = WidgetAppearanceCopy.Undo(doc, changed, now.Keys.ToHashSet(StringComparer.Ordinal))); }
                catch (Exception e) when (StorageError(e)) { return new(writeFailed, true); }
                Refresh(restored, now);
                return new(restored.Count == changed.Count ? $"{restored.Count}개 위젯을 원래 설정으로 되돌렸습니다." :
                    $"{restored.Count}개를 되돌렸습니다. 나중에 수정했거나 닫힌 메모의 설정은 유지했습니다.");
            });
        }
        return new(List, Apply);
    }
}
