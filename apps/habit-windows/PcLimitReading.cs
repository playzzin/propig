namespace ProPig.Habits;

// A limit window as read from a provider: used share (0-100), not the remaining share.
internal sealed record PcLimitReading(string Id, double Used, long? ResetsAt, int? Minutes, string? Model = null);
