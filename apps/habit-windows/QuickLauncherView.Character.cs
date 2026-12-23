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

        Row(1).Children.Add(option("상태 표시 · 자동 표정", "LauncherIndicators","앱 상태와 그뚠이 반응 설정", ShowActivitySettings,false));
        Row(1).Children.Add(option("개인정보 보호", "LauncherPrivacy","이 앱의 창을 모두 가립니다. Ctrl+Alt+Shift+P", DuoPrivacy.Current.Hide,false));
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
