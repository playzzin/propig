namespace ProPig.Habits;

// References to the live dictionaries last only for the duration of one locked update.
internal readonly record struct ReservedDeckKey(Dictionary<int, GeuttunDeckKey> Keys, int Slot,
    GeuttunDeckKey Original, GeuttunDeckKey? Visible)
{
    internal bool Unchanged => Keys.GetValueOrDefault(Slot) == Visible;
}

internal sealed partial class GeuttunDeckStore
{
    private static InvalidOperationException ReservedSlot(int slot) =>
        new($"{slot + 1}번에는 이전 버전의 키가 있어요. 다른 빈칸을 선택해 주세요.");

    private static void SwapReservations(List<ReservedDeckKey> bindings, GeuttunDeckPage a, int from, GeuttunDeckPage b, int to)
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            if (binding.Visible == null && (binding.Keys == a.Keys && binding.Slot == from ||
                                            binding.Keys == b.Keys && binding.Slot == to))
                throw ReservedSlot(binding.Slot);
            if (binding.Keys == a.Keys && binding.Slot == from)
                bindings[i] = binding with { Keys = b.Keys, Slot = to };
            else if (binding.Keys == b.Keys && binding.Slot == to)
                bindings[i] = binding with { Keys = a.Keys, Slot = from };
        }
    }

    // Apply appearance edits and shelf relinks to the full key too. The editor
    // cannot see retired gestures and must not erase them on these changes.
    private static void PreserveAppearanceEdits(List<ReservedDeckKey> bindings)
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            var entry = bindings[i];
            if (entry.Unchanged || !entry.Keys.TryGetValue(entry.Slot, out var edited)) continue;
            if (entry.Visible == null) throw ReservedSlot(entry.Slot);
            GeuttunDeckKey WithEdits(GeuttunDeckKey key) => key with
            {
                Target = key.Action == GeuttunDeckActions.Shelf ? edited.Target : key.Target,
                Title = edited.Title, Color = edited.Color, Icon = edited.Icon, StoredImage = edited.StoredImage,
                Look = edited.Look, ButtonLocked = edited.ButtonLocked
            };
            if (WithEdits(entry.Visible) == edited)
                bindings[i] = entry with { Visible = edited, Original = WithEdits(entry.Original) };
        }
    }

    // An older XL file may contain widget actions in a folder, in another profile,
    // on a secondary gesture, or in a sequence. Preserve slot numbers and identities.
    private void ProjectInstalledKeys(GeuttunDeckState state, List<ReservedDeckKey>? reserved)
    {
        bool Retired(string action, string target) => action == "widget" && !catalog.Includes(WidgetEntry.ById(target));
        bool Unavailable(GeuttunDeckStep? step) => step != null && Retired(step.Action, step.Target);

        foreach (var page in LayoutPages(state))
        foreach (var (slot, key) in page.Keys.ToArray())
        {
            var tap = Retired(key.Action, key.Target);
            var hold = Unavailable(key.Hold);
            var twice = Unavailable(key.Double);
            // Never silently execute half a macro when a step is no longer installed.
            var sequence = key.Steps?.Any(Unavailable) == true;
            if (!tap && !hold && !twice && !sequence) continue;
            GeuttunDeckKey? visible = key with
            {
                Action = tap || sequence ? "none" : key.Action,
                Target = tap || sequence ? "" : key.Target,
                Steps = sequence ? null : key.Steps,
                Hold = hold ? null : key.Hold,
                Double = twice ? null : key.Double
            };
            if (tap && visible.Hold == null && visible.Double == null)
            {
                visible = null;
                page.Keys.Remove(slot);
                page.Unavailable |= 1UL << slot;
            }
            else page.Keys[slot] = visible;
            reserved?.Add(new(page.Keys, slot, key, visible));
        }
    }
}
