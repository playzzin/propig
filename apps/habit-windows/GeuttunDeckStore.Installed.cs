namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    // An older XL file may contain widget actions in a folder, in another profile,
    // on a secondary gesture, or in a sequence. Preserve slot numbers and identities.
    private void ProjectInstalledKeys(GeuttunDeckState state,
        List<(Dictionary<int, GeuttunDeckKey> Keys, int Slot, GeuttunDeckKey Original, GeuttunDeckKey? Visible)>? reserved)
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
            }
            else page.Keys[slot] = visible;
            reserved?.Add((page.Keys, slot, key, visible));
        }
    }
}
