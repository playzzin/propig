using System.Windows;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed partial class LauncherPreferences
{
    public string? SearchKey { get; set; }
    internal static string? Conflict(string? value,LauncherKnobKeys? dial)
    {
        if (QuickLauncherKnobHotkeys.Invalid(value) is {} error) return error;
        var key=GeuttunDeckHotkey.Named(value)!;
        dial??=new();
        if (!key.With.HasFlag(GeuttunDeckHotkey.Modifiers.Ctrl) || !key.With.HasFlag(GeuttunDeckHotkey.Modifiers.Alt))
            return "일반 입력을 보호하려면 Ctrl과 Alt를 함께 사용하세요.";
        return new[]{dial.Left,dial.Right,dial.Press,GeuttunXLSummonHotkey.Shortcut,GeuttunXLSummonHotkey.ImagesShortcut,
            GeuttunXLSummonHotkey.ClipsShortcut,GeuttunXLSummonHotkey.SearchShortcut,GeuttunXLSummonHotkey.PrivacyShortcut}.Any(c=>
            GeuttunDeckHotkey.Named(c) is {} d && d.Key==key.Key && d.With==key.With) ?
            "노브 또는 그뚠뎃 호출과 겹치는 조합입니다." : null;
    }
}

internal sealed partial class HabitApp
{
    internal void RefreshWorkspaceProfile() => main.Dispatcher.InvokeAsync(()=>searchLauncher?.RefreshWorkspaceProfile(),
        System.Windows.Threading.DispatcherPriority.ContextIdle);
    private QuickLauncherKnobHotkeys? searchKey;
    private string? searchError;
    private void ReleaseSearch() { searchKey?.Dispose();searchKey=null;searchError=null; }
    private void RestoreSearch()
    {
        ReleaseSearch();
        try
        {
            var store=new QuickLauncherStore(firebase.DataDirectory,firebase.Uid);
            if (!ActiveCleanupPending() && LauncherPreferences.For(store).SearchKey is {} key)
                searchError=RegisterSearch(store,key);
        }
        catch(Exception ex) when(WorkspaceRestore.Recoverable(ex)) { searchError="검색 단축키를 확인해 주세요."; }
    }
    private string? RegisterSearch(QuickLauncherStore store,string key)
    {
        if (LauncherPreferences.Conflict(key,store.ReadAppearance().KnobKeys) is {} problem) return problem;
        if (key==searchKey?.Keys.Left) return null;
        var next=new QuickLauncherKnobHotkeys(_=>{ if (!DuoPrivacy.Current.Active) RouteResult(null,false,store); },new(key),single:true);
        if(next.Error is {} error) { next.Dispose();return error; }
        ReleaseSearch();
        searchKey=next;
        return null;
    }
    internal void ConfigureSearch(QuickLauncherStore store,Window? owner)
    {
        var dialog=Dialog("전역 검색 단축키",490,346,owner);
        var body=Body(dialog);
        body.Children.Add(LauncherTools.Text("다른 앱에서도 통합 검색 열기",false,16));
        body.Children.Add(LauncherTools.Text("Ctrl과 Alt를 포함해 기록하세요. 이 조합은 PC 전체에 적용됩니다.",true));
        var status=LauncherTools.Text(searchError??"");
        string? Error(string key)=>LauncherPreferences.Conflict(key,store.ReadAppearance().KnobKeys);
        var capture=new GeuttunDeckShortcutField(LauncherPreferences.For(store).SearchKey,
            (_,message)=>status.Text=message??"",Error) { ValidateCapture=Error };
        body.Children.Add(capture);
        body.Children.Add(status);
        void Set(string? value)
        {
            if (!WorkspaceReady(store)) return;
            if (value!=null && RegisterSearch(store,value) is {} problem) { status.Text=problem;return; }
            try { LauncherPreferences.For(store,p=>p.SearchKey=value); }
            catch { RestoreSearch();throw; }
            if(value==null) ReleaseSearch();
            dialog.Close();
        }
        body.Children.Add(Row(Action("사용 안 함",()=>Set(null)),Action("저장",()=>Set(capture.Value),true)));
        dialog.ShowDialog();
    }
}
