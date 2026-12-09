namespace ProPig.Habits;

internal static class GeuttunDeckRoutes
{
    internal static bool IsDeck(DesktopSurface? surface) => surface is DesktopSurface.GeuttunXL;

    internal static readonly (string Former, string Current, DesktopSurface OldSurface)[] Legacy =
    [
        ("mirabox", "geuttun-xl", DesktopSurface.MiraBox),
    ];

    internal static bool IsRetired(string? id) => string.Equals(id, "geuttun-n4", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, "mirabox-n4", StringComparison.OrdinalIgnoreCase);

    internal static string? CurrentId(string? id)
    {
        if (IsRetired(id)) return null;
        foreach (var pair in Legacy) if (id == pair.Former) return pair.Current;
        return id;
    }
    internal static bool IsLegacy(string? id) => Legacy.Any(pair => pair.Former == id);

    internal static void Migrate<T>(Dictionary<string, T>? rows)
    {
        if (rows == null) return;
        foreach (var pair in Legacy)
            if (rows.Remove(pair.Former, out var value)) rows.TryAdd(pair.Current, value);
    }

    internal static void Migrate(HashSet<string>? open)
    {
        if (open == null) return;
        open.RemoveWhere(IsRetired);
        foreach (var pair in Legacy)
            if (open.Remove(pair.Former)) open.Add(pair.Current);
    }
}
