using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    // Synchronous callers use the local command path. The interactive XL uses observed launches.
    internal string Run(string pageId, int slot, Func<bool> current, Action<string> openWidget) =>
        Run(pageId, slot, current, openWidget, displayed?.Pages.FirstOrDefault(p => p.Id == pageId)?.Keys.GetValueOrDefault(slot));

    internal string Run(string pageId, int slot, Func<bool> current, Action<string> openWidget, GeuttunDeckKey? expectedKey)
    {
        var status = Dispatch(pageId, slot, current, openWidget, expectedKey, null, 0).GetAwaiter().GetResult();
        return status == "✓" ? "" : status[2..];
    }

    internal Task<string> RunAsync(string pageId, int slot, Func<bool> current, Action<string> openWidget,
        GeuttunDeckKey? expectedKey, GeuttunDeckLauncher launcher, nint hostMonitor) =>
        Dispatch(pageId, slot, current, openWidget, expectedKey, launcher, hostMonitor);

    private async Task<string> Dispatch(string pageId, int slot, Func<bool> current, Action<string> openWidget,
        GeuttunDeckKey? key, GeuttunDeckLauncher? launcher, nint hostMonitor)
    {
        if (key == null || slot < 0 || slot >= Capacity || !current()) return "! " + Changed;
        var profile = displayed?.ActiveProfileId;
        var monitor = displayed?.SelectedMonitorId;
        bool Matches(GeuttunDeckState state) => state.ActivePageId == pageId && state.ActiveProfileId == profile &&
            state.SelectedMonitorId == monitor && Page(state, pageId).Keys.GetValueOrDefault(slot) == key;
        // The launch observer can ask many times per second. Recheck the guard every time, but only
        // reparse thumbnail data when Windows reports a different file identity or content change.
        WindowsLaunchTarget.FileIdentity? verified = null;
        bool Current()
        {
            if (!current()) return false;
            var identity = WindowsLaunchTarget.ReadFileIdentity(FilePath);
            if (identity != null && identity == verified) return true;
            if (!Matches(Load())) return false;
            verified = identity != null && identity == WindowsLaunchTarget.ReadFileIdentity(FilePath) ? identity : null;
            return true;
        }
        try
        {
            if (key.Action is "page" or "next-page" or "previous-page")
            {
                displayed = Load(state =>
                {
                    if (!current() || !Matches(state)) throw new InvalidOperationException(Changed);
                    var delta = key.Action == "next-page" ? 1 : -1;
                    var next = (state.Pages.FindIndex(p => p.Id == pageId) + delta + state.Pages.Count) % state.Pages.Count;
                    state.ActivePageId = key.Action == "page" ? Page(state, key.Target).Id : state.Pages[next].Id;
                }, snapshotWhileEditing: false);
                return "✓ " + Page(displayed, displayed.ActivePageId).Name;
            }
            if (!Current()) return "! " + Changed;
            switch (key.Action)
            {
                case "none": return "! 이 키의 동작을 지정해 주세요. F2로 편집할 수 있습니다.";
                case "widget":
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
                case "app" or "web" or "folder" or "file" or "reveal":
                    if (launcher != null) return await launcher.RunAsync(key, monitor, hostMonitor, Current);
                    if (key.Action is "file" or "reveal") return "! 파일 키는 열린 XL 창에서 실행해 주세요.";
                    var note = PcDockLayout.Launch(new("", key.Title, key.Action, key.Target), Current);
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
