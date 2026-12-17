using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BatchAction = ProPig.Habits.QuickLauncherStore.BatchAction;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private Button selectBatch = null!;

    private void ChooseBatch(At at, HashSet<string>? restore = null)
    {
        if (busy || !Valid(at) || state == null || state.Groups.Count < 2) return;
        var groups = state.Groups.OrderBy(g => g.Slot).ToArray();
        var selected = restore ?? new(StringComparer.Ordinal);
        BeginForm("바로가기 선택", null);
        var body = new StackPanel();
        form.Children.Add(body);
        bool Here() => !busy && Valid(at) && form.IsAncestorOf(body);
        var top = new DockPanel();
        var countLabel = Identify(Label("", 12, "HabitMuted"), "LauncherBatchCount", "선택한 바로가기 수");
        AutomationProperties.SetLiveSetting(countLabel, AutomationLiveSetting.Polite);
        var picks = new List<(LauncherGroup Group, Button Button, TextBlock Label)>();
        var actions = new List<Button>();
        Button bulk = null!;
        bulk = Command("전체 선택", "LauncherBatchAll", "모두 선택하거나 선택 해제 (Ctrl+A)", () =>
        {
            if (!Here()) return;
            if (selected.Count == groups.Length) selected.Clear();
            else selected.UnionWith(groups.Select(g => g.Id));
            Refresh();
        });
        bulk.MinHeight = 45;
        DockPanel.SetDock(bulk, Dock.Right);
        top.Children.Add(bulk);
        top.Children.Add(countLabel);
        void Next(BatchAction action)
        {
            if (Here() && selected.Count > 0) ReviewBatch(at, selected, action, state!.ActiveProfileId);
        }
        foreach (var (kind, label) in new[] { (BatchAction.Move, "이동"), (BatchAction.Copy, "복사"), (BatchAction.Clear, "비우기…") })
        {
            var action = Command(label, "LauncherBatch" + kind, "선택한 바로가기 " + label, () => Next(kind));
            actions.Add(action);
        }
        var cancel = Command("취소", "QuickLauncherCancel", "선택 취소", () =>
        {
            if (!Here()) return;
            CloseForm();
            FocusGroup(null);
        });
        var tools = PlacementTools([.. actions, cancel]);
        void SelectionKey(object sender, KeyEventArgs e)
        {
            if (!Here() || e.Handled) return;
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (!e.IsRepeat) { selected.UnionWith(groups.Select(g => g.Id)); Refresh(); }
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (!e.IsRepeat) Next(BatchAction.Clear);
                e.Handled = true;
            }
        }
        body.PreviewKeyDown += SelectionKey;
        top.PreviewKeyDown += SelectionKey;
        tools.PreviewKeyDown += SelectionKey;
        foreach (var group in groups)
        {
            var name = $"{group.Slot + 1}번  ·  {group.Name}";
            var pick = Command(name, "LauncherBatchPick-" + group.Id, name, () =>
            {
                if (!Here()) return;
                if (!selected.Remove(group.Id)) selected.Add(group.Id);
                Refresh();
            });
            pick.MinHeight = 45;
            pick.Margin = new(0, 0, 0, 4);
            var text = Label(name);
            text.Width = 220;
            text.MaxWidth = 220;
            pick.Content = text;
            picks.Add((group, pick, text));
            body.Children.Add(pick);
        }
        void Refresh()
        {
            countLabel.Text = $"{groups.Length}개 중 {selected.Count}개 선택";
            AutomationProperties.SetName(countLabel, countLabel.Text);
            bulk.Content = selected.Count == groups.Length ? "선택 해제" : "전체 선택";
            foreach (var button in actions) button.IsEnabled = selected.Count != 0;
            foreach (var (g, button, text) in picks)
            {
                bool chosen = selected.Contains(g.Id);
                text.Text = (chosen ? "✓  " : "○  ") + $"{g.Slot + 1}번  ·  {g.Name}";
                text.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
                button.SetResourceReference(BorderBrushProperty, chosen ? "QrAccent" : "HabitLine");
                button.SetResourceReference(BackgroundProperty, chosen ? "QrHover" : "GeuttunBrushSurfaceRaised");
                AutomationProperties.SetItemStatus(button, chosen ? "선택됨" : "선택 안 됨");
            }
        }
        Refresh();
        LayoutPlacement(top, tools);
        bulk.Focus();
    }

    private void ReviewBatch(At at, HashSet<string> selected, BatchAction action, string targetId)
    {
        if (busy || !Valid(at) || state == null) return;
        var source = state.ActiveProfileId;
        LauncherState target;
        try { target = targetId == source ? state : store.Destination(at.Revision, targetId); }
        catch (Exception e) when (Expected(e)) { Report(at, e); return; }
        bool clear = action == BatchAction.Clear, move = action == BatchAction.Move;
        var verb = clear ? "비우기" : move ? "이동" : "복사";
        var chosen = state.Groups.Where(g => selected.Contains(g.Id)).OrderBy(g => g.Slot).ToArray();
        BeginForm($"바로가기 {selected.Count}개 {verb}", null);
        var body = new StackPanel();
        form.Children.Add(body);
        bool Here() => !busy && Valid(at) && form.IsAncestorOf(body);
        var names = Label(string.Join(" · ", chosen.Select(g => g.Name)), 12, "HabitMuted");
        names.ToolTip = names.Text;
        var hint = Identify(Label("", 12), "LauncherBatchPreview", "변경될 칸");
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextTrimming = TextTrimming.None;
        hint.Margin = new(0, 2, 0, 0);
        int first = -1;
        void Apply()
        {
            if (!Here() || !clear && first < 0) return;
            var message = $"바로가기 {selected.Count}개를 " + (clear ? "비웠어요." : move ? "옮겼어요." : "복사했어요.");
            LauncherState Write() => store.Batch(at.Revision, source, selected, action, first, targetId);
            if (clear)
            {
                if (compact) standaloneForm = true;
                Save(at, Write, message);
            }
            else
                ChangeConfiguration(at, () => RememberEdit(at, Write, message), message, false, revealSlot: first);
        }
        var confirm = Command(verb, "LauncherBatchApply", $"{selected.Count}개 {verb}", Apply);
        if (clear)
        {
            hint.Text = "선택한 칸의 바로가기와 그룹을 모두 비울까요? 원본 파일과 앱은 그대로 남습니다.";
            foreach (var group in chosen)
                body.Children.Add(Label($"{group.Slot + 1}번   {group.Name}", 12));
        }
        else
        {
            if (!move && target.Profiles.Count > 1)
            {
                var chips = new WrapPanel { Margin = new(-2, 5, -2, 0) };
                foreach (var p in target.Profiles)
                {
                    bool active = p.Id == targetId;
                    var chip = Command(p.Name, "LauncherBatchProfile-" + p.Id, p.Name + " 프로필에 복사", () =>
                    {
                        if (Here() && !active) ReviewBatch(at, selected, action, p.Id);
                    });
                    chip.Margin = new(2);
                    chip.Content = Label((active ? "✓ " : "") + p.Name);
                    chip.MaxWidth = 150;
                    chip.MinHeight = 45;
                    if (active)
                    {
                        chip.SetResourceReference(BorderBrushProperty, "QrAccent");
                        chip.SetResourceReference(BackgroundProperty, "QrHover");
                        AutomationProperties.SetItemStatus(chip, "선택됨");
                    }
                    chips.Children.Add(chip);
                }
                body.Children.Add(chips);
            }
            var tiles = PlacementGrid();
            body.Children.Add(tiles);
            var buttons = new List<Button>();
            for (int index = 0; index < QuickLauncherStore.MaxGroups; index++)
            {
                int start = index;
                var slots = QuickLauncherStore.BatchSlots(target.Groups, selected, start, move);
                bool fits = slots.Length == selected.Count && slots[0] == start;
                bool unchanged = move && chosen.Select(g => g.Slot!.Value).SequenceEqual(slots);
                var taken = target.Groups.FirstOrDefault(g => g.Slot == start && (!move || !selected.Contains(g.Id)));
                string detail = taken != null ? $"{start + 1}번 칸 · {taken.Name}" :
                    unchanged ? $"{start + 1}번 · 현재 위치" :
                    !fits ? $"{start + 1}번부터는 빈칸이 부족해요." : $"{start + 1}번 칸부터 {verb}";
                var button = Command((start + 1).ToString(), "LauncherBatchStart-" + start, detail, () =>
                    {
                        if (!Here() || !fits || unchanged) return;
                        first = start;
                        for (int j = 0; j < buttons.Count; j++)
                        {
                            bool affected = slots.Contains(j);
                            buttons[j].SetResourceReference(BorderBrushProperty, affected ? "QrAccent" : "HabitLine");
                            buttons[j].SetResourceReference(BackgroundProperty, affected ? "QrHover" : "GeuttunBrushSurfaceRaised");
                            AutomationProperties.SetItemStatus(buttons[j], affected ? "선택됨" : "");
                        }
                        hint.Text = $"{string.Join(", ", slots.Select(i => i + 1))}번 칸에 순서대로 {verb}합니다.";
                        AutomationProperties.SetName(hint, hint.Text);
                        confirm.SetResourceReference(StyleProperty, "HabitPrimaryButton");
                        confirm.IsEnabled = true;
                    });
                button.MinHeight = 45;
                button.MinWidth = 0;
                button.Padding = new(1);
                button.Margin = new(2);
                ToolTipService.SetShowOnDisabled(button, true);
                button.IsEnabled = fits && !unchanged;
                buttons.Add(button);
                tiles.Children.Add(button);
            }
            int free = QuickLauncherStore.MaxGroups - target.Groups.Count;
            hint.Text = buttons.Any(b => b.IsEnabled) ? "시작할 칸을 선택하세요. 사용 중인 칸은 건너뜁니다." :
                move ? "옮길 곳이 없어요. 먼저 한 칸을 비워 주세요." :
                free > 0 ? $"빈칸이 {free}개예요. ‘이전’에서 {free}개 이하로 선택해 주세요." :
                target.Profiles.Count > 1 ? "빈칸이 없어요. 다른 프로필을 선택해 주세요." :
                    $"24칸을 모두 쓰고 있어요. {selected.Count}칸을 비운 뒤 복사해 주세요.";
            confirm.IsEnabled = false;
        }
        AutomationProperties.SetName(hint, hint.Text);
        var back = Command("이전", "LauncherBatchBack", "선택한 바로가기 다시 확인", () => { if (Here()) ChooseBatch(at, selected); });
        LayoutPlacement(names, PlacementTools(back, confirm), hint);
        back.Focus();
    }
}
