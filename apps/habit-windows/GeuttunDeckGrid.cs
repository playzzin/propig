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
    internal static GeuttunDeckGrid For(GeuttunDeckState state) =>
        state.Profiles?.FirstOrDefault(p => p?.Id == state.ActiveProfileId)?.Grid ?? Default;
    internal static bool Expanded(IEnumerable<GeuttunDeckPage> pages) =>
        pages.Any(p => p?.Keys?.Keys.Any(k => k >= Default.Capacity) == true);
    internal static void Validate(GeuttunDeckGrid? grid)
    {
        if (grid.HasValue && !Options.Contains(grid.Value)) throw new InvalidDataException("지원하지 않는 그뚠XL 키 배열입니다.");
    }
}

internal sealed partial class GeuttunDeckStore
{
    private static void AssignGrid(GeuttunDeckState state, GeuttunDeckGrid grid)
    {
        if (GeuttunDeckGrid.For(state) == grid) return;
        PrepareProfiles(state);
        int index = ProfileIndex(state, state.ActiveProfileId!);
        state.Profiles![index] = state.Profiles[index] with { Grid = grid == GeuttunDeckGrid.Default ? null : grid };
    }

    internal GeuttunDeckState SetGrid(string profileId, GeuttunDeckGrid grid) => EditLayout(state =>
    {
        if (ActiveProfile(state) != profileId) throw new InvalidOperationException(Changed);
        GeuttunDeckGrid.Validate(grid);
        AssignGrid(state, grid);
        return $"키 배열 {grid.Label}";
    });
}
