namespace ProPig.Habits;

// Public API list prices (USD per 1M tokens) used to show what local usage would cost at pay-as-you-go
// prices. A subscription is not billed this way. The table and its order follow AgentMeter
// (MIT License, Copyright (c) 2026 cheapbutsimilar), crates/core/src/pricing.rs.
// Unknown models have no price and are reported as unpriced.
internal static class PcUsagePricing
{
    internal readonly record struct Price(double Input, double Output, double CacheWrite, double CacheRead);

    // Most specific pattern first: "opus-5-5" must win over "opus-5".
    private static readonly (string Pattern, Price Price)[] Claude =
    [
        ("fable-5-2", new(8.0, 40.0, 10.0, 0.20)),
        ("mythos-5-2", new(8.0, 40.0, 10.0, 0.20)),
        ("fable-5-1", new(10.0, 50.0, 12.5, 0.25)),
        ("mythos-5-1", new(10.0, 50.0, 12.5, 0.25)),
        ("fable-5", new(10.0, 50.0, 12.5, 1.0)),
        ("mythos-5", new(10.0, 50.0, 12.5, 1.0)),
        ("opus-5-5", new(4.0, 20.0, 5.0, 0.20)),
        ("opus-5", new(5.0, 25.0, 6.25, 0.50)),
        ("opus-4-8", new(5.0, 25.0, 6.25, 0.50)),
        ("opus-4-7", new(5.0, 25.0, 6.25, 0.50)),
        ("opus-4-6", new(5.0, 25.0, 6.25, 0.50)),
        ("opus-4-5", new(5.0, 25.0, 6.25, 0.50)),
        ("opus-4", new(15.0, 75.0, 18.75, 1.50)),
        ("3-opus", new(15.0, 75.0, 18.75, 1.50)),
        ("sonnet-5-5", new(2.0, 10.0, 2.5, 0.10)),
        ("sonnet-5", new(2.0, 10.0, 2.5, 0.20)),
        ("sonnet-4", new(3.0, 15.0, 3.75, 0.30)),
        ("3-7-sonnet", new(3.0, 15.0, 3.75, 0.30)),
        ("3-5-sonnet", new(3.0, 15.0, 3.75, 0.30)),
        ("haiku-5-5", new(0.10, 0.50, 0.125, 0.01)),
        ("haiku-4-5", new(1.0, 5.0, 1.25, 0.10)),
        ("3-5-haiku", new(0.80, 4.0, 1.0, 0.08)),
        ("3-haiku", new(0.25, 1.25, 0.30, 0.03)),
    ];

    private static readonly (string Pattern, Price Price)[] OpenAi =
    [
        ("gpt-5-nano", new(0.05, 0.40, 0.05, 0.005)),
        ("gpt-5-mini", new(0.25, 2.0, 0.25, 0.025)),
        ("codex-mini", new(1.5, 6.0, 1.5, 0.375)),
        ("gpt-5", new(1.25, 10.0, 1.25, 0.125)),
        ("gpt-4-1", new(2.0, 8.0, 2.0, 0.50)),
        ("o4-mini", new(1.1, 4.4, 1.1, 0.275)),
        ("o3", new(2.0, 8.0, 2.0, 0.50)),
    ];

    internal static Price? Find(string provider, string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        var table = provider switch { "claude" => Claude, "codex" => OpenAi, _ => null };
        if (table == null) return null;
        var name = model.ToLowerInvariant().Replace('.', '-').Replace('_', '-');
        foreach (var (pattern, price) in table)
            if (name.Contains(pattern, StringComparison.Ordinal)) return price;
        return null;
    }

    internal static double? Cost(string provider, string? model, long input, long output, long cacheWrite, long cacheRead) =>
        Find(provider, model) is { } price
            ? (input * price.Input + output * price.Output + cacheWrite * price.CacheWrite + cacheRead * price.CacheRead) / 1_000_000d
            : null;

    // Cache reads cost a fraction of fresh input, so they count at 10% to keep tools with heavy caching comparable.
    internal static long Weighted(long input, long output, long cacheWrite, long cacheRead) =>
        (long)Math.Round(input + output + cacheWrite + cacheRead * 0.1, MidpointRounding.AwayFromZero);
}
