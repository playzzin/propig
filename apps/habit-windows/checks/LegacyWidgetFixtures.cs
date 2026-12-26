using ProPig.Habits;

// Exercise the original readers, editor, sync and migration code against the historical
// surface set. The installed Windows catalog is tested separately in fresh WPF processes.
internal static class LegacyWidgetFixtures
{
    internal static readonly DesktopWidgetCatalog Catalog = new(WidgetEntry.All.Append(WidgetEntry.DetachedMemo), new VersionOneXL());

    private sealed class VersionOneXL() : GeuttunDeckModel("xl.json", 8, 4)
    {
        internal override GeuttunDeckState Defaults() => new(1, "home",
        [
            new("home", "홈", new()
            {
                [0] = Old("clock", "#164A42", "clock"), [1] = Old("system", "#23445B", "chart"),
                [2] = Old("memo-workspace", "#51412C", "note"), [3] = Old("todo-planner", "#403A5B", "star"),
                [4] = Old("habit-daily", "#314C50", "grid"), [31] = Next
            }),
            new("tools", "도구", new()
            {
                [0] = Old("usage", "#403A5B", "chart"), [1] = Old("calculator", "#23445B", "globe"), [31] = Previous
            })
        ]);

        private static GeuttunDeckKey Old(string id, string color, string icon) =>
            new(GeuttunDeckStore.KnownWidgetTargets[id], "widget", id, color, icon);
    }
}
