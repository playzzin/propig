using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ProPig.Habits;

internal partial class WindowsLaunchMonitor
{
    internal static QuickWindow[] DeckWindows(string executable) =>
        QuickLauncherWindows(default,true).Where(w =>
            string.Equals(w.Executable,executable,StringComparison.OrdinalIgnoreCase) &&
            QuickLauncherOpenWindows.WindowKind(w.Executable,w.ClassName,w.Title)=="app").ToArray();

    internal static bool OperateDeckWindow(QuickWindow window,bool minimize)
    {
        bool Valid() => QuickVisible(window.Handle,window.Pid,true) &&
            string.Equals(ReadProcess(window.Pid)?.Image,window.Executable,StringComparison.OrdinalIgnoreCase);
        if (!Valid()) return false;
        if (minimize) return ShowWindowAsync(window.Handle,6);
        if (IsIconic(window.Handle) && !ShowWindowAsync(window.Handle,9)) return false;
        return Valid() && FocusWorkspace(window.Handle);
    }
}

internal sealed partial class GeuttunDeckView
{
    private static bool DirectApp(GeuttunDeckKey key) => key.Action=="app" &&
        key.Target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) && !QuickLauncherEntry.IsBundledKey(key.Target);

    internal void WindowOptions() => WithFeedback(() =>
    {
        var saved=LauncherPreferences.For(store.LinkedLauncher);
        var dialog=LauncherTools.Dialog("실행 상태 · 창 전환",410,310,Window.GetWindow(this));
        var assist=LauncherTools.Check("그뚠뎃에서 실행 상태 표시와 열린 창 전환",saved.DeckAssist);
        var body=LauncherTools.Body(dialog,LauncherTools.Row(LauncherTools.Action("취소",dialog.Close),
            LauncherTools.Action("저장",() =>
            {
                dialog.Close();
                if (!current()) return;
                WithFeedback(() =>
                {
                    LauncherPreferences.For(store.LinkedLauncher,p=>p.DeckAssist=assist.IsChecked==true);
                    LauncherActivity.Update(store.LinkedLauncher);
                    Say("창 설정을 저장했어요.");
                });
            },true)));
        body.Children.Add(assist);
        body.Children.Add(LauncherTools.Text("초록 ● 실행 중    파랑 ● 현재 창    ━ 최소화    주황 × 연결 끊김",true));
        body.Children.Add(LauncherTools.Text("일반 앱을 다시 누르면 열린 창으로 이동합니다. 길게 누르면 새로 열거나 창을 고를 수 있어요. 직접 지정한 길게 누르기 동작이 우선합니다.",true));
        dialog.ShowDialog();
    });

    private async Task AppWindowMenu(PressSource press)
    {
        try
        {
            var generation=revision;
            bool Live() => generation==revision && SamePressSource(press) && dragging==null && IsVisible && current();
            var valid=store.WatchSourceKey(press.Profile,press.Page,press.Slot,press.Key,Live);
            if (!valid() || DuoPrivacy.Current.Active) return;
            var target=WindowsLaunchTarget.ResolveDeckPath(press.Key.Target);
            if (target is not { Packaged:false,Arguments:null,DeckAction:"app" })
            {
                if (valid()) Activate(press);
                return;
            }
            var items=await Task.Run(()=>WindowsLaunchMonitor.DeckWindows(target.Executable));
            if (!valid() || DuoPrivacy.Current.Active) return;
            var menu=new ContextMenu { PlacementTarget=buttons[press.Slot],Placement=PlacementMode.Bottom };
            AddMenuItem(menu,"새 창으로 실행",() =>
            {
                if (Live()) _=RunXL(press,null,null,true);
            });
            foreach(var item in items)
            {
                string name=item.Title.Length>42 ? item.Title[..41]+"…" : item.Title;
                void Operate(bool minimize) => WithFeedback(() =>
                {
                    if (!valid() || WindowsLaunchTarget.ResolveDeckPath(press.Key.Target)!=target ||
                        !WindowsLaunchMonitor.OperateDeckWindow(item,minimize))
                        Say("창이 바뀌었어요. 다시 선택해 주세요.",warning:true);
                });
                AddMenuItem(menu,"전환  ·  "+name,()=>Operate(false));
                AddMenuItem(menu,"최소화  ·  "+name,()=>Operate(true));
            }
            WidgetFlyout.Attach(menu);
            menu.IsOpen=true;
        }
        catch(Exception error) when(RegistrationError(error) || WorkspaceRestore.Recoverable(error))
        {
            Say("열린 창을 확인할 수 없어요. 앱의 경로를 확인해 주세요.",warning:true);
        }
    }
}
