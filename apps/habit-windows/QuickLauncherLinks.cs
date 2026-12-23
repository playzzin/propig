using System.Diagnostics;
using System.IO;

namespace ProPig.Habits;

internal sealed record LauncherGroupChoice(string Target, string Profile, string Name, int Count, string[] Titles, string? Symbol=null, string? Image=null, string? Icon=null)
{
    internal const string ReuseHint = "열린 앱 재사용은 인자 없는 일반 앱에만 적용돼요. 문서·폴더·웹은 새로 엽니다.";
    internal string Face => Symbol!=null ? Name : $"{Name} · {Count}개";
    internal string Details => string.Join("\n", Titles.Select(t => "• " + t)) + "\n" + (Symbol==null ? ReuseHint : "작업 환경 · 확인된 창은 저장한 위치로 이동합니다.");
    internal string Caption => $"{Profile}  ›  {Name}  ·  {Count}개";
    internal static bool Valid(string target) => target.Split('/') is [var profile, var group] &&
        (profile == QuickLauncherStore.DefaultProfileId || Guid.TryParseExact(profile,"N",out _)) &&
        Guid.TryParseExact(group,"N",out _);
}

internal sealed partial class QuickLauncherStore
{
    internal static event Action<string>? GroupsChanged;
    // A link is local to this store's account. Project an inactive profile without switching the dock.
    internal LauncherState LinkedProfile(string id) => ProfilesAccess(readProfile:id);
    internal IReadOnlyList<LauncherGroupChoice> GroupChoices()
    {
        var choices = new List<LauncherGroupChoice>();
        ProfilesAccess(collect:choices.Add);
        return choices;
    }

    internal async Task<LauncherRunResult> RunLinkAsync(string target, Func<bool> current,
        Action<ProcessStartInfo>? start = null, Func<string,uint>? activate = null,
        Func<LauncherGroup, GroupApproval>? confirm = null, WorkspaceOps? fixture = null)
    {
        const string disconnected = "런처 그룹이 없거나 비어 있어요. 키 편집에서 다시 연결하세요.";
        if (!current() || !LauncherGroupChoice.Valid(target)) return new(0,0,true,disconnected);
        var parts = target.Split('/');
        try
        {
            var profile = LinkedProfile(parts[0]);
            if (profile.Groups.FirstOrDefault(g => g.Id == parts[1]) is not { Items.Count: > 0 })
                return new(0,0,true,disconnected);
            return await QuickLauncherRunner.RunAsync(this,profile,parts[1],null,current,start,activate,
                linked:true,reuseApps:ReadAppearance().ReuseApps,confirm:confirm,fixture:fixture);
        }
        catch (InvalidOperationException) { return new(0,0,true,disconnected); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { return new(0,0,true,"이 PC의 런처 프로필을 읽지 못했어요. 런처 설정을 확인하세요."); }
    }
}
