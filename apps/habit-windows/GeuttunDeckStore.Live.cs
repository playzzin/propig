namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    // Readers for live habit, to-do and AI usage keys. Null in checks and when the host has no account data.
    internal GeuttunDeckLiveSources? LiveData { get; init; }
}
