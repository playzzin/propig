using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private Border SettingsBadge(double diameter, Thickness inset)
    {
        // A visual hint only. The entire portrait remains a single click and drag target.
        var gear = GlyphLabel("\uE713", diameter * .66);
        gear.Foreground = Colors.SheetInk;
        return Identify(new Border
        {
            Width = diameter, Height = diameter, CornerRadius = new(diameter / 2),
            IsHitTestVisible = false, Child = gear, Margin = inset,
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
            Background = Colors.Sheet, BorderBrush = Colors.SheetEdge, BorderThickness = new(.8)
        }, "LauncherSettingsBadge", "런처 설정");
    }

    private void ShowDockGuide(At at)
    {
        if (!Valid(at) || KeepProfileDraft()) return;
        BeginForm("런처 사용법", null);
        string handle = QuickLauncherCompanion.Supports(appearance.Mascot) ? "그뚠이를" : "톱니바퀴를";
        var intro = Label($"{handle} 누르면 설정이 열려요.\n창을 옮길 때는 {handle} 끌어 보세요.", 12, "HabitMuted");
        intro.TextWrapping = TextWrapping.Wrap;
        intro.Margin = new(0, 0, 0, 10);
        form.Children.Add(intro);
        void Shortcut(string label, string gesture)
        {
            var row = new DockPanel { Margin = new(0, 3, 0, 3), MinHeight = 25 };
            var cap = new Border
            {
                Background = Colors.Slot, BorderBrush = Colors.SheetEdge, BorderThickness = new(1),
                CornerRadius = new(5), Padding = new(6, 2, 6, 2), Child = Label(gesture),
                Margin = new(5, 0, 0, 0)
            };
            DockPanel.SetDock(cap, Dock.Right);
            var name = Label(label);
            name.TextWrapping = TextWrapping.Wrap;
            row.Children.Add(cap);
            row.Children.Add(name);
            AutomationProperties.SetName(row, label + " " + gesture);
            form.Children.Add(row);
        }
        Shortcut("바로가기 추가", "Ctrl+N");
        Shortcut("통합 검색 · 보관함 찾기", "Ctrl+K");
        Shortcut("빠른 실행 · 복사", GeuttunXLSummonHotkey.SearchShortcut);
        Shortcut("개인정보 보호 · 해제", GeuttunXLSummonHotkey.PrivacyShortcut);
        Shortcut("버튼 편집", "F2");
        Shortcut("단일 버튼 빠른 편집", "Shift+F2");
        Shortcut("그뚠이 두 번 클릭 · 길게 누르기", "찾기 · 설정");
        Shortcut("복사 · 이동 준비", "Ctrl+C · Ctrl+X");
        Shortcut("빈칸에 붙여넣기", "Ctrl+V");
        Shortcut("버튼 비우기", "Delete");
        Shortcut("실행 취소 · 다시 실행", "Ctrl+Z · Ctrl+Y");
        Shortcut("프로필 전환", "Alt+← · Alt+→");
        Shortcut("페이지 전환", "Page Up · Page Down");
        if (appearance.UseWheel)
        {
            Shortcut("버튼 선택", "휠 돌리기");
            Shortcut("선택한 버튼 열기", "휠 누르기 · Enter");
            Shortcut("선택 취소", "Esc");
        }
        Shortcut("런처 설정", "Ctrl+,");
        var buttons = FormActions();
        bool Current() => Valid(at) && form.IsAncestorOf(buttons) && !busy;
        var close = Command("닫기", "LauncherGuideClose", "사용법 닫기", () => { if (Current()) CloseForm(); });
        AddTo(buttons, close);
        AddTo(buttons, Command("런처 설정", "LauncherGuideSettings", "버튼 모양과 개수 설정", () =>
        {
            if (Current()) ShowLauncherConfiguration();
        }, true));
        LayoutSheet();
        close.Focus();
    }
}
