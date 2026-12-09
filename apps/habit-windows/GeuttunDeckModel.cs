namespace ProPig.Habits;

internal abstract class GeuttunDeckModel(string fileName, int columns, int rows, int knobs = 0)
{
    internal string FileName { get; } = fileName;
    internal int Columns { get; } = columns;
    internal int Rows { get; } = rows;
    internal int Knobs { get; } = knobs;
    internal int GridSlots => Rows * Columns;
    internal int Capacity => GridSlots + Knobs;

    internal static GeuttunDeckModel For(GeuttunDeckKind kind) => kind switch
    {
        GeuttunDeckKind.XL => GeuttunXL.Model,
        GeuttunDeckKind.N4 => GeuttunN4.Model,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal abstract GeuttunDeckState Defaults();

    protected static GeuttunDeckKey Widget(string id, string color, string icon) =>
        new(GeuttunDeckStore.WidgetTargets[id], "widget", id, color, icon);
    protected static readonly GeuttunDeckKey Next = new("다음 페이지", "next-page", "", "#25413D", "arrow");
    protected static readonly GeuttunDeckKey Previous = new("이전 페이지", "previous-page", "", "#25413D", "arrow");
}
