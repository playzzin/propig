using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

// One action a key can run besides its main one: a long or double press, or a step of a sequence.
// Delay is the pause in milliseconds before a sequence step; Hold and Double always use 0.
internal sealed record GeuttunDeckStep(string Action, string Target, int Delay = 0);

// The steps of a "sequence" key, compared by content so keys stay value-equal records.
[JsonConverter(typeof(GeuttunDeckSteps.Converter))]
internal sealed class GeuttunDeckSteps : IReadOnlyList<GeuttunDeckStep>, IEquatable<GeuttunDeckSteps>
{
    internal const int MaxSteps = 10;
    internal const int MaxDelay = 10_000;
    private readonly GeuttunDeckStep[] items;

    internal GeuttunDeckSteps(IEnumerable<GeuttunDeckStep> steps) => items = steps.ToArray();

    public int Count => items.Length;
    public GeuttunDeckStep this[int index] => items[index];
    public IEnumerator<GeuttunDeckStep> GetEnumerator() => ((IEnumerable<GeuttunDeckStep>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();

    public bool Equals(GeuttunDeckSteps? other) => other is not null && items.SequenceEqual(other.items);
    public override bool Equals(object? obj) => Equals(obj as GeuttunDeckSteps);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in items) hash.Add(item);
        return hash.ToHashCode();
    }
    public static bool operator ==(GeuttunDeckSteps? left, GeuttunDeckSteps? right) => left?.Equals(right) ?? right is null;
    public static bool operator !=(GeuttunDeckSteps? left, GeuttunDeckSteps? right) => !(left == right);

    internal sealed class Converter : JsonConverter<GeuttunDeckSteps>
    {
        public override GeuttunDeckSteps Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<GeuttunDeckStep[]>(ref reader, options) ?? throw new JsonException());
        public override void Write(Utf8JsonWriter writer, GeuttunDeckSteps value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.items, options);
    }
}

internal static class GeuttunDeckKeyLogic
{
    // Actions a press variant or a sequence step may run. A sequence never contains another sequence.
    internal static bool StepAction(string action) => action is "widget" or "web" or "app" or "folder" or "file" or "reveal" or
        "hotkey" or "layouts" or "page" or "next-page" or "previous-page" or "audio";

    // True when the key uses fields that apps before version 3 would drop on rewrite.
    internal static bool HasExtensions(this GeuttunDeckKey key) => key.Hold != null || key.Double != null || key.Steps != null;

    // Every action the key can run: main, long press, double press and sequence steps.
    internal static IEnumerable<GeuttunDeckStep> Actions(this GeuttunDeckKey key)
    {
        if (key.Action != "sequence") yield return new(key.Action, key.Target);
        if (key.Steps != null) foreach (var step in key.Steps) yield return step;
        if (key.Hold != null) yield return key.Hold;
        if (key.Double != null) yield return key.Double;
    }

    internal static IEnumerable<string> PageLinks(this GeuttunDeckKey key) =>
        key.Actions().Where(step => step.Action == "page").Select(step => step.Target);

    // Run one of the key's other actions through the normal single-action path.
    internal static GeuttunDeckKey As(this GeuttunDeckKey key, GeuttunDeckStep step) =>
        key with { Action = step.Action, Target = step.Target, Hold = null, Double = null, Steps = null };

    internal static GeuttunDeckKey MapPageLinks(this GeuttunDeckKey key, Func<string, string> map)
    {
        GeuttunDeckStep? Map(GeuttunDeckStep? step) => step is { Action: "page" } ? step with { Target = map(step.Target) } : step;
        return key with
        {
            Target = key.Action == "page" ? map(key.Target) : key.Target,
            Hold = Map(key.Hold),
            Double = Map(key.Double),
            Steps = key.Steps == null ? null : new(key.Steps.Select(step => Map(step)!))
        };
    }

    // After a page is deleted, drop whatever pointed at it. A sequence left with no step does nothing.
    internal static GeuttunDeckKey WithoutPage(this GeuttunDeckKey key, string pageId)
    {
        bool Gone(GeuttunDeckStep? step) => step is { Action: "page" } && step.Target == pageId;
        if (!key.PageLinks().Contains(pageId)) return key;
        var steps = key.Steps?.Where(step => !Gone(step)).ToArray();
        var result = key with
        {
            Hold = Gone(key.Hold) ? null : key.Hold,
            Double = Gone(key.Double) ? null : key.Double,
            Steps = steps == null ? null : new(steps)
        };
        if (key.Action == "page" && key.Target == pageId || key.Action == "sequence" && steps is { Length: 0 })
            result = result with { Action = "none", Target = "", Steps = null };
        return result;
    }
}
