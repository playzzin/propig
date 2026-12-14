using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private void DrawCharacterChoices(Func<string, string, string, Action, bool, Button> option, Action<string> heading)
    {
        // Only the pose follows the current profile. The palette is shared by the whole launcher.
        UniformGrid Row(int columns)
        {
            var row = new UniformGrid { Columns = columns, Margin = new(-2, 0, -2, 0) };
            form.Children.Add(row);
            return row;
        }

        // Keep registration and management beside the character, off the desktop surface.
        var actions = Row(2);
        actions.Margin = new Thickness(-2, 5, -2, 0);
        int? slot = FirstFreeInView();
        var add = option("＋ 바로가기 추가", "QuickLauncherCharacterAdd",
            slot is int index ? $"{index + 1}번 빈칸에 바로가기 추가 (Ctrl+N)" : "모든 칸을 사용하고 있어요. 기존 그룹에 추가하거나 한 칸을 비워 주세요.",
            () => { if (Position() is { } at) OpenFirstEmpty(at); }, false);
        add.IsEnabled = slot.HasValue;
        ToolTipService.SetShowOnDisabled(add, true);
        actions.Children.Add(add);
        Button? manage = null;
        manage = option("런처 관리  ▾", "QuickLauncherCharacterMenu", "배치 편집, 바로가기와 창 관리",
            () => ShowDockMenu(opener: manage), false);
        actions.Children.Add(manage);
        Row(1).Children.Add(option("프로그램 찾기    Ctrl+K", "QuickLauncherFind",
            "이 프로필에서 검색 · 즐겨찾기 · 중복과 경로 점검", FindProgram, false));
        if (Window.GetWindow(this) is ProPigWindow host)
        {
            var desktop = Row(host.PetControl == null ? 1 : 2);
            desktop.Children.Add(option(host.UseGlass ? "✓ 유리 효과" : "유리 효과", "QuickLauncherGlass",
                "유리 질감과 단색 배경 전환", () =>
                {
                    host.ToggleGlass();
                    if (showingConfiguration) DrawConfiguration("", "", "QuickLauncherGlass");
                }, host.UseGlass));
            if (host.PetControl is { } pet)
                desktop.Children.Add(option(pet.Visible() ? "✓ 바탕화면 그뚠이" : "바탕화면 그뚠이", "QuickLauncherDesktopPet",
                    "끌어서 옮기고 누르면 두 프로그램을 여는 그뚠이 표시", () =>
                    {
                        ManagerWindow?.Close();
                        pet.Toggle();
                    }, pet.Visible()));
        }
        heading("이 프로필의 그뚠이");
        var poses = Row(3);
        foreach (var (id, label) in QuickLauncherSkins.Mascots)
        {
            string key = "QuickLauncherConfigMascot-" + id;
            bool selected = appearance.Mascot == id;
            var pick = option(label, key, id == "none" ? "캐릭터 숨기기" : label + " 캐릭터 선택",
                () => { if (!selected) SetAppearance(appearance with { Mascot = id }, key); }, selected);
            pick.Content = QuickLauncherCompanion.PoseChoice(id, Label((selected ? "✓ " : "") + label, 11), Colors.SheetDim);
            poses.Children.Add(pick);
        }

        heading("테마");
        var themes = Row(3);
        foreach (var (id, label) in QuickLauncherSkins.Themes)
        {
            string key = "QuickLauncherTheme-" + id;
            bool selected = appearance.Theme == id;
            themes.Children.Add(option((selected ? "✓ " : "") + label, key, label + " 테마",
                () => { if (!selected) SetAppearance(appearance with { Theme = id }, key); }, selected));
        }

        heading("강조색");
        var colors = Row(QuickLauncherSkins.Tints.Length);
        foreach (var (id, label) in QuickLauncherSkins.Tints)
        {
            string key = "QuickLauncherTint-" + id;
            bool selected = QuickLauncherSkins.TintId(appearance.Tint) == id;
            var pick = option(label, key, label + " 강조색",
                () => { if (!selected) SetAppearance(appearance with { Tint = id }, key); }, selected);
            var swatch = new Border
            {
                Background = QuickLauncherSkins.Swatch(id), CornerRadius = new(9), Width = 18, Height = 18,
                BorderThickness = new(1), BorderBrush = Colors.SheetEdge, HorizontalAlignment = HorizontalAlignment.Center
            };
            if (selected) swatch.Child = new TextBlock
            {
                Text = "✓", Foreground = Brushes.Black, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center
            };
            pick.Padding = new(0, 5, 0, 4);
            var face = new StackPanel();
            face.Children.Add(swatch);
            var caption = Label(label, 10);
            caption.Margin = new(0, 2, 0, 0);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            face.Children.Add(caption);
            pick.Content = face;
            colors.Children.Add(pick);
        }
    }
}
