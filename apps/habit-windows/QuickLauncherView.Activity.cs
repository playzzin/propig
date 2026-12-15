using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private readonly TextBlock signalMark=new()
    {
        IsHitTestVisible=false, Width=14,Height=14,TextAlignment=TextAlignment.Center,FontSize=10,
        FontWeight=FontWeights.Bold,Background=System.Windows.Media.Brushes.DarkSlateGray,
        Foreground=System.Windows.Media.Brushes.White,Visibility=Visibility.Collapsed,
        VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left
    };
    private LauncherSignal previousSignal;
    private void ShowSignal(LauncherSignal signal)
    {
        if(previousSignal==signal || CharacterButton is not {} face) return;
        previousSignal=signal;
        var (mark,name,pose)=LauncherActivity.Describe(signal);
        AutomationProperties.SetItemStatus(face,signal==LauncherSignal.Normal?"":name);
        signalMark.Visibility=Visibility.Collapsed;
        if(!QuickLauncherCompanion.Supports(appearance.Mascot)) return;
        if(signal!=LauncherSignal.Normal && face.IsVisible && expandedDock!=null && expandedDock.IsAncestorOf(face))
        {
            var point=face.TranslatePoint(new Point(face.ActualWidth-12,1),expandedDock);
            signalMark.Text=mark;
            signalMark.Margin=new(Math.Max(0,point.X),Math.Max(0,point.Y),0,0);
            signalMark.Visibility=Visibility.Visible;
        }
        if(restorePose!=null && noticeTimer==null) { restorePose(); restorePose=null; }
        if(signal!=LauncherSignal.Normal && noticeTimer==null) ShowPose(pose);
        face.ToolTip=signal==LauncherSignal.Normal?"그뚠이 · 런처 설정":$"{mark} {name} · 그뚠이";
    }

    private void ShowActivitySettings()
    {
        LauncherTools.Safe(()=>
        {
            var d=LauncherTools.Dialog("실행 상태와 그뚠이",415,315,ManagerWindow??Window.GetWindow(this));
            var p=LauncherPreferences.For(store);
            var badges=LauncherTools.Check("버튼에 앱 상태 표시",p.Indicators);
            var expressions=LauncherTools.Check("작업에 맞춰 그뚠이 표정 바꾸기",p.AutoPose);
            var body=LauncherTools.Body(d,LauncherTools.Row(LauncherTools.Action("취소",d.Close),LauncherTools.Action("저장",()=>
            {
                if(!Live) return;
                LauncherPreferences.For(store,value=>
                {
                    value.Indicators=badges.IsChecked==true;
                    value.AutoPose=expressions.IsChecked==true;
                });
                LauncherActivity.Update(store);
                d.Close();
            },true)));
            body.Children.Add(badges);
            body.Children.Add(LauncherTools.Text("● 실행 중   ━ 최소화   … 작업 중   ! 주의 필요   × 연결 끊김   ? 확인 불가",true));
            body.Children.Add(expressions);
            body.Children.Add(LauncherTools.Text("확인할 결과가 있으면 그뚠이를 클릭하세요. 선택한 캐릭터와 숨김 설정은 유지됩니다.",true));
            d.ShowDialog();
        });
    }
}
