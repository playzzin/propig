namespace ProPig.Habits;

internal static class GeuttunDeckRoutes
{
    internal static bool IsDeck(DesktopSurface? surface) => surface is DesktopSurface.GeuttunXL or DesktopSurface.GeuttunN4;

    internal static readonly (string Former, string Current, DesktopSurface OldSurface)[] Legacy =
    [
        ("mirabox", "geuttun-xl", DesktopSurface.MiraBox),
        ("mirabox-n4", "geuttun-n4", DesktopSurface.MiraBoxN4),
    ];

    internal static string? CurrentId(string? id)
    {
        foreach (var pair in Legacy) if (id == pair.Former) return pair.Current;
        return id;
    }
    internal static bool IsLegacy(string? id) => id != CurrentId(id);

    internal static void Migrate<T>(Dictionary<string, T>? rows)
    {
        if (rows == null) return;
        foreach (var pair in Legacy)
            if (rows.Remove(pair.Former, out var value)) rows.TryAdd(pair.Current, value);
    }

    internal static void Migrate(HashSet<string>? open)
    {
        if (open == null) return;
        foreach (var pair in Legacy)
            if (open.Remove(pair.Former)) open.Add(pair.Current);
    }
}
