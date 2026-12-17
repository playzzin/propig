using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private static readonly FontFamily SheetIcons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private void AddSheetPortrait(DockPanel bar, double size, string? profileMascot = null)
    {
        var id = profileMascot ?? appearance.Mascot;
        if (!SystemParameters.HighContrast && QuickLauncherCompanion.Supports(id) &&
            (readSkinImage == null ? QuickLauncherCompanion.Portrait(id) : readSkinImage(id, "portrait")) is { } face)
        {
            var mascot = new Image { Source = face, Width = size, Height = size, Margin = new(0, 0, 8, 0), Stretch = Stretch.Uniform,
                IsHitTestVisible = false };
            AutomationProperties.SetAutomationId(mascot, "QuickLauncherSheetPortrait-" + id);
            RenderOptions.SetBitmapScalingMode(mascot, BitmapScalingMode.HighQuality);
            bar.Children.Add(mascot);
        }
    }

    private void DrawSettingsHeader(At at, LauncherProfile profile, Func<string, string, string, Action, bool, Button> option)
    {
        if (sheetHeader.Child is not TextBlock title) return;
        title.MinHeight = 0;
        var bar = new DockPanel { Margin = new(11, 10, 44, 1) };
        sheetHeader.Child = bar;
        AddSheetPortrait(bar, 40, profile.Mascot ?? accountAppearance.Mascot);
        if (!profileActionPending && (lastEdit ?? redoEdit)?.Revision == at.Revision)
        {
            var history = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(history, Dock.Right);
            bar.Children.Add(history);
            void Add(LastEdit? edit, bool redo)
            {
                var accelerator = redo ? "Ctrl+Y" : "Ctrl+Z";
                var label = (redo ? "다시 실행" : "실행 취소") + $" ({accelerator})";
                var button = option(redo ? "\uE7A6" : "\uE7A7", redo ? "QuickLauncherProfileRedo" : "QuickLauncherProfileUndo",
                    label, () => UndoEdit(at, redo), false);
                button.FontFamily = SheetIcons;
                button.FontSize = 15;
                button.MinWidth = 35;
                button.IsEnabled = edit?.Revision == at.Revision;
                AutomationProperties.SetAcceleratorKey(button, accelerator);
                history.Children.Add(button);
            }
            Add(lastEdit, false);
            Add(redoEdit, true);
        }
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (PreviewDeck != null) title.Text = "런처 설정 · 검증용";
        title.FontSize = 15;
        title.Margin = new(0, 0, 0, 2);
        identity.Children.Add(title);
        var summary = Label($"{profile.Name}  ·  바로가기 {profile.GroupCount}개", 12, "HabitMuted");
        summary.ToolTip = summary.Text;
        identity.Children.Add(Identify(summary, "QuickLauncherActiveSummary", summary.Text));
        bar.Children.Add(identity);
    }

    private void DrawShortcuts(Func<string, string, string, Action, bool, Button> option)
    {
        var row = new UniformGrid { Columns = 3, Margin = new(-2, 0, -2, 1) };
        form.Children.Add(row);
        void Add(Button button, string glyph, string caption)
        {
            var inner = new StackPanel { Orientation = Orientation.Horizontal };
            inner.Children.Add(new TextBlock { Text = glyph, FontFamily = SheetIcons, FontSize = 14,
                Margin = new(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            inner.Children.Add(Label(caption));
            button.Content = inner;
            row.Children.Add(button);
        }
        int? slot = FirstFreeInView();
        var add = option("바로가기 추가", "QuickLauncherCharacterAdd",
            slot is int index ? $"{index + 1}번 빈칸에 바로가기 추가 (Ctrl+N)" : "모든 칸을 사용하고 있어요. 기존 그룹에 추가하거나 한 칸을 비워 주세요.",
            () => { if (Position() is { } at) OpenFirstEmpty(at); }, false);
        add.IsEnabled = slot.HasValue;
        ToolTipService.SetShowOnDisabled(add, true);
        AutomationProperties.SetAcceleratorKey(add, "Ctrl+N");
        Add(add, "\uE710", "추가");
        var find = option("찾기", "QuickLauncherFind", "프로그램 찾기 (Ctrl+K) · 즐겨찾기와 경로 점검", FindProgram, false);
        AutomationProperties.SetAcceleratorKey(find, "Ctrl+K");
        Add(find, "\uE721", "찾기");
        Button? manage = null;
        manage = option("런처 관리", "QuickLauncherCharacterMenu", "배치 편집, 바로가기와 창 관리",
            () => ShowDockMenu(opener: manage), false);
        Add(manage, "\uE712", "관리");
    }

    private void DrawPageSelector(Func<string, string, string, Action, bool, Button> option)
    {
        var row = new DockPanel { Margin = new(0, 2, 0, 0) };
        form.Children.Add(row);
        var commands = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(commands, Dock.Right);
        row.Children.Add(commands);
        var hint = Label("표시할 페이지", 12);
        row.Children.Add(hint);
        foreach (int direction in new[] { -1, 1 })
        {
            if (direction == 1)
            {
                var label = Label($"{dockPage + 1} / {PageCount()}", 13);
                label.MinWidth = 50;
                label.TextAlignment = TextAlignment.Center;
                commands.Children.Add(Identify(label, "QuickLauncherPageNumber", label.Text));
            }
            var key = direction < 0 ? "QuickLauncherPrevious" : "QuickLauncherNext";
            var button = option(direction < 0 ? "\uE76B" : "\uE76C", key,
                direction < 0 ? "이전 페이지 (Page Up)" : "다음 페이지 (Page Down)", () =>
                {
                    if (!ChangePage(direction, false)) return;
                    var focus = dockPage == 0 ? "QuickLauncherNext" : dockPage == PageCount() - 1 ? "QuickLauncherPrevious" : key;
                    DrawConfiguration("", null, focus);
                }, false);
            button.FontFamily = SheetIcons;
            button.MinWidth = 37;
            button.IsEnabled = dockPage + direction >= 0 && dockPage + direction < PageCount();
            commands.Children.Add(button);
        }
    }
}
