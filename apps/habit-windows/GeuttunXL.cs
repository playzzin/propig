namespace ProPig.Habits;

internal sealed class GeuttunXL : GeuttunDeckModel
{
    internal static readonly GeuttunXL Model = new();
    private GeuttunXL() : base("xl.json", columns: 8, rows: 4) { }

    internal override GeuttunDeckState Defaults() => new(GeuttunDeckStore.NativeLauncherVersion, "home",
    [
        new("home", "홈", new()
        {
            [0] = Widget("quick-launcher", "#225248", "app"), [31] = Next,
        }),
        new("tools", "도구", new()
        {
            [0] = new("탐색기", "hotkey", "Win+E", "#23445B", "folder"),
            [1] = new("화면 캡처", "hotkey", "Win+Shift+S", "#51412C", "grid"), [31] = Previous,
        }),
    ]) { ActiveProfileId = "default", Profiles = [new("default", "기본 프로필")] };
}
