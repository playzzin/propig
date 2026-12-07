using System.Text.Json;

namespace ProPig.Habits;

internal static class PcUsagePlans
{
    internal static string? Codex(string? tier) => tier?.Trim().ToLowerInvariant() switch
    {
        "free" => "ChatGPT Free",
        "go" => "ChatGPT Go",
        "plus" => "ChatGPT Plus",
        "pro" => "ChatGPT Pro",
        "prolite" => "ChatGPT Pro Lite",
        "promax" => "ChatGPT Pro Max",
        "team" => "ChatGPT Team",
        "business" => "ChatGPT Business",
        "enterprise" => "ChatGPT Enterprise",
        "edu" => "ChatGPT Edu",
        "edu_plus" => "ChatGPT Edu Plus",
        "edu_pro" => "ChatGPT Edu Pro",
        _ => null
    };

    internal static string? CodexAccount(JsonElement account) => Text(account, "type") switch
    {
        "chatgpt" => Codex(Text(account, "planType")),
        "apiKey" or "apikey" => "API 키",
        _ => null
    };

    internal static string? Claude(JsonElement account) => Text(account, "authMethod") switch
    {
        "api_key" or "api_key_helper" => "API 키",
        "third_party" => "외부 공급자",
        "claude.ai" or "oauth_token" => Text(account, "subscriptionType")?.Trim().ToLowerInvariant() switch
        {
            "free" => "Claude Free",
            "pro" => "Claude Pro",
            "max" => "Claude Max",
            "team" => "Claude Team",
            "enterprise" => "Claude Enterprise",
            _ => null
        },
        _ => null
    };

    internal static string? Gemini(string? tier) => tier?.Trim().ToLowerInvariant() switch
    {
        "free" => "Google AI Free",
        "plus" or "ai plus" or "google ai plus" => "Google AI Plus",
        "pro" or "ai pro" or "google ai pro" => "Google AI Pro",
        "ultra" or "ai ultra" or "google ai ultra" => "Google AI Ultra",
        "antigravity starter quota" => "Antigravity Starter Quota",
        "trial" => "Antigravity Trial",
        "enterprise" => "Antigravity Enterprise",
        _ => null
    };

    private static string? Text(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
