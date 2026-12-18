using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProPig.Habits;

internal sealed class WindowsAccountCleanup(string root)
{
    private static readonly string[] BrowserFolders = ["MarketWebView", "MemoWebView", "TodoWebView", "MenuWebView"];

    private IEnumerable<string> Files(string uid, bool whole)
    {
        var profile = PublicWidgetView.AccountProfileName(uid);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uid)));
        yield return Path.Combine(root, "account-memos", profile + ".json");
        yield return MemoCategoryNames.PathFor(root, uid);
        yield return new TodoStore(root, uid).FilePath;
        yield return Path.Combine(root, "HabitRecords", profile + ".json");
        yield return Path.Combine(root, "weather-native-v1", "city-account-" + hash + ".json");
        yield return Path.Combine(root, "bucket-native-v1", profile + ".json");
        yield return Path.Combine(root, "market-native-v1", profile + ".json");
        yield return GeuttunDeckStore.PathFor(root, uid, GeuttunDeckKind.XL);
        yield return QuickLauncherStore.PathFor(root, uid);
        yield return QuickLauncherStore.AppearancePathFor(root, uid);
        // Retired N4 key data is removed only as part of this account’s authorized cleanup.
        yield return Path.Combine(root, "GeuttunDecks", profile, "n4.json");
        if (!whole) yield break;
        yield return Path.Combine(root, "mirabox-" + profile + ".json");
        yield return Path.Combine(root, "mirabox-n4-" + profile + ".json");
    }

    private string LauncherSnapshots(string uid) => GeuttunDeckSnapshots.FolderFor(QuickLauncherStore.PathFor(root,uid));
    private string DeckSnapshots(string uid) => GeuttunDeckSnapshots.FolderFor(GeuttunDeckStore.PathFor(root, uid, GeuttunDeckKind.XL));

    private string RetainedRegistration(string uid) =>
        Path.Combine(root, "account-retained", PublicWidgetView.AccountProfileName(uid) + ".json");

    private IEnumerable<string> Profiles(string uid)
    {
        var profile = PublicWidgetView.AccountProfileName(uid);
        yield return GeuttunShelfStore.FolderFor(GeuttunDeckStore.PathFor(root, uid, GeuttunDeckKind.XL));
        foreach (var folder in BrowserFolders)
        {
            foreach (var (parent, prefix) in new[] { ("WidgetBrowser", "WV2Profile_" + folder + "-"), (folder, "WV2Profile_") })
            {
                var browser = Path.Combine(root, parent, "EBWebView");
                yield return Path.Combine(browser, prefix + profile);
                var retiredPrefix = prefix + profile + "-reset-";
                if (!Directory.Exists(browser)) continue;
                if (!IsOwnedPath(browser)) continue;
                foreach (var path in Directory.EnumerateDirectories(browser, retiredPrefix + "*"))
                    if (Path.GetFileName(path) is { } name && name.StartsWith(retiredPrefix, StringComparison.Ordinal) &&
                        long.TryParse(name.AsSpan(retiredPrefix.Length), System.Globalization.NumberStyles.AllowHexSpecifier,
                            System.Globalization.CultureInfo.InvariantCulture, out _)) yield return path;
            }
        }
    }

    private IEnumerable<string> Settings()
    {
        yield return Path.Combine(root, "widget-state.json");
        yield return Path.Combine(root, "widget.json");
        foreach (var directory in new[] { "WidgetLayouts", "WidgetPresets" })
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path)) continue;
            CheckOwnedPath(path);
            foreach (var file in Directory.EnumerateFiles(path, "*.json")) yield return file;
        }
    }

    private IEnumerable<string> LegacyProfiles() =>
        from folder in new[] { "MemoWebView", "TodoWebView" }
        from name in new[] { "Default", "WV2Profile_Default" }
        let path = Path.Combine(root, folder, "EBWebView", name)
        where IsOwnedPath(Path.GetDirectoryName(path)!) && Directory.Exists(path)
        select path;

    private static IEnumerable<(JsonObject Records, string Key)> Records(JsonObject document, string uid)
    {
        var profile = PublicWidgetView.AccountProfileName(uid);
        var sections = new List<JsonObject> { document };
        if (document["Preferences"] is JsonObject preferences) sections.Add(preferences);
        if (document["Layouts"] is JsonObject layouts) sections.AddRange(layouts.Select(pair => pair.Value).OfType<JsonObject>());
        foreach (var section in sections)
        {
            foreach (var name in new[] { "PcDevices", "Habits", "OpenWidgets" })
                if (section[name] is JsonObject rows) yield return (rows, uid);
            foreach (var name in new[] { "OpenMemos", "RemotePlacements", "RemoteControls", "Profiles" })
                if (section[name] is JsonObject rows) yield return (rows, profile);
            if (section["SavedLayouts"] is JsonObject saved)
            {
                // The earlier layout file embedded the same profile map as the sidecar.
                yield return (saved, profile);
                if (saved["Profiles"] is JsonObject nested) yield return (nested, profile);
            }
            if (section["Pending"] is JsonObject pending && WindowsControlRest.GetText(pending["Profile"]) == profile)
                yield return (section, "Pending");
        }
    }

    internal bool HasCopies(string uid) =>
        Files(uid, whole: false).Any(path => !IsOwnedPath(path) || File.Exists(path) || File.Exists(path + ".tmp")) ||
        Profiles(uid).Any(Directory.Exists) || LegacyProfiles().Any() || Directory.Exists(DeckSnapshots(uid)) ||
        Directory.Exists(LauncherSnapshots(uid)) ||
        Settings().Any(path =>
        {
            var file = new WidgetSettingsFile<JsonObject>(path);
            return !IsOwnedPath(path) || file.Exists &&
                Records(file.ReadOrUpdate(() => new()), uid).Any(row => row.Records.ContainsKey(row.Key));
        });

    internal (string[] Failed, bool LegacyRetained) Run(LocalCleanup job, bool anotherKnownOwner)
    {
        var failed = new List<string>();
        var legacyRetained = false;
        void Try(string label, Action action)
        {
            try { action(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { failed.Add(label); }
        }

        if (job.Keep)
        {
            if (job.ResetAt is not { } reset) return ([], false);
            var memo = new AccountMemoStore(root, job.Uid);
            var todo = new TodoStore(root, job.Uid);
            var habit = new HabitLedger(root, job.Uid);
            var weather = new NativeWeatherForecast(root);
            void Retire(string path, Action retire) => Try(Relative(path), () =>
            {
                CheckOwnedPath(path);
                CheckOwnedPath(path + ".tmp");
                retire();
            });
            Retire(memo.FilePath, () => memo.RetireBefore(reset, includeCopies: true));
            Retire(todo.FilePath, () => todo.RetireBefore(reset, includeCopies: true));
            Retire(habit.FilePath, () => habit.RetireBefore(reset, includeCopies: true));
            Retire(weather.SettingsPath(job.Uid), () => weather.RetireBefore(job.Uid, reset));
            return (failed.ToArray(), false);
        }

        foreach (var path in Files(job.Uid, job.WholeAccount))
            Try(Relative(path), () =>
            {
                CheckOwnedPath(path);
                CheckOwnedPath(path + ".tmp");
                try { File.Delete(path); File.Delete(path + ".tmp"); }
                catch (DirectoryNotFoundException) { }
            });
        Try("이전 PC 등록", () =>
        {
            var archive = RetainedRegistration(job.Uid);
            CheckOwnedPath(archive);
            CheckOwnedPath(archive + ".tmp");
            if (!Directory.Exists(Path.GetDirectoryName(archive))) return;
            File.Delete(archive);
            File.Delete(archive + ".tmp");
        });
        Try("위젯 설정", () =>
        {
            foreach (var path in Settings())
                Try(Relative(path), () =>
                {
                    CheckOwnedPath(path);
                    var file = new WidgetSettingsFile<JsonObject>(path);
                    if (!file.Exists) return;
                    var changed = false;
                    file.ReadOrUpdate(() => new(), document =>
                    {
                        foreach (var (records, key) in Records(document, job.Uid).ToArray()) changed |= records.Remove(key);
                    }, shouldWrite: () => changed);
                });
        });
        foreach (var path in Profiles(job.Uid)) Try(Relative(path), () => DeleteProfile(path));
        // Automatic XL layout snapshots belong to the account's key data.
        Try(Relative(DeckSnapshots(job.Uid)), () => DeleteProfile(DeckSnapshots(job.Uid)));
        Try(Relative(LauncherSnapshots(job.Uid)), () =>
        {
            DeleteProfile(LauncherSnapshots(job.Uid));
            GeuttunDeckSnapshots.Forget(QuickLauncherStore.PathFor(root,job.Uid));
            QuickLauncherStore.ForgetApprovals(QuickLauncherStore.PathFor(root,job.Uid));
        });

        foreach (var path in LegacyProfiles())
        {
            if (anotherKnownOwner || OtherLocalOwner(job.Uid)) legacyRetained = true;
            else Try(Relative(path), () => DeleteProfile(path));
        }
        return (failed.ToArray(), legacyRetained);
    }

    internal void RetireRegistration(string uid, DateTimeOffset reset)
    {
        var path = Path.Combine(root, "widget-state.json");
        CheckOwnedPath(path);
        var state = new WidgetSettingsFile<JsonObject>(path);
        if (!state.Exists) return;
        var currentProfile = PublicWidgetView.AccountProfileName(uid);
        var archive = new WidgetSettingsFile<Dictionary<DateTimeOffset, JsonObject>>(RetainedRegistration(uid));
        CheckOwnedPath(RetainedRegistration(uid));
        var changed = false;
        state.ReadOrUpdate(() => new(), document =>
        {
            var preferences = document["Preferences"] as JsonObject;
            var devices = preferences?["PcDevices"] as JsonObject;
            var saved = new JsonObject { ["PcDevice"] = devices?[uid]?.DeepClone() };
            var removals = new List<(JsonObject Map, string Key)>();
            if (devices != null) removals.Add((devices, uid));
            if (document["Layouts"] is JsonObject layouts)
            {
                var localLayouts = new JsonObject();
                foreach (var (name, value) in layouts)
                {
                    if (value is not JsonObject layout) continue;
                    var local = new JsonObject();
                    foreach (var group in new[] { "OpenWidgets", "OpenMemos", "RemotePlacements", "RemoteControls" })
                    {
                        var key = group == "OpenWidgets" ? uid : currentProfile;
                        if (layout[group] is not JsonObject map || !map.ContainsKey(key)) continue;
                        local[group] = map[key]?.DeepClone();
                        removals.Add((map, key));
                    }
                    localLayouts[name] = local;
                }
                saved["Layouts"] = localLayouts;
            }
            archive.ReadOrUpdate(() => new(), copies => copies.TryAdd(reset, saved));
            foreach (var (map, key) in removals) changed |= map.Remove(key);
        }, shouldWrite: () => changed);
    }

    private bool OtherLocalOwner(string uid)
    {
        var files = Files(uid, whole: true).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var profiles = Profiles(uid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(Path.Combine(root, "guest-memos.json"))) return true;
        var decks = Path.Combine(root, "GeuttunDecks");
        if (!IsOwnedPath(decks)) return true;
        if (Directory.Exists(decks))
            foreach (var profile in Directory.EnumerateDirectories(decks))
                if (Path.GetFileName(profile) != PublicWidgetView.AccountProfileName(uid) &&
                    (!IsOwnedPath(profile) || Directory.EnumerateFileSystemEntries(profile).Any())) return true;
        foreach (var dir in new[] { "account-memos", "memo-categories", "NativeTodo", "HabitRecords", "bucket-native-v1", "market-native-v1" })
        {
            var path = Path.Combine(root, dir);
            if (!IsOwnedPath(path)) return true;
            if (Directory.Exists(path) && Directory.EnumerateFiles(path, "*.json").Any(file => !files.Contains(file))) return true;
        }
        foreach (var folder in BrowserFolders.Append("WidgetBrowser"))
        {
            var browser = Path.Combine(root, folder, "EBWebView");
            if (!IsOwnedPath(browser)) return true;
            if (Directory.Exists(browser) && Directory.EnumerateDirectories(browser, "WV2Profile_*")
                .Any(path => !profiles.Contains(path) && Path.GetFileName(path) != "WV2Profile_Default")) return true;
        }
        foreach (var path in Settings())
        {
            var file = new WidgetSettingsFile<JsonObject>(path);
            if (!IsOwnedPath(path)) return true;
            if (!file.Exists) continue;
            var document = file.ReadOrUpdate(() => new());
            var own = Records(document, uid).ToArray();
            if (own.Any(row => row.Records.Any(pair => pair.Key != row.Key)) ||
                document["Preferences"] is JsonObject preferences && preferences["GuestWidgets"] is JsonArray { Count: > 0 } ||
                document["Layouts"] is JsonObject layouts && layouts.Any(pair =>
                    pair.Value is JsonObject layout && layout["GuestWidgets"] is JsonArray { Count: > 0 }))
                return true;
        }
        return false;
    }

    private string Relative(string path) => Path.GetRelativePath(root, path);

    private void DeleteProfile(string path)
    {
        CheckOwnedPath(path);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    private void CheckOwnedPath(string path)
    {
        if (!IsOwnedPath(path)) throw new IOException("The account data path leaves or redirects below the application data directory.");
    }

    private bool IsOwnedPath(string path)
    {
        var boundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var current = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(boundary, current);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return false;
        // A relocated Windows user profile or AppData directory is the supported root. Do not follow
        // redirects below it, where a purported account copy could point at shared or unrelated data.
        while (!string.Equals(current, boundary, StringComparison.OrdinalIgnoreCase))
        {
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false; }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
            current = Path.GetDirectoryName(current)!;
        }
        return true;
    }
}
