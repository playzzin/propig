namespace ProPig.Habits;

internal sealed partial record GeuttunDeckHotkey
{
    internal static IReadOnlyDictionary<ushort, string> MainKeys { get; } = BuildKeys();

    private static Dictionary<ushort, string> BuildKeys()
    {
        var keys = new Dictionary<ushort,string>();
        for (ushort k = 0x41; k <= 0x5a; k++) keys[k] = ((char)k).ToString();
        for (ushort k = 0x30; k <= 0x39; k++) keys[k] = ((char)k).ToString();
        for (ushort k = 0x70; k <= 0x87; k++) keys[k] = "F" + (k - 0x6f);
        foreach (var (k, name) in new (ushort,string)[] {
            (0x08,"Backspace"), (0x09,"Tab"), (0x0d,"Enter"), (0x1b,"Esc"), (0x20,"Space"), (0x21,"Page Up"),
            (0x22,"Page Down"), (0x23,"End"), (0x24,"Home"), (0x25,"Left"), (0x26,"Up"), (0x27,"Right"), (0x28,"Down"),
            (0x2c,"Print Screen"), (0x2d,"Insert"), (0x2e,"Delete"), (0xba,"Semicolon"), (0xbb,"Plus"), (0xbc,"Comma"),
            (0xbd,"Minus"), (0xbe,"."), (0xbf,"Slash"), (0xc0,"Backtick"), (0xdb,"Bracket Left"), (0xdc,"Backslash"),
            (0xdd,"Bracket Right"), (0xde,"Quote"), (0xad,"Volume Mute"), (0xae,"Volume Down"), (0xaf,"Volume Up"),
            (0xb0,"Next Track"), (0xb1,"Previous Track"), (0xb2,"Media Stop"), (0xb3,"Play/Pause") }) keys[k] = name;
        return keys;
    }

    internal static GeuttunDeckHotkey? Compose(ushort key, Modifiers mods)
    {
        if (Supported.TryGetValue((key, mods), out var preset)) return preset;
        if (IsBlocked(key, mods)) return null;
        if (!MainKeys.TryGetValue(key, out var name) || (mods & ~(Modifiers.Win | Modifiers.Ctrl | Modifiers.Alt | Modifiers.Shift)) != 0)
            return null;
        bool media = key is >= 0xad and <= 0xb3;
        var parts = new List<string>(5);
        if (mods.HasFlag(Modifiers.Win)) parts.Add("Win");
        if (mods.HasFlag(Modifiers.Ctrl)) parts.Add("Ctrl");
        if (mods.HasFlag(Modifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(Modifiers.Shift)) parts.Add("Shift");
        parts.Add(name);
        return new(string.Join("+", parts), key, mods, media || key == 0x2c ? Destination.Windows : Destination.PreviousApp);
    }

    // Win+L stays available through the "PC 잠금" preset, which locks without sending input.
    internal static bool IsBlocked(ushort key, Modifiers modifiers) =>
        key == 0x2e && (modifiers & (Modifiers.Ctrl | Modifiers.Alt)) == (Modifiers.Ctrl | Modifiers.Alt);

    internal static bool WasLockShortcut(string? value) => value == "PC 잠금 (Win+L)" ||
        ParseChordParts(value) is (0x4c, Modifiers.Win);

    internal static bool IsBlocked(string? value) =>
        ParseChordParts(value) is { } chord && IsBlocked(chord.Key, chord.With);

    private static GeuttunDeckHotkey? ParseChord(string? value) =>
        ParseChordParts(value) is { } chord ? Compose(chord.Key, chord.With) : null;

    private static (ushort Key, Modifiers With)? ParseChordParts(string? value)
    {
        if (value is not {Length: >= 1 and <= 64}) return null;
        var parts = value.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 5) return null;
        Modifiers mods = Modifiers.None;
        foreach (var token in parts[..^1])
        {
            var flag = token.ToUpperInvariant() switch { "WIN" => Modifiers.Win, "CTRL" or "CONTROL" => Modifiers.Ctrl, "ALT" => Modifiers.Alt, "SHIFT" => Modifiers.Shift, _ => Modifiers.None };
            if (flag == Modifiers.None || mods.HasFlag(flag)) return null;
            mods |= flag;
        }
        var name = parts[^1].ToUpperInvariant() switch
        {
            "DEL" => "Delete",
            "ESCAPE" => "Esc",
            _ => parts[^1]
        };
        var key = MainKeys.FirstOrDefault(pair => string.Equals(pair.Value, name, StringComparison.OrdinalIgnoreCase)).Key;
        return key == 0 ? null : (key, mods);
    }
}
