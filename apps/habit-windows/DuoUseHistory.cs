namespace ProPig.Habits;

// Kept on this desktop for the session. No clipboard, launch arguments, URLs or labels on disk.
internal static class DuoUseHistory
{
    private sealed record Use(int Hits,long Order);
    private static readonly Dictionary<string,Dictionary<string,Use>> owners = new(StringComparer.OrdinalIgnoreCase);
    private static long serial;
    internal static void Mark(string owner,GeuttunDeckKey key)
    {
        if (ProgramLibrary.Identity(key) is not { } id) return;
        lock (owners)
        {
            if (!owners.TryGetValue(owner,out var rows)) owners[owner]=rows=[];
            rows[id]=new(Math.Min(10000,(rows.GetValueOrDefault(id)?.Hits ?? 0)+1),++serial);
            if (rows.Count>128) rows.Remove(rows.MinBy(x=>x.Value.Order).Key);
        }
    }
    internal static void Clear(string owner) { lock (owners) owners.Remove(owner); }

    internal static DeckMatch[] List(string owner, IEnumerable<DeckMatch> source, bool frequent)
    {
        lock (owners)
        {
            if (!owners.TryGetValue(owner,out var rows)) return [];
            return source.Where(m=>m.ProgramId!=null && rows.ContainsKey(m.ProgramId) && m.CanEdit && !m.NeedsRepair)
                .DistinctBy(m=>m.ProgramId).OrderByDescending(m=>frequent ? rows[m.ProgramId!].Hits : 0)
                .ThenByDescending(m=>rows[m.ProgramId!].Order).Take(12).ToArray();
        }
    }
}
