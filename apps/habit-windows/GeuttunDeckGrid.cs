using System.IO;

namespace ProPig.Habits;

// Stable key numbers are independent of the number of visible columns. A smaller profile
// viewport never removes a key, a group, or its artwork from the underlying pages.
internal readonly record struct GeuttunDeckGrid(int Columns, int Rows)
{
    internal static readonly GeuttunDeckGrid Default = new(8,4);
    internal static readonly GeuttunDeckGrid[] Options = [Default, new(8,5), new(10,4), new(10,5)];
    internal const int Maximum = 50;
    internal int Capacity => Columns * Rows;
    internal string Label => $"{Columns}×{Rows}";
    internal string DeviceNotice(GeuttunDeckGrid previous, bool moveCorner)
    {
        var lines = new List<string>();
        if (Capacity > Default.Capacity) lines.Add($"33~{Capacity}번은 화면 전용 키예요.");
        if (previous.Columns != Columns)
            lines.Add("번호로 연결한 키 폴더는 번호가 유지되고 9~32번의 화면 위치가 달라져요.");
        else if (Columns != Default.Columns)
            lines.Add("9~32번의 화면 위치는 실물 XL과 달라요.");
        if (moveCorner && Capacity != previous.Capacity)
            lines.Add($"‘다음 페이지’는 {previous.Capacity}번에서 {Capacity}번으로 옮겨요.");
        return string.Join(" ", lines);
    }
    internal static GeuttunDeckGrid For(GeuttunDeckState state) =>
        state.Profiles?.FirstOrDefault(p => p?.Id == state.ActiveProfileId)?.Grid ?? Default;
    internal static bool Pinned(GeuttunDeckState state) =>
        state.Profiles?.FirstOrDefault(p => p?.Id == state.ActiveProfileId)?.PinNext == true;

    internal static bool MovesNext(GeuttunDeckPage page, int from, int to) =>
        from != to && page.Keys.GetValueOrDefault(from)?.Action == "next-page";

    internal string? Conflict(GeuttunDeckState state)
    {
        int from = For(state).Capacity - 1, to = Capacity - 1;
        var page = state.Pages.FirstOrDefault(p => MovesNext(p, from, to) && p.Keys.ContainsKey(to));
        return page == null ? null : $"‘{page.Name}’ {to+1}번 키가 사용 중이에요. 키를 옮기거나 고정을 풀어 주세요.";
    }
    internal static bool Expanded(IEnumerable<GeuttunDeckPage> pages) =>
        pages.Any(p => p?.Keys?.Keys.Any(k => k >= Default.Capacity) == true);
    internal static void Validate(GeuttunDeckGrid? grid)
    {
        if (grid.HasValue && !Options.Contains(grid.Value)) throw new InvalidDataException("지원하지 않는 그뚠XL 키 배열입니다.");
    }
}

internal sealed partial class GeuttunDeckStore
{
    private static void AssignGrid(GeuttunDeckState state, GeuttunDeckGrid grid, bool pinNext)
    {
        if (GeuttunDeckGrid.For(state) == grid && GeuttunDeckGrid.Pinned(state) == pinNext) return;
        PrepareProfiles(state);
        int index = ProfileIndex(state, state.ActiveProfileId!);
        state.Profiles![index] = state.Profiles[index] with { Grid = grid == GeuttunDeckGrid.Default ? null : grid, PinNext = pinNext };
    }

    internal GeuttunDeckState SetGrid(string profileId, GeuttunDeckGrid grid, bool? pinNext = null,
        GeuttunDeckGrid? expected = null) => EditLayout(state =>
    {
        if (ActiveProfile(state) != profileId) throw new InvalidOperationException(Changed);
        GeuttunDeckGrid.Validate(grid);
        var active = GeuttunDeckGrid.For(state);
        if (expected != null && expected != active) throw new InvalidOperationException(Changed);
        var pin = pinNext ?? GeuttunDeckGrid.Pinned(state);
        if (pin)
        {
            if (grid.Conflict(state) is {} conflict) throw new InvalidOperationException(conflict);
            int from = active.Capacity - 1, to = grid.Capacity - 1;
            foreach (var page in state.Pages.Where(p => GeuttunDeckGrid.MovesNext(p, from, to)))
            {
                page.Keys.Add(to, page.Keys[from]);
                page.Keys.Remove(from);
            }
        }
        AssignGrid(state, grid, pin);
        return $"키 배열 {grid.Label}";
    });
}
