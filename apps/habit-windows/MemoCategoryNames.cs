using System.IO;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

// A memo's colour is its category. The web app keeps the six names on users/{uid} `memoCategoryNames`
// (src/utils/memoCategories.ts): every colour is written, a value equal to the colour's own name means "not renamed".
// This PC keeps one copy per owner (guest or account) so names show offline and for guests.
internal sealed class MemoCategoryNames
{
    internal const string Field = "memoCategoryNames";
    internal const int MaxLength = 20;
    // One instance per owner file on each UI thread, so every memo view of that owner shows the same names.
    [ThreadStatic] private static Dictionary<string, MemoCategoryNames>? open;
    private readonly WidgetSettingsFile<Cache> file;
    private Dictionary<string, string> renamed = new(StringComparer.Ordinal);

    internal sealed class Cache
    {
        public Dictionary<string, string>? Names { get; set; }
        // A rename made on this PC that the account has not confirmed yet.
        public bool Pending { get; set; }
    }

    internal event Action? Changed;
    internal bool Pending { get; private set; }

    private MemoCategoryNames(string path)
    {
        file = new(path);
        Load(notify: false);
    }

    internal static string PathFor(string root, string? uid) =>
        Path.Combine(root, "memo-categories", PublicWidgetView.AccountProfileName(uid) + ".json");

    internal static MemoCategoryNames For(string root, string? uid)
    {
        var path = Path.GetFullPath(PathFor(root, uid));
        open ??= new(StringComparer.OrdinalIgnoreCase);
        if (open.TryGetValue(path, out var names)) names.Load(notify: true);
        else open[path] = names = new(path);
        return names;
    }

    internal static string DefaultName(string color) => NativeMemo.Colors[color].Name;

    internal string NameOf(string color) => renamed.GetValueOrDefault(color) ?? DefaultName(color);

    // The wire form the web app writes: all six colours with their current names.
    internal Dictionary<string, string> WireNames() =>
        NativeMemo.Colors.Keys.ToDictionary(color => color, NameOf, StringComparer.Ordinal);

    internal static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = new StringBuilder(value.Length);
        var space = false;
        foreach (var raw in value)
        {
            var c = raw is <= '\u001f' or '\u007f' ? ' ' : raw;
            if (char.IsWhiteSpace(c))
            {
                space = text.Length > 0;
                continue;
            }
            if (space) text.Append(' ');
            space = false;
            text.Append(c);
        }
        if (text.Length <= MaxLength) return text.ToString();
        var length = char.IsHighSurrogate(text[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
        return text.ToString(0, length).TrimEnd();
    }

    // Only known colours with a usable, actually renamed value survive; anything else shows the colour name.
    internal static Dictionary<string, string> Parse(IEnumerable<KeyValuePair<string, string?>>? raw)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (color, value) in raw ?? [])
        {
            if (!NativeMemo.Colors.ContainsKey(color) || value == null) continue;
            var name = Normalize(value);
            if (name.Length > 0 && name != DefaultName(color)) names[color] = name;
        }
        return names;
    }

    internal bool Matches(string color, string term, System.Globalization.CompareInfo culture) =>
        culture.IndexOf(NameOf(color), term, System.Globalization.CompareOptions.IgnoreCase) >= 0;

    /// <summary>Renames one category on this PC. An account rename stays pending until the account confirms it.</summary>
    internal bool Rename(string color, string value, bool account)
    {
        if (!NativeMemo.Colors.ContainsKey(color)) return false;
        var name = Normalize(value);
        var next = new Dictionary<string, string>(renamed, StringComparer.Ordinal);
        if (name.Length == 0 || name == DefaultName(color)) next.Remove(color);
        else next[color] = name;
        if (Same(next, renamed)) return false;
        Replace(next, account || Pending);
        return true;
    }

    internal void ApplyRemote(IEnumerable<KeyValuePair<string, string?>>? remote)
    {
        if (Pending) return;
        var next = Parse(remote);
        if (!Same(next, renamed)) Replace(next, pending: false);
    }

    internal void MarkUploaded(IReadOnlyDictionary<string, string> sent)
    {
        if (!Pending || !Same(Parse(sent.Select(pair => KeyValuePair.Create(pair.Key, (string?)pair.Value))), renamed)) return;
        Replace(renamed, pending: false);
    }

    // After an account reset the account's names are gone; an unconfirmed rename belonged to the old data.
    internal void Discard() => Replace(new(StringComparer.Ordinal), pending: false);

    private void Replace(Dictionary<string, string> next, bool pending)
    {
        var changed = !Same(next, renamed);
        renamed = next;
        Pending = pending;
        try
        {
            file.ReadOrUpdate(() => new Cache(), cache =>
            {
                cache.Names = new(next, StringComparer.Ordinal);
                cache.Pending = pending;
            }, replaceInvalid: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // The names stay in use for this session; the next change or refresh writes the copy again.
        }
        if (changed) Changed?.Invoke();
    }

    private void Load(bool notify)
    {
        Dictionary<string, string> next;
        bool pending;
        try
        {
            var cache = file.Exists ? file.ReadOrUpdate(() => new Cache(), replaceInvalid: true) : new Cache();
            next = Parse(cache.Names?.Select(pair => KeyValuePair.Create(pair.Key, (string?)pair.Value)));
            pending = cache.Pending;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return; }
        var changed = !Same(next, renamed);
        renamed = next;
        Pending = pending;
        if (changed && notify) Changed?.Invoke();
    }

    private static bool Same(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
}
