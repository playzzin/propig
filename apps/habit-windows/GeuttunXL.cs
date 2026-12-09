namespace ProPig.Habits;

internal sealed class GeuttunXL : GeuttunDeckModel
{
    internal static readonly GeuttunXL Model = new();
    private GeuttunXL() : base("xl.json", columns: 8, rows: 4) { }

    internal override GeuttunDeckState Defaults() => new(1, "home",
    [
        new("home", "홈", new()
        {
            [0] = Widget("clock", "#164A42", "clock"), [1] = Widget("system", "#23445B", "chart"),
            [2] = Widget("memo", "#51412C", "note"), [3] = Widget("todo", "#403A5B", "star"),
            [4] = Widget("calendar", "#314C50", "grid"), [31] = Next,
        }),
        new("tools", "도구", new()
        {
            [0] = Widget("calendar", "#403A5B", "grid"), [1] = Widget("dock", "#23445B", "app"), [31] = Previous,
        }),
    ]);
}
