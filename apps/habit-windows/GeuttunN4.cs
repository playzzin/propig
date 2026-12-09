namespace ProPig.Habits;

internal sealed class GeuttunN4 : GeuttunDeckModel
{
    internal static readonly GeuttunN4 Model = new();
    private GeuttunN4() : base("n4.json", columns: 5, rows: 2, knobs: 4) { }

    internal override GeuttunDeckState Defaults() => new(1, "home",
    [
        new("home", "홈", new()
        {
            [0] = Widget("clock", "#164A42", "clock"), [1] = Widget("system", "#23445B", "chart"),
            [2] = Widget("memo", "#51412C", "note"), [3] = Widget("todo", "#403A5B", "star"),
            [10] = Previous, [11] = Next,
        }),
        new("tools", "도구", new()
        {
            [0] = Widget("calendar", "#403A5B", "grid"), [1] = Widget("dock", "#23445B", "app"),
            [10] = Previous, [11] = Next,
        }),
    ]);
}
