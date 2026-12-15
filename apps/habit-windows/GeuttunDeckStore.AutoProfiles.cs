using System.IO;

namespace ProPig.Habits;

// Per-app profiles: the user lists programs for a profile, and while one of them is in front the XL
// shows that profile. One program belongs to at most one profile. Settings change no layout history.
internal sealed partial class GeuttunDeckStore
{
    internal const int MaxProfileApps = 16;

    // Dispatch only profile metadata, never artwork, page payloads or launch targets.
    internal static event Action<string, GeuttunDeckState, bool, bool>? RoutingChanged;
    internal static GeuttunDeckState RoutingOnly(GeuttunDeckState source) => source with
    {
        Pages = [], ExtraFields = null,
        Profiles = source.Profiles?.Select(p => p with { Pages = null }).ToList()
    };

    private readonly Lazy<bool> legacyPause;
    private bool ReadLegacyPause()
    {
        try { return File.Exists(LinkedLauncher.FilePath) && LinkedLauncher.Read().AppSwitchPaused; }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
        { return false; } // A broken launcher file must not prevent opening the XL.
    }

    internal GeuttunDeckState SetAutoProfilesLocked(bool value) => displayed = Load(
        state => state.AutoProfilesLocked = value, snapshotWhileEditing: false, notifyRouting: true);

    internal GeuttunDeckState SetLauncherProfile(string id, string? partner)
    {
        if (partner != null && !LinkedLauncher.Read().Profiles.Any(p => p.Id == partner))
            throw new InvalidOperationException("런처 프로필이 변경되었습니다. 다시 선택해 주세요.");
        return displayed = Load(state =>
        {
            if (id != ActiveProfile(state)) throw new InvalidOperationException(MissingProfile);
            PrepareProfiles(state);
            var index = ProfileIndex(state, id);
            state.Profiles![index] = state.Profiles[index] with { LauncherProfileId = partner };
        }, snapshotWhileEditing: false, notifyRouting: true);
    }

    // "C:\...\Code.exe" or "Code.exe" -> "code.exe"; null when it is not a program file name.
    internal static string? AppName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 2048) return null;
        var name = Path.GetFileName(path.Trim()).ToLowerInvariant();
        return name.Length is > 4 and <= 128 && name[0] != '.' && name.EndsWith(".exe", StringComparison.Ordinal) &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Any(char.IsControl) ? name : null;
    }

    internal IReadOnlyList<string> ProfileApps(GeuttunDeckState state, string profileId) =>
        state.Profiles?.FirstOrDefault(profile => profile.Id == profileId)?.Apps ?? [];

    // The profile that owns this program, if switching by app is not paused.
    internal string? ProfileForApp(GeuttunDeckState state, string? app)
    {
        if (state.SwitchingBlocked || AppName(app) is not { } name) return null;
        return state.Profiles?.FirstOrDefault(profile => profile.Apps?.Contains(name) == true)?.Id;
    }

    internal bool HasProfileApps(GeuttunDeckState state) => state.Profiles?.Any(profile => profile.Apps is { Length: > 0 }) == true;

    internal GeuttunDeckState SetProfileApps(string profileId, IReadOnlyList<string> apps)
    {
        var names = apps.Select(app => AppName(app) ?? throw new ArgumentException("실행 파일(.exe)을 선택해 주세요.")).Distinct().ToArray();
        if (names.Length > MaxProfileApps) throw new ArgumentException($"한 프로필에 앱은 {MaxProfileApps}개까지 연결할 수 있습니다.");
        return displayed = Load(state =>
        {
            PrepareProfiles(state);
            var profiles = state.Profiles!;
            var index = ProfileIndex(state, profileId);
            foreach (var other in profiles.Where(profile => profile.Id != profileId))
                if (other.Apps?.FirstOrDefault(names.Contains) is { } taken)
                    throw new InvalidOperationException($"{taken}은(는) ‘{other.Name}’ 프로필에 이미 연결되어 있습니다.");
            profiles[index] = profiles[index] with { Apps = names.Length == 0 ? null : names };
        }, snapshotWhileEditing: false, notifyRouting: true);
    }

    internal GeuttunDeckState SetAutoProfilesPaused(bool paused)
    {
        var legacy = legacyPause.Value;
        var write = false;
        return displayed = Load(state =>
        {
            write = (state.AutoProfilesPaused ?? legacy) != paused;
            if (write) state.AutoProfilesPaused = paused ? true : legacy ? false : null;
        }, () => write, snapshotWhileEditing: false, notifyRouting: true);
    }

    private static void ValidateProfileApps(GeuttunDeckState state)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in state.Profiles ?? [])
        {
            if (profile.LauncherProfileId is { } link && link != QuickLauncherStore.DefaultProfileId &&
                !Guid.TryParseExact(link, "N", out _)) throw InvalidProfiles();
            if (profile.Apps == null) continue;
            if (profile.Apps.Length is 0 or > MaxProfileApps ||
                profile.Apps.Any(app => app == null || AppName(app) != app || !seen.Add(app)))
                throw InvalidProfiles();
        }
    }
}
