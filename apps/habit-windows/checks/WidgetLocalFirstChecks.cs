using System.Globalization;
using System.Text.Json;
using ProPig.Habits;

internal static class WidgetLocalFirstChecks
{
    internal static async Task Run()
    {
        using var fixture = new FixtureDirectory();
        CheckHabits(fixture.Child("habits"));
        CheckLayouts(fixture.Child("layouts"));
        CheckTrust(fixture.Child("trust"));
        CheckWeather(fixture.Child("weather"));
        await WidgetWeatherSyncChecks.Run(Path.Combine(fixture.Child("sync"), "profile"));
        Console.WriteLine("PASS local-first habits, versioned layout migration, scoped panel trust and native weather.");
    }

    private static void CheckHabits(string path)
    {
        var today = FirebaseHabits.Today;
        var yesterday = today.AddDays(-1);
        var guest = new HabitLedger(path, null);
        var first = new HabitLedger(path, "habit-owner-a");
        var second = new HabitLedger(path, "habit-owner-b");
        var guestHabit = guest.AddGuest("  물 마시기  ").Templates.Single();
        Check(guestHabit.Name == "물 마시기", "The guest habit should preserve the trimmed title.");
        guest.Set(today, guestHabit, true);
        var reopenedGuest = new HabitLedger(path, null).Read();
        Check(Checked(reopenedGuest, today) && !Checked(reopenedGuest, yesterday) && reopenedGuest.Pending.Count == 0 &&
            first.Read().Templates.Length == 0 && second.Read().Templates.Length == 0,
            "A guest check persists for that day without creating an account sync operation or another owner's history.");
        Expect<InvalidOperationException>(() => first.AddGuest("Only local guests create a guest habit"));
        Expect<InvalidOperationException>(() => guest.Set(today.AddDays(1), guestHabit, true));

        // The same habit ID in three ledgers must never alias across owner boundaries.
        var firstHabit = guestHabit with { Name = "첫째 계정 습관", Checked = false };
        var secondHabit = guestHabit with { Name = "둘째 계정 습관", Checked = false };
        first.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>> { [today] = [firstHabit], [yesterday] = [firstHabit] });
        second.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>> { [today] = [secondHabit] });
        var before = first.Set(today, firstHabit, true).Pending.Single();
        var reopenedFirst = new HabitLedger(path, "habit-owner-a");
        var staleServer = reopenedFirst.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>> { [today] = [firstHabit] });
        Check(Checked(staleServer, today) && staleServer.Pending.Single() == before,
            "A cached server refresh may not replace an unacknowledged local check.");
        var replacement = reopenedFirst.Set(today, firstHabit, false).Pending.Single();
        var yesterdayEdit = reopenedFirst.Set(yesterday, firstHabit, true).Pending.Single(edit => edit.Day == yesterday);
        Check(before.Revision != replacement.Revision, "Each replacement check has its own revision.");
        first.Merge(Confirmed(before, firstHabit), [before]);
        var afterLateAck = first.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>>
        {
            [today] = [firstHabit with { Checked = true }],
            [yesterday] = [firstHabit],
        });
        Check(afterLateAck.Pending.ToHashSet().SetEquals([replacement, yesterdayEdit]) &&
            !Checked(afterLateAck, today) && Checked(afterLateAck, yesterday),
            "A late acknowledgement for the first check cannot remove its replacement or another day's edit.");
        second.Merge(Confirmed(replacement, secondHabit), [replacement]);
        Check(first.Read().Pending.Count == 2 && second.Read().Pending.Count == 0 &&
            HabitLedger.Rows(second.Read(), [today])[today].Single().Name == secondHabit.Name &&
            Checked(guest.Read(), today) && guest.Read().Templates.Length == 1,
            "Account changes and mismatched acknowledgements preserve the other owners' records.");

        first.Merge(Confirmed(replacement, firstHabit), [replacement]);
        first.Merge(Confirmed(yesterdayEdit, firstHabit), [yesterdayEdit]);
        var synced = first.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>>
        {
            [today] = [firstHabit],
            [yesterday] = [firstHabit with { Checked = true }],
        });
        Check(synced.Pending.Count == 0 && !Checked(reopenedFirst.Read(), today) && Checked(reopenedFirst.Read(), yesterday),
            "The exact acknowledgements clear both edits and the confirmed rows survive a fresh read.");
    }

    private static bool Checked(HabitLedger.Book book, DateOnly day) =>
        HabitLedger.Rows(book, [day])[day].Single().Checked;

    private static Dictionary<DateOnly, IReadOnlyList<Habit>> Confirmed(HabitLedger.Edit edit, Habit habit) =>
        new() { [edit.Day] = [habit with { Checked = edit.Value }] };

    private static void CheckLayouts(string path)
    {
        const string account = "layout-owner", packagedId = "fake-Package!Habits";
        var packed = new WidgetLayoutStore(path, packagedId);
        var unpacked = new WidgetLayoutStore(path, null);
        var oldChoices = Path.Combine(path, "widget.json");
        var oldLayout = Path.Combine(Directory.CreateDirectory(Path.Combine(path, "WidgetLayouts")).FullName, "unpackaged.json");
        var choices = new Choices { Width = 381 };
        choices.Habits[account] = ["legacy-habit"];
        File.WriteAllText(oldChoices, JsonSerializer.Serialize(choices));

        var note = new MemoWindowTarget("layout-note", false);
        var legacy = new DesktopLayout();
        legacy.SetOpen("calendar", account, true);
        legacy.SetOpen(note.RestoreKey, account, true);
        legacy.SetOpen(new MemoWindowTarget(note.Id, true).RestoreKey, account, true);
        legacy.SetOpen(new MemoWindowTarget("untrusted-old-guest", true).RestoreKey, null, true);
        legacy.Placement("calendar").Width = 494;
        var oldLayoutContents = JsonSerializer.Serialize(legacy);
        File.WriteAllText(oldLayout, oldLayoutContents);

        Check(packed.Preferences().Habits[account].SequenceEqual(["legacy-habit"]),
            "A preferences-first startup imports the old widget preferences.");
        var imported = unpacked.ReadOrUpdate();
        Check(imported.Placement("calendar").Width == 494 && imported.MemosToRestore(account).SequenceEqual([note]) &&
            !imported.MemosToRestore(null).Any(),
            "The per-identity legacy layout supplies its real geometry, deduplicated account notes and no raw guest-note restore.");
        var guest = new MemoWindowTarget(note.Id, true);
        Parallel.Invoke(
            () => unpacked.ReadOrUpdate(layout =>
            {
                layout.ChangeMemo(account, note.Id, MemoWindowChange.Close);
                layout.ChangeMemo(null, guest.Id, MemoWindowChange.OpenNew);
                layout.Placement("calendar").Height = 480;
            }),
            () => packed.ReadOrUpdate(layout => layout.Placement("calendar").Width = 623),
            () => packed.Preferences(model => model.Habits["new-owner"] = ["new-habit"]));
        unpacked.ReadOrUpdate(layout => layout.ChangeMemo(account, note.Id, MemoWindowChange.ConfirmAccountCopy));
        File.WriteAllText(oldChoices, """{"Width":999}""");
        var reopened = new WidgetLayoutStore(path, null);
        var layout = reopened.ReadOrUpdate();
        Check(layout.Placement("calendar") is { Width: 494, Height: 480 } &&
            layout.MemosToRestore(null).SequenceEqual([guest]) && !layout.MemosToRestore(account).Any() &&
            packed.ReadOrUpdate().Placement("calendar").Width == 623 &&
            reopened.Preferences() is { Width: 381 } preferences && preferences.Habits["new-owner"].Single() == "new-habit" &&
            File.ReadAllText(oldLayout) == oldLayoutContents,
            "New preference and identity writers merge atomically and ignore older writes after migration; a late acknowledgement never reopens a closed note.");

        var state = Path.Combine(path, "widget-state.json");
        using (var stored = JsonDocument.Parse(File.ReadAllText(state)))
        {
            var root = stored.RootElement;
            Check(root.GetProperty("Version").GetInt32() == 1 && root.GetProperty("Preferences").GetProperty("Width").GetDouble() == 381 &&
                root.GetProperty("Layouts").EnumerateObject().Select(item => item.Name).ToHashSet().SetEquals(["unpackaged", packagedId]),
                "The persisted versioned document contains shared preferences and separately keyed layouts.");
        }
        const string unsupported = """{"Version":12,"Preferences":{},"Layouts":{}}""";
        File.WriteAllText(state, unsupported);
        var invoked = false;
        Expect<InvalidDataException>(() => reopened.ReadOrUpdate(_ => invoked = true));
        Expect<InvalidDataException>(() => reopened.Preferences(_ => invoked = true));
        Check(!invoked && File.ReadAllText(state) == unsupported, "An unsupported document version must be preserved without applying edits.");
    }

    private static void CheckTrust(string path)
    {
        const string first = "trust-owner-a", second = "trust-owner-b";
        var firstPc = Guid.NewGuid();
        var secondPc = Guid.NewGuid();
        var firstId = firstPc.ToString("N");
        var secondId = secondPc.ToString("N");
        var store = new WidgetLayoutStore(path, null);
        store.Preferences(model =>
        {
            model.PcDevices[first] = new() { Id = firstPc, Share = true, TrustedViews = ["ai-panel", "dock-controls", "mira-controls", "explorer"] };
            model.PcDevices[second] = new() { Id = secondPc, Share = true, TrustedViews = ["dock-controls"] };
        });
        string? active = first;
        PcDeviceLink Change(string account, Action<PcDeviceLink> adjust) =>
            store.Preferences(model => adjust(model.PcDevices[account])).PcDevices[account];
        using var hub = new PcWidgetHub(() => active, (_, _, _, _) => throw new InvalidOperationException("Trust checks cannot send snapshots."),
            () => store.Preferences().PcDevices, Change, _ => throw new InvalidOperationException("Trust checks cannot open any panel."), default);

        Check(hub.IsTrustedView(first, firstId, "ai-panel") && hub.IsTrustedView(first, firstId, "dock-controls") &&
            !hub.IsTrustedView(first, null, "ai-panel") && !hub.IsTrustedView(first, secondId, "ai-panel") &&
            !hub.IsTrustedView(second, secondId, "dock-controls"),
            "A stored grant is only effective for the exact currently selected and sharing account/device.");
        Check(new[] { "mira-controls", "explorer", "task-manager", "ai-panel/extra", "Ai-panel", "dock-item/drive" }
            .All(action => !PcWidgetHub.CanTrustView(action) && !hub.IsTrustedView(first, firstId, action)),
            "Even a stored string cannot bypass confirmation for executable, hardware or unregistered actions.");
        active = second;
        Check(hub.IsTrustedView(second, secondId, "dock-controls") && !hub.IsTrustedView(second, firstId, "dock-controls") &&
            !hub.IsTrustedView(first, firstId, "ai-panel") && !hub.IsTrustedView(second, secondId, "ai-panel"),
            "Switching accounts does not transfer a device or a separate panel grant.");
        active = first;
        Change(first, link => link.TrustedViews.Remove("ai-panel"));
        Check(!hub.IsTrustedView(first, firstId, "ai-panel") && hub.IsTrustedView(first, firstId, "dock-controls") &&
            !new WidgetLayoutStore(path, null).Preferences().PcDevices[first].TrustedViews.Contains("ai-panel"),
            "Revocation is persisted immediately and leaves unrelated approvals intact.");
        Change(first, link => link.Share = false);
        Check(!hub.IsTrustedView(first, firstId, "dock-controls"), "A disconnected sharing grant is ineffective.");
        Change(first, link => { link.Share = true; link.Removing = true; });
        Check(!hub.IsTrustedView(first, firstId, "dock-controls"), "A device pending removal may not use a remembered grant.");
        active = null;
        Check(!hub.IsTrustedView(second, secondId, "dock-controls"), "Guests may not inherit another owner's grant.");
    }

    private static void CheckWeather(string path)
    {
        var city = NativeWeatherForecast.Cities[0];
        var now = At("2024-02-29T02:25:00Z");
        var uri = NativeWeatherForecast.RequestUri(city, now);
        Check(NativeWeatherForecast.Cities.Select(value => value.Station).Distinct().Count() == 9 &&
            uri.Host == "api.brightsky.dev" && uri.Query.Contains("wmo_station_id=47108") && uri.Query.Contains("date=2024-02-29") &&
            uri.Query.Contains("last_date=2024-03-06T23%3A00%3A00%2B09%3A00") && uri.Query.Contains("tz=Asia%2FSeoul"),
            "The request selects one of nine stations and exactly seven KST dates across leap day.");
        using var payload = JsonDocument.Parse("""
            {"sources":[{"id":8,"wmo_station_id":"47108","observation_type":"forecast"},
                        {"id":9,"wmo_station_id":"47108","observation_type":"observation"},
                        {"id":10,"wmo_station_id":"47182","observation_type":"forecast"}],
             "weather":[
                {"source_id":8,"timestamp":"2024-03-01T01:00:00+09:00","temperature":-4,"icon":"clear-night"},
                {"source_id":8,"timestamp":"2024-02-29T14:00:00+09:00","temperature":18,"icon":"rain","precipitation_probability_6h":70},
                {"source_id":9,"timestamp":"2024-02-29T10:00:00+09:00","temperature":90,"icon":"wind"},
                {"source_id":10,"timestamp":"2024-02-29T11:00:00+09:00","temperature":91,"icon":"wind"},
                {"source_id":8,"timestamp":"2024-02-29T13:00:00+09:00","temperature":15,"icon":"sunbeam","precipitation_probability":-1},
                {"source_id":8,"timestamp":"2024-02-29T11:00:00+09:00","temperature":11,"icon":"cloudy","precipitation_probability":15},
                {"source_id":8,"timestamp":"2024-02-29T12:00:00","temperature":92,"icon":"wind"}
             ]}
            """);
        var reading = NativeWeatherForecast.Parse(payload.RootElement, city, now);
        var outlook = NativeWeatherForecast.Describe(reading, now);
        Check(reading.Hours.Length == 4 && outlook.Current is { Temperature: 11 } &&
            !outlook.Archived && outlook.Days.Length == 7 &&
            outlook.Days[0] is { Icon: "cloudy", High: 18, Low: 11, Rain: 70 } &&
            outlook.Days[1] is { Icon: "clear-night", High: -4, Low: -4, Rain: null } &&
            NativeWeatherForecast.Symbol(outlook.Days[0].Icon).Artwork == "overcast",
            "Only selected forecast rows with explicit offsets contribute to the current hour, noon artwork and daily extrema.");
        var archived = NativeWeatherForecast.Describe(reading, now.AddDays(12));
        Check(archived.Archived && archived.Days[0].Date == new DateOnly(2024, 2, 29) &&
            NativeWeatherForecast.IsFresh(reading, now.AddMinutes(59)) && !NativeWeatherForecast.IsFresh(reading, now.AddHours(1)) &&
            !NativeWeatherForecast.IsFresh(reading with { FetchedAt = At("2024-02-29T14:55:00Z") }, At("2024-02-29T15:05:00Z")),
            "Cached weather is stale at the KST day change or after an hour; an archived week keeps its original dates.");
        Expect<JsonException>(() => NativeWeatherForecast.Parse(payload.RootElement, city, now.AddDays(12)));

        var source = new NativeWeatherForecast(path);
        Check(source.SaveCity(null, NativeWeatherForecast.Cities[1]) && source.SaveCity("weather-owner", NativeWeatherForecast.Cities[8]),
            "Persist fixture city choices.");
        var reopened = new NativeWeatherForecast(path);
        Check(reopened.ReadCity(null).Name == "부산" && reopened.ReadCity("weather-owner").Name == "제주" &&
            reopened.ReadCity("another-owner").Name == "서울", "Persisted city choices are isolated to their guest/account owners.");
        var cache = Path.Combine(path, "weather-native-v1", "weather-" + city.Station + ".json");
        File.WriteAllText(cache, JsonSerializer.Serialize(reading));
        Check(reopened.ReadCache(city, now) is { Hours.Length: 4 } saved && saved.FetchedAt == now &&
            reopened.ReadCache(city, now.AddDays(-1)) == null,
            "The saved cache retains its last actual timestamp and rejects a future timestamp.");
        File.WriteAllText(cache, JsonSerializer.Serialize(reading with { Station = "47182" }));
        Check(reopened.ReadCache(city, now) == null, "A cache from another station cannot appear here.");
        File.WriteAllText(cache, """{"incomplete":""");
        Check(reopened.ReadCache(city, now) == null, "A truncated cache does not prevent local startup.");
    }

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    private static void Expect<T>(Action work) where T : Exception
    {
        try { work(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    private sealed class FixtureDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("propig-widget-local-first-");
        internal string Child(string name) => Directory.CreateDirectory(Path.Combine(root.FullName, name)).FullName;
        public void Dispose() => root.Delete(recursive: true);
    }
}
