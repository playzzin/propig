using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private void ChooseDestination(At at, QuickLauncherStore.ButtonCopy copy, string profile, bool backToProfiles = false)
    {
        if (busy || !Valid(at)) return;
        LauncherState target;
        try { target = store.Destination(at.Revision, profile); }
        catch (Exception error) when (Expected(error)) { Report(at, error); return; }

        backToProfiles |= InProfiles;
        string verb = copy.Move ? "이동" : "복사";
        BeginForm($"버튼 {verb}", null);
        var name = Label($"‘{copy.Group.Name}’  ·  바로가기 {copy.Group.Items.Count}개", 12);
        name.Margin = new(1, 5, 1, 6);
        name.ToolTip = copy.Group.Name;
        form.Children.Add(name);
        var chips = new WrapPanel();
        form.Children.Add(chips);
        bool Here() => !busy && Valid(at) && form.IsAncestorOf(chips);
        foreach (var p in target.Profiles)
        {
            bool selected = p.Id == profile;
            var chip = Command(p.Name, "QuickLauncherDestination-" + p.Id, p.Name + " 프로필에 배치", () =>
            {
                if (Here() && !selected) ChooseDestination(at, copy, p.Id, backToProfiles);
            });
            chip.Margin = new(1, 2, 3, 2);
            chip.MaxWidth = 150;
            chip.Content = new TextBlock { Text = (selected ? "✓ " : "") + p.Name, TextTrimming = TextTrimming.CharacterEllipsis };
            if (selected)
            {
                chip.SetResourceReference(BorderBrushProperty, "QrAccent");
                chip.SetResourceReference(BackgroundProperty, "QrHover");
                AutomationProperties.SetItemStatus(chip, "선택됨");
            }
            chips.Children.Add(chip);
        }
        int free = QuickLauncherStore.MaxGroups - target.Groups.Count;
        var heading = Label(free > 0 ? $"빈칸을 선택하세요  ·  {free}칸 가능" : "빈칸이 없어요. 다른 프로필을 선택하세요.", 11, "HabitMuted");
        heading.Margin = new(1, 9, 1, 4);
        form.Children.Add(heading);
        var slots = new UniformGrid { Columns = 6, Margin = new(-2, 0, -2, 4) };
        form.Children.Add(slots);
        for (int i = 0; i < QuickLauncherStore.MaxGroups; i++)
        {
            int slot = i;
            var used = target.Groups.FirstOrDefault(g => g.Slot == slot);
            string detail = used == null ? $"{slot+1}번 빈칸에 {verb}" : $"{slot+1}번 칸 · {used.Name}";
            var place = Command($"{slot+1}", "QuickLauncherPlace-" + slot, detail, () =>
            {
                if (used == null && Here()) PlaceButton(at, copy, profile, slot);
            });
            place.IsEnabled = used == null;
            ToolTipService.SetShowOnDisabled(place, true);
            place.Margin = new(2);
            place.MinWidth = 0;
            place.MinHeight = 32;
            place.Padding = new(1);
            slots.Children.Add(place);
        }
        var actions = FormActions();
        AddTo(actions, Command("취소", "QuickLauncherCancel", "배치 취소", () =>
        {
            if (!Here()) return;
            if (backToProfiles) ShowLauncherConfiguration(LauncherTab.Profiles);
            else CloseForm();
        }));
        LayoutSheet();
    }

    private void PlaceButton(At at, QuickLauncherStore.ButtonCopy copy, string destination, int slot)
    {
        var text = copy.Move ? $"{slot+1}번 칸으로 옮겼어요." : $"{slot+1}번 칸에 복사했어요.";
        ChangeConfiguration(at, () =>
        {
            var next = RememberEdit(at, () => store.PlaceButton(at.Revision, copy, destination, slot), text);
            if (copy.Move && ReferenceEquals(clip?.Button, copy)) clip = null;
            moveSource = null;
            return next;
        }, text, false, revealSlot: slot);
    }
}
