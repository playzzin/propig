using System.IO;

namespace ProPig.Habits;

// Everything the deck needs to know about one kind of key action. The editor, storage checks, export and
// the runner all read this table, so a new action is described here once and then implemented in
// GeuttunDeckStore.Dispatch. Ids are stored in layout files: never rename one.
internal sealed record GeuttunDeckAction(string Id, string Name, string Group, string Keywords, string Example)
{
    // The stored target is complete and safe to run. Actions without a target accept only an empty one.
    internal Func<string, bool> Accepts { get; init; } = static target => target.Length == 0;
    internal bool NeedsTarget { get; init; }
    // Heading above the editor's target field. Null hides the field.
    internal string? TargetCaption { get; init; }
    internal string MissingHint { get; init; } = "대상을 선택하면 실행할 수 있어요.";
    internal string InvalidHint { get; init; } = "올바른 동작 대상을 지정하면 실행할 수 있어요.";
    // May run from a long press, a double press or one step of a sequence.
    internal bool InSteps { get; init; }
    // The target is a path on this PC, checked again when a key is registered.
    internal bool LocalPath { get; init; }
    internal bool TypedTarget => LocalPath || Id is "web" or "timer";
    // The target names something in this PC's own settings, so exported profiles drop it.
    internal bool LocalLink { get; init; }
    internal bool TurnsPage { get; init; }
    // Older apps refuse a layout that contains an action they do not know. This is the first file version that has it.
    internal int FileVersion { get; init; } = 1;
}

internal static class GeuttunDeckActions
{
    internal const string Media = "media", Profile = "profile", LauncherGroup = "launcher-group", Shelf = "shelf";

    internal static IReadOnlyList<GeuttunDeckAction> All { get; } =
    [
        new("widget", "그뚠 런처 열기", "그뚠뎃", "그뚠런처 빠른 실행", "그뚠 런처 창을 엽니다.")
        {
            Accepts = target => WidgetEntry.CurrentId(target) is { } widget && GeuttunDeckStore.KnownWidgetTargets.ContainsKey(widget),
            NeedsTarget = true, InSteps = true
        },
        new(LauncherGroup, "실행 그룹 연결", "그뚠뎃", "그뚠런처 그룹 바로가기 한 번에 실행", "런처에서 그룹을 편집하면 이 키에도 반영됩니다.")
        {
            Accepts = LauncherGroupChoice.Valid, NeedsTarget = true, TargetCaption = "런처 프로필 · 실행 그룹", LocalLink = true,
            MissingHint = "런처에서 항목을 등록한 그룹을 선택하세요.", FileVersion = GeuttunDeckStore.LinkedGroupVersion
        },
        new(Shelf, "보관함 키", "그뚠뎃", "이미지 고정 문구", "빈 키에서 이미지 또는 문구를 선택해 연결하세요.")
        {
            Accepts = target => Guid.TryParseExact(target, "N", out var id) && id != Guid.Empty,
            LocalLink = true, NeedsTarget = true, FileVersion = GeuttunDeckStore.ShelfVersion,
            MissingHint = "이 PC의 보관함에서 연결할 항목을 선택하세요."
        },
        new("layouts", "저장한 위젯 배치 열기", "그뚠뎃", "레이아웃 작업 환경", "저장한 위젯 배치 목록을 엽니다.")
            { InSteps = true, FileVersion = 2 },
        new("web", "웹 열기", "파일·앱·웹", "주소 링크 브라우저 사이트 URL HTTP HTTPS", "https://로 시작하는 웹 주소를 입력하세요.")
        {
            Accepts = target => GeuttunDeckTargets.CanAdd("web", target), NeedsTarget = true, TargetCaption = "웹 주소", InSteps = true,
            MissingHint = "주소를 입력하면 실행할 수 있어요.",
            InvalidHint = "http:// 또는 https://로 시작하는 주소를 입력하면 실행할 수 있어요."
        },
        new("app", "앱 열기", "파일·앱·웹", "Windows 프로그램 실행 바로가기 exe lnk", "이 PC의 앱 또는 Windows 바로가기를 선택하세요.")
        {
            Accepts = target => LocalPathShape(target) && (Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(target).Equals(".lnk", StringComparison.OrdinalIgnoreCase)),
            NeedsTarget = true, TargetCaption = "실행 파일 또는 바로가기", InSteps = true, LocalPath = true,
            MissingHint = "앱 또는 바로가기를 선택하면 실행할 수 있어요."
        },
        new("file", "파일 열기", "파일·앱·웹", "문서 이미지 사진 자료", "연결된 프로그램으로 열 파일을 선택하세요.")
        {
            Accepts = GeuttunDeckDropTargets.IsFileShape, NeedsTarget = true, TargetCaption = "열 파일", InSteps = true, LocalPath = true,
            MissingHint = "파일을 선택하면 실행할 수 있어요.", FileVersion = 2
        },
        new("folder", "폴더 열기", "파일·앱·웹", "디렉터리 탐색기", "파일 탐색기에서 열 폴더를 선택하세요.")
        {
            Accepts = LocalPathShape, NeedsTarget = true, TargetCaption = "폴더", InSteps = true, LocalPath = true,
            MissingHint = "폴더를 선택하면 실행할 수 있어요."
        },
        new("reveal", "파일 위치 열기", "파일·앱·웹", "디렉터리 탐색기 경로", "위치를 볼 파일을 선택하세요.")
        {
            Accepts = target => GeuttunDeckDropTargets.IsLocalShape(target) && Path.GetFileName(target).Length > 0,
            NeedsTarget = true, TargetCaption = "위치를 열 파일", InSteps = true, LocalPath = true,
            MissingHint = "파일을 선택하면 실행할 수 있어요.", FileVersion = 2
        },
        new("hotkey", "단축키", "키보드", "기록 키 조합 Windows 브라우저 OBS Ctrl Alt Shift Win", "키보드로 조합을 입력하거나 목록에서 고르세요.")
        {
            Accepts = target => GeuttunDeckHotkey.Named(target) != null, NeedsTarget = true, TargetCaption = "단축키", InSteps = true,
            MissingHint = "단축키를 지정하면 실행할 수 있어요.", FileVersion = 2
        },
        new("timer", "타이머", "시간", "시계 분 집중 timer", "1~720분 사이의 숫자를 입력하세요. 다시 누르면 취소합니다.")
        {
            NeedsTarget=true, TargetCaption="시간 (분)", Accepts=GeuttunTimeKeys.Minutes,
            InvalidHint="1~720분 사이의 숫자를 입력하세요.", FileVersion=GeuttunDeckStore.TimeVersion
        },
        new("stopwatch","스톱워치","시간","시계 경과 시간 stopwatch","누를 때마다 시작, 정지, 초기화합니다.")
            { FileVersion=GeuttunDeckStore.TimeVersion },
        new(Media, "재생·음량 조절", "소리", "음악 미디어 노래 유튜브 스포티파이 볼륨 소리 media volume", "재생, 곡 이동 또는 음량을 선택하세요.")
        {
            Accepts = target => GeuttunDeckMedia.Find(target) != null, NeedsTarget = true, TargetCaption = "조절할 항목", InSteps = true,
            FileVersion = GeuttunDeckStore.ProfileAndMediaVersion
        },
        new("audio", "음소거 전환", "소리", "오디오 스피커 마이크 소리 음량 음성 mute", "스피커 또는 마이크를 선택하세요.")
        {
            Accepts = target => target is "speaker" or "mic", NeedsTarget = true, TargetCaption = "음소거 대상", InSteps = true,
            FileVersion = 2
        },
        new(Profile, "프로필 전환", "프로필·페이지", "장면 씬 작업 전환 이동 profile scene", "누르면 선택한 프로필로 바꿉니다.")
        {
            // Whether the profile still exists depends on the layout, so it is checked when the key runs.
            Accepts = GeuttunDeckStore.ValidId, NeedsTarget = true, TargetCaption = "전환할 프로필", LocalLink = true,
            MissingHint = "전환할 프로필을 선택하면 실행할 수 있어요.", FileVersion = GeuttunDeckStore.ProfileAndMediaVersion
        },
        new("group", "키 폴더", "프로필·페이지", "묶기 모음 페이지", "누르면 안쪽 키 화면을 엽니다.")
            { Accepts = GeuttunDeckStore.ValidId, NeedsTarget = true, TurnsPage = true },
        new("page", "지정한 페이지로 이동", "프로필·페이지", "특정 페이지 전환 이동", "이 프로필에서 이동할 페이지를 선택하세요.")
        {
            Accepts = GeuttunDeckStore.ValidId, NeedsTarget = true, TargetCaption = "페이지", InSteps = true, TurnsPage = true, FileVersion = 2
        },
        new("next-page", "다음 페이지", "프로필·페이지", "다음으로 넘기기 전환", "이 프로필의 다음 페이지로 이동합니다.")
            { InSteps = true, TurnsPage = true },
        new("previous-page", "이전 페이지", "프로필·페이지", "뒤로 이동 전환", "이 프로필의 이전 페이지로 이동합니다.")
            { InSteps = true, TurnsPage = true },
        // Its steps are validated one by one, so a sequence is never a valid single action.
        new("sequence", "연속 동작", "기타", "순서 단계 대기 여러 동작", "실행할 동작과 대기 시간을 순서대로 정하세요.")
            { Accepts = static _ => false, FileVersion = 2 },
        new("none", "동작 없음", "기타", "미지정 비우기 빈 키", "키 이름과 모양을 표시합니다.") { FileVersion = 2 }
    ];

    private static readonly Dictionary<string, GeuttunDeckAction> ById = All.ToDictionary(action => action.Id, StringComparer.Ordinal);

    internal static GeuttunDeckAction? Find(string? id) => id == null ? null : ById.GetValueOrDefault(id);
    internal static GeuttunDeckAction Known(string id) => Find(id) ?? All[^1];

    internal static bool IsLocalLink(string id) => Find(id)?.LocalLink == true;

    private static bool LocalPathShape(string path) => path.Length is >= 3 and <= 2048 &&
        char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
        !path.AsSpan(2).Contains(':') && !path.Any(char.IsControl);
}
