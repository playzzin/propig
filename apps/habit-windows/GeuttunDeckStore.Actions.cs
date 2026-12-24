using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    private GeuttunTimeKeys? timeKeys;
    private GeuttunDeckSkydive? skydive;
    internal Func<bool>? SkydiveEscape { get; init; }
    // The checks put a simulated official app behind these two.
    internal Func<GeuttunDeckKey, bool> OfficialSkydive { get; init; } = GeuttunDeckSkydive.Official;
    internal Func<LaunchObservation, Func<bool>, Task<string>>? PressSkydive { get; init; }
    internal GeuttunTimeKeys TimeKeys=>timeKeys??=new(FilePath);

    // Optional local rehearsal host. Navigation and time keys are real, but
    // external actions (including steps and linked groups) never reach Windows.
    internal Func<GeuttunDeckKey, string>? PreviewExternal { get; init; }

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
        GeuttunDeckStep? step = null, bool followActivePage = false, LaunchObservation? observation = null) =>
        Dispatch(pageId, slot, current, openWidget, expectedKey, launcher, hostMonitor, step, followActivePage, observation);

    // A tap already validates the file under its mutex before dispatch. Reuse that
    // exact read only for this tap's feedback, never across taps or across a write.
    internal sealed class LaunchObservation
    {
        internal bool Reuse;
        internal SkydiveWindow? SkydiveAtPress;
        internal bool SkydiveMayStart = true; // see GeuttunDeckSkydive.Press
        internal SkydiveWindow? SkydiveResult;
        internal (WindowsLaunchTarget.FileIdentity Identity, GeuttunDeckState State)? Verified;
    }

    internal GeuttunDeckState ReadAfterLaunch(LaunchObservation observation) =>
        observation.Verified is { } read && read.Identity.Changed != 0 &&
        WindowsLaunchTarget.ReadFileIdentity(FilePath) == read.Identity ? displayed = read.State : Read();

    internal bool SourceKeyMatches(GeuttunDeckState state, string profile, string pageId, int slot, GeuttunDeckKey key) =>
        ActiveProfile(state) == profile && slot >= 0 && slot < GeuttunDeckGrid.For(state).Capacity &&
        state.Pages.FirstOrDefault(page => page.Id == pageId)?.Keys.GetValueOrDefault(slot) == key;

    internal Func<bool> WatchSourceKey(string profile, string pageId, int slot, GeuttunDeckKey key, Func<bool> current) =>
        WatchState(current, state => SourceKeyMatches(state, profile, pageId, slot, key));

    private Func<bool> WatchState(Func<bool> current, Func<GeuttunDeckState, bool> matches, LaunchObservation? observation = null)
    {
        // The launch observer checks frequently. Read the layout again only when the file identity changes.
        WindowsLaunchTarget.FileIdentity? verified = null;
        return () =>
        {
            if (!current()) return false;
            if (verified is { Changed: not 0 } previous && WindowsLaunchTarget.ReadFileIdentity(FilePath) == previous)
                return true;
            // Bind the guard to the same file handle as the JSON read. A separate
            // pre-read stat could describe a different file after a replacement.
            WindowsLaunchTarget.FileIdentity? source = null;
            var validated = Load(observeSource: reader => source = WindowsLaunchTarget.ReadFileIdentity(reader.SafeFileHandle));
            if (!matches(validated)) return false;
            if (source is { Changed: not 0 } snapshot && WindowsLaunchTarget.ReadFileIdentity(FilePath) != snapshot)
            {
                // Replaced while it was read. A Skydive press asks again; for any other key this ends the launch.
                if (observation?.SkydiveAtPress != null) throw new IOException(Changed);
                return false;
            }
            verified = source;
            if (observation != null) observation.Verified = verified is { } id ? (id, validated) : null;
            return true;
        };
    }

    private async Task<string> Dispatch(string pageId, int slot, Func<bool> current, Action<string> openWidget,
        GeuttunDeckKey? sourceKey, GeuttunDeckLauncher? launcher, nint hostMonitor,
        GeuttunDeckStep? step = null, bool followActivePage = false, LaunchObservation? observation = null)
    {
        if (sourceKey == null || slot < 0 || slot >= Capacity || !current()) return "! " + Changed;
        var key = step == null ? sourceKey : sourceKey.As(step);
        var profile = displayed == null ? OriginalProfile : ActiveProfile(displayed);
        var monitor = displayed?.SelectedMonitorId;
        // The official app chooses its own screen, so choosing another one for the deck does not end a Skydive press.
        bool Matches(GeuttunDeckState state) => (followActivePage || state.ActivePageId == pageId) &&
            (state.SelectedMonitorId == monitor || observation?.SkydiveAtPress != null) &&
            SourceKeyMatches(state, profile, pageId, slot, sourceKey);
        var guard = WatchState(current, Matches, observation);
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
            if (observation?.SkydiveAtPress != null && step == null && launcher != null && PreviewExternal == null)
            {
                // The press checks the key itself before it sends anything. A settings file that is in use
                // right now is no reason to lose it.
                if (!OfficialSkydive(key))
                {
                    if (PressSkydive == null) GeuttunSkydiveLog.Append("deck", "refused shortcut");
                    return "! 공식 Skydive 바로가기를 확인할 수 없어요.";
                }
                return await (PressSkydive ?? RunSkydive)(observation, Current);
            }
            if (!Current()) return "! " + Changed;
            if (PreviewExternal != null && key.Action is not ("timer" or "stopwatch" or "none") &&
                !(key.Action == "widget" && key.Target == WidgetEntry.QuickLauncher.Id) &&
                !(key.Action == "app" && QuickLauncherEntry.IsBundledKey(key.Target)))
                return PreviewExternal(key);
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
                    return step == null && launcher != null && observation != null && OfficialSkydive(key)
                        ? "! Skydive는 키 편집을 마친 뒤 버튼을 직접 눌러 주세요." : SendHotkey(shortcut, Current);
                case "audio" when ToggleAudio != null:
                    return ToggleAudio(key.Target, Current);
                case GeuttunDeckActions.Media when ControlMedia != null:
                    return ControlMedia(key.Target, Current);
                case "app" or "web" or "folder" or "file" or "reveal":
                    if (launcher != null) return await launcher.RunAsync(key, monitor, hostMonitor, Current, observation?.Reuse == true);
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

    private async Task<string> RunSkydive(LaunchObservation observation, Func<bool> current)
    {
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        bool OnDeck(Func<bool> test)
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return false;
            return dispatcher.Invoke(test, System.Windows.Threading.DispatcherPriority.Normal,
                CancellationToken.None, TimeSpan.FromMilliseconds(450));
        }
        bool Valid() => GeuttunSkydiveCommand.Interactive() && OnDeck(current);
        skydive ??= new(WindowsLaunchMonitor.ReadSkydive,
            w => WindowsLaunchMonitor.ActivateSkydive(w, w.State == SkydiveState.Closed, ended: true),
            () => OnDeck(() => SkydiveEscape?.Invoke() == true))
        {
            MicIdle = WindowsLaunchMonitor.SkydiveIdle,
            SessionLeft = WindowsLaunchMonitor.SessionWindows,
            MicLeft = WindowsLaunchMonitor.SkydiveMicLeft,
            Answers = WindowsLaunchMonitor.SkydiveAnswers,
            Pointed = WindowsLaunchMonitor.SkydivePointed,
            Memory = GeuttunSkydiveMemory.Shared,
            Report = line => GeuttunSkydiveLog.Append("deck", line)
        };
        var shown = observation.SkydiveAtPress!.Value;
        var answer = await GeuttunSkydiveCommand.FromDeck(() => skydive.Press(shown, Valid, GeuttunSkydiveCommand.LaunchOfficial,
            result => observation.SkydiveResult = result, observation.SkydiveMayStart), stop: shown.Working);
        // Every other press leaves its line when it is finished.
        if (answer == GeuttunDeckSkydive.Busy) GeuttunSkydiveLog.Append("deck", "refused busy");
        return answer;
    }
}
