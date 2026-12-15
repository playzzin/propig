using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    private GeuttunTimeKeys? timeKeys;
    internal GeuttunTimeKeys TimeKeys=>timeKeys??=new(FilePath);

    // Synchronous callers use the local command path. The interactive XL uses observed launches.
    internal string Run(string pageId, int slot, Func<bool> current, Action<string> openWidget) =>
        Run(pageId, slot, current, openWidget, displayed?.Pages.FirstOrDefault(p => p.Id == pageId)?.Keys.GetValueOrDefault(slot));

    internal string Run(string pageId, int slot, Func<bool> current, Action<string> openWidget, GeuttunDeckKey? expectedKey)
    {
        var status = Dispatch(pageId, slot, current, openWidget, expectedKey, null, 0).GetAwaiter().GetResult();
        return status == "✓" ? "" : status[2..];
    }

    internal Task<string> RunAsync(string pageId, int slot, Func<bool> current, Action<string> openWidget,
        GeuttunDeckKey? expectedKey, GeuttunDeckLauncher launcher, nint hostMonitor,
        GeuttunDeckStep? step = null, bool followActivePage = false) =>
        Dispatch(pageId, slot, current, openWidget, expectedKey, launcher, hostMonitor, step, followActivePage);

    internal bool SourceKeyMatches(GeuttunDeckState state, string profile, string pageId, int slot, GeuttunDeckKey key) =>
        ActiveProfile(state) == profile && slot >= 0 && slot < GeuttunDeckGrid.For(state).Capacity &&
        state.Pages.FirstOrDefault(page => page.Id == pageId)?.Keys.GetValueOrDefault(slot) == key;

    internal Func<bool> WatchSourceKey(string profile, string pageId, int slot, GeuttunDeckKey key, Func<bool> current) =>
        WatchState(current, state => SourceKeyMatches(state, profile, pageId, slot, key));

    private Func<bool> WatchState(Func<bool> current, Func<GeuttunDeckState, bool> matches)
    {
        // The launch observer checks frequently. Read the layout again only when the file identity changes.
        WindowsLaunchTarget.FileIdentity? verified = null;
        return () =>
        {
            if (!current()) return false;
            var identity = WindowsLaunchTarget.ReadFileIdentity(FilePath);
            if (identity != null && identity == verified) return true;
            if (!matches(Load())) return false;
            verified = identity != null && identity == WindowsLaunchTarget.ReadFileIdentity(FilePath) ? identity : null;
            return true;
        };
    }

    private async Task<string> Dispatch(string pageId, int slot, Func<bool> current, Action<string> openWidget,
        GeuttunDeckKey? sourceKey, GeuttunDeckLauncher? launcher, nint hostMonitor,
        GeuttunDeckStep? step = null, bool followActivePage = false)
    {
        if (sourceKey == null || slot < 0 || slot >= Capacity || !current()) return "! " + Changed;
        var key = step == null ? sourceKey : sourceKey.As(step);
        var profile = displayed == null ? OriginalProfile : ActiveProfile(displayed);
        var monitor = displayed?.SelectedMonitorId;
        bool Matches(GeuttunDeckState state) => (followActivePage || state.ActivePageId == pageId) &&
            state.SelectedMonitorId == monitor && SourceKeyMatches(state, profile, pageId, slot, sourceKey);
        var guard = WatchState(current, Matches);
        bool Current() => guard();
        try
        {
            if (GeuttunDeckKeyLogic.TargetHint(key.Action, key.Target) is { } hint) return "! " + hint;
            if (key.Action == GeuttunDeckActions.Profile)
            {
                if (displayed == null || Profiles(displayed).FirstOrDefault(p => p.Id == key.Target) is not { Id: not null } target)
                    return "! 연결한 프로필이 없습니다. 키를 편집해 다시 선택해 주세요.";
                if (target.Id == profile) return $"✓ 이미 ‘{target.Name}’ 프로필입니다.";
                displayed = Load(state =>
                {
                    if (!current() || !Matches(state)) throw new InvalidOperationException(Changed);
                    Activate(state, ProfileIndex(state, target.Id));
                }, snapshotWhileEditing: false);
                return $"✓ ‘{target.Name}’ 프로필로 바꿨습니다.";
            }
            if (GeuttunDeckActions.Find(key.Action)?.TurnsPage == true)
            {
                displayed = Load(state =>
                {
                    if (!current() || !Matches(state)) throw new InvalidOperationException(Changed);
                    if (key.Action is "page" or "group")
                    {
                        state.ActivePageId = Page(state, key.Target).Id;
                        return;
                    }
                    state.ActivePageId = CyclePage(state, state.ActivePageId, key.Action == "next-page" ? 1 : -1);
                }, snapshotWhileEditing: false);
                return "✓ " + Page(displayed, displayed.ActivePageId).Name;
            }
            if (!Current()) return "! " + Changed;
            switch (key.Action)
            {
                case "timer" or "stopwatch":
                    return TimeKeys.Toggle(profile,pageId,slot,key,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                case GeuttunDeckActions.LauncherGroup:
                    if (launcher == null) return "! 실행 그룹은 열린 그뚠뎃 창에서 실행하세요.";
                    var result = await LinkedLauncher.RunLinkAsync(key.Target,Current);
                    return (result.Canceled || result.Failed > 0 ? "! " : "✓ ") + result.Message;
                case "none": return "! 이 키의 동작을 지정해 주세요. F2로 편집할 수 있습니다.";
                case "app" when QuickLauncherEntry.IsBundledKey(key.Target):
                    if (launcher != null && OpenWidgetOnMonitor != null)
                        return OpenWidgetOnMonitor(WidgetEntry.QuickLauncher.Id, monitor, hostMonitor);
                    openWidget(WidgetEntry.QuickLauncher.Id);
                    return "✓";
                case "widget":
                    if (!catalog.Includes(WidgetEntry.ById(key.Target))) return "! Windows에서 지원이 종료된 위젯입니다.";
                    if (WidgetEntry.ById(key.Target)?.CanOpen(account) != true) return "! 이 위젯을 열려면 그뚠뎃에 로그인해 주세요.";
                    if (launcher != null && OpenWidgetOnMonitor != null) return OpenWidgetOnMonitor(key.Target, monitor, hostMonitor);
                    openWidget(key.Target);
                    return launcher == null ? "✓" : "✓ 위젯을 열었습니다.";
                case "layouts" when OpenSavedLayouts != null:
                    OpenSavedLayouts();
                    return "✓ 저장한 위젯 배치를 열었습니다.";
                case "hotkey" when GeuttunDeckHotkey.Named(key.Target) is {} shortcut && SendHotkey != null:
                    return SendHotkey(shortcut, Current);
                case "audio" when ToggleAudio != null:
                    return ToggleAudio(key.Target, Current);
                case GeuttunDeckActions.Media when ControlMedia != null:
                    return ControlMedia(key.Target, Current);
                case "app" or "web" or "folder" or "file" or "reveal":
                    if (launcher != null) return await launcher.RunAsync(key, monitor, hostMonitor, Current);
                    if (key.Action is "file" or "reveal") return "! 파일 키는 열린 그뚠뎃 창에서 실행해 주세요.";
                    var note = GeuttunDeckTargets.Launch(key.Action, key.Target, Current);
                    return (note == "Windows에 요청했습니다." ? "✓ " : "! ") + note;
                default: return "! 이 창에서 사용할 수 없는 동작입니다.";
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return "! " + (error is InvalidOperationException { Message: Changed } ? Changed : "저장된 키를 읽거나 실행할 수 없습니다.");
        }
    }
}
