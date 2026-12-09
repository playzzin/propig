using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private sealed record ScreenChoice(string? Id, string Label, bool Primary = false, bool Missing = false);
    private ScreenChoice[] screens = [];
    private bool screenReadFailed;
    private bool choosingSnapshot;

    // ConfigureXL registers the deck's page gestures here. Inspector keys stay on their WPF input route.
    private new event KeyEventHandler? PreviewKeyDown;

    private void ConfigureXLNavigation()
    {
        ConfigureXL();
        base.PreviewKeyDown += (sender, e) =>
        {
            if (!editorDialogOpen && !InspectorOwnsInput(e.OriginalSource as DependencyObject))
                PreviewKeyDown?.Invoke(sender, e);
        };
    }

    // The profile selector wires this callback in ConfigureXL.
    private void Change(Func<GeuttunDeckState> selectProfile) =>
        ChangeLayout(selectProfile, "", profile: (XlProfiles.SelectedItem as ComboBoxItem)?.Tag as string);

    internal event Action? ImportProfileRequested;
    internal event Action? ExportProfileRequested;
    internal void ReloadProfiles() { if (current()) LoadState(); }
    internal void ShowProfileStatus(string message) { if (current()) Say(message, message.StartsWith('!')); }

    private void FitXL()
    {
        FitStatusText();
        var roomy = ActualWidth >= 450;
        ModelPitch.Visibility = ProfileLabel.Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
        PageLabel.Visibility = ActualWidth >= 335 ? Visibility.Visible : Visibility.Collapsed;
        MonitorLabel.Text = ActualWidth < 380 ? "화면" : "실행 화면";
        DeckBody.Margin = new Thickness(ActualWidth < 400 || ActualHeight < 255 ? 3 : 6);
        PaintPages();
        PaintScreens();
    }

    private Button Chip(string caption, string name, string id, bool selected, Action click, double maxWidth)
    {
        var text = new TextBlock { Text = (selected ? "✓ " : "") + caption, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            FontWeight = selected ? FontWeights.Bold : FontWeights.Normal };
        var chip = new Button { Style = (Style)FindResource("XlChip"), Content = text, ToolTip = name, MaxWidth = maxWidth };
        if (selected) chip.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
        AutomationProperties.SetName(chip, name);
        AutomationProperties.SetAutomationId(chip, id);
        AutomationProperties.SetItemStatus(chip, selected ? "선택됨" : "");
        chip.Click += (_, _) => click();
        return chip;
    }

    private void PaintXLNavigation()
    {
        choosingXL = true;
        try
        {
            XlProfiles.Items.Clear();
            if (state != null)
            {
                var active = store.ActiveProfile(state);
                foreach (var (id, name) in store.Profiles(state))
                {
                    var choice = new ComboBoxItem { Tag = id, Content = name, ToolTip = name };
                    XlProfiles.Items.Add(choice);
                    if (id == active) XlProfiles.SelectedItem = choice;
                }
            }
            XlProfiles.IsEnabled = ProfileMenu.IsEnabled = state != null;
        }
        finally { choosingXL = false; }
        FitXL();
    }

    private void PaintPages()
    {
        var chipHadFocus = PageChips.IsKeyboardFocusWithin;
        PageChips.Children.Clear();
        PageCounter.Text = $"{Math.Max(0, Pages.SelectedIndex + 1)} / {Pages.Items.Count}";
        PageCounter.ToolTip = $"현재 {Pages.SelectedIndex + 1}페이지, 총 {Pages.Items.Count}페이지 · Page Up, Page Down 또는 휠로 이동";
        AutomationProperties.SetName(PageCounter, PageCounter.ToolTip as string);
        var count = state?.Pages.Count ?? 0;
        var room = Math.Max(105, ActualWidth - (editing ? 260 : 186));
        var asChips = count > 0 && count <= Math.Clamp((int)(room / 71), 1, 5);
        PageChips.Visibility = asChips ? Visibility.Visible : Visibility.Collapsed;
        Pages.Visibility = asChips ? Visibility.Collapsed : Visibility.Visible;
        if (!asChips || state == null) { if (chipHadFocus) Pages.Focus(); return; }
        foreach (var page in state.Pages)
        {
            var selected = page.Id == state.ActivePageId;
            var caption = showPageName ? page.Name : $"{PageChips.Children.Count + 1}";
            var chip = Chip(caption, $"{caption} 페이지{(selected ? " · 선택됨" : "")}", $"GeuttunXLPage-{page.Id}", selected,
                () => { if (Page?.Id != page.Id) SelectPageFromView(page.Id); }, Math.Min(155, room / count));
            PageChips.Children.Add(chip);
            if (selected && chipHadFocus) chip.Focus();
        }
    }

    private void SelectPageFromView(string id)
    {
        var target = state?.Pages.FindIndex(p => p.Id == id) ?? -1;
        var message = state == null || target < 0 ? "" : showPageName
            ? $"✓ {state.Pages[target].Name} · {target + 1}/{state.Pages.Count} 페이지"
            : $"✓ {target + 1}/{state.Pages.Count} 페이지";
        ChangeLayout(() => store.SelectPage(id), message, page: id);
    }

    private void ReadScreens()
    {
        try
        {
            screens = launcher.Displays().Where(s => !string.IsNullOrWhiteSpace(s.Id))
                .DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
                .Select(s => new ScreenChoice(s.Id, s.Label, s.Primary)).ToArray();
            screenReadFailed = false;
        }
        catch (Exception e) when (ExpectedError(e) || e is System.ComponentModel.Win32Exception)
        {
            screens = [];
            screenReadFailed = true;
        }
    }

    private IEnumerable<ScreenChoice> ScreenChoices()
    {
        yield return new(null, "자동");
        foreach (var screen in screens) yield return screen;
        if (state?.SelectedMonitorId is { } id && !screens.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)))
            yield return new(id, "선택한 화면", Missing: true);
    }

    private void PaintScreens()
    {
        var hadFocus = MonitorChips.IsKeyboardFocusWithin;
        var choices = ScreenChoices().ToArray();
        var selectedId = state?.SelectedMonitorId;
        var missing = choices.Any(s => s.Missing);
        var notice = missing ? (screenReadFailed ? "! 화면 확인 필요" : "! 화면 분리됨") : screenReadFailed ? "! 화면 확인 필요" : "";
        var oldNotice = ScreenNotice.Text;
        ScreenNotice.Text = notice;
        var help = screenReadFailed ? "연결된 화면을 확인할 수 없습니다. Windows 디스플레이 설정을 확인하세요."
            : missing ? "저장한 화면이 연결되지 않았습니다. 화면을 다시 연결하거나 자동 또는 다른 화면을 선택하세요."
            : "자동은 앱·폴더·웹을 XL 화면에서 엽니다. 그뚠뎃 위젯은 기존 배치를 유지합니다.";
        ScreenNotice.ToolTip = help;
        AutomationProperties.SetName(ScreenNotice, notice.Length > 0 ? help : "");
        ScreenNotice.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MonitorRow.ToolTip = help;
        if (oldNotice != notice && notice.Length > 0)
            UIElementAutomationPeer.FromElement(ScreenNotice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        var room = Math.Max(88, ActualWidth - (missing || screenReadFailed ? 185 : 105));
        var asChips = choices.Length <= Math.Clamp((int)(room / 91), 1, 6);
        MonitorChips.Visibility = asChips ? Visibility.Visible : Visibility.Collapsed;
        MonitorChoices.Visibility = asChips ? Visibility.Collapsed : Visibility.Visible;
        choosingXL = true;
        try
        {
            MonitorChips.Children.Clear(); MonitorChoices.Items.Clear();
            MonitorRow.IsEnabled = state != null;
            foreach (var screen in choices)
            {
                var selected = string.Equals(screen.Id, selectedId, StringComparison.OrdinalIgnoreCase);
                var description = screen.Label + (screen.Primary ? " · 주 화면" : "") + (screen.Missing ? " · 연결되지 않음" : "") +
                    (selected ? " · 선택됨" : "");
                var choice = new ComboBoxItem { Content = screen.Label + (screen.Missing ? " (분리됨)" : ""), Tag = screen,
                    IsEnabled = !screen.Missing, ToolTip = description };
                AutomationProperties.SetName(choice, description);
                MonitorChoices.Items.Add(choice);
                if (selected) MonitorChoices.SelectedItem = choice;
                if (!asChips) continue;
                var chip = Chip(screen.Label, $"실행 화면 {description}", "GeuttunXLMonitor-" + (screen.Id ?? "auto"), selected,
                    () => SelectScreen(screen), Math.Min(180, room / choices.Length));
                chip.IsEnabled = !screen.Missing;
                MonitorChips.Children.Add(chip);
                if (selected && hadFocus && !screen.Missing) chip.Focus();
            }
        }
        finally { choosingXL = false; }
        if (!asChips && hadFocus) MonitorChoices.Focus();
    }

    private void SelectScreen(ScreenChoice target)
    {
        if (target.Missing || state == null || !current() ||
            string.Equals(state.SelectedMonitorId, target.Id, StringComparison.OrdinalIgnoreCase)) return;
        ApplyDeckChange(() => store.SetMonitor(target.Id), "✓ 실행 화면 · " + target.Label);
    }

    private void ShowProfileMenu()
    {
        if (!current() || state == null || Window.GetWindow(this) is not { } owner) return;
        var profiles = store.Profiles(state);
        var id = store.ActiveProfile(state);
        var name = profiles.First(p => p.Id == id).Name;
        var menu = new ContextMenu { PlacementTarget = ProfileMenu, Placement = PlacementMode.Bottom };
        void Name(string title, string initial, Func<string, GeuttunDeckState> save, bool changesProfile = false)
        {
            if (!current() || changesProfile && !ResolveUnsavedDraft()) return;
            if (ShowEditorDialog(() => GeuttunDeckEditor.PageName(owner, title, initial, value =>
            {
                if (!current() || store.ActiveProfile(store.Read()) != id) throw new InvalidOperationException("프로필 또는 계정이 바뀌었습니다.");
                state = save(value);
            }, "프로필 이름")) && current())
            {
                moving = null;
                Display();
                Say("✓ 프로필을 저장했습니다.");
            }
        }
        AddMenuItem(menu, "프로필 추가…", () => Name("프로필 추가", "", store.AddProfile, changesProfile: true), profiles.Count < GeuttunDeckStore.MaxProfiles);
        AddMenuItem(menu, "빠른 작업 추가", () =>
        {
            if (current()) ChangeLayout(() => GeuttunXLStarter.Add(store), "✓ Windows · 브라우저 · OBS 빠른 작업을 새 프로필에 추가했습니다.");
        }, profiles.Count < GeuttunDeckStore.MaxProfiles);
        AddMenuItem(menu, "현재 프로필 복제…", () => Name("프로필 복제", (name.Length > 28 ? name[..28] : name) + " 복사", value => store.DuplicateProfile(id, value), changesProfile: true), profiles.Count < GeuttunDeckStore.MaxProfiles);
        AddMenuItem(menu, "프로필 이름 변경…", () => Name("프로필 이름 변경", name, value => store.RenameProfile(id, value)));
        menu.Items.Add(new Separator());
        if (ImportProfileRequested != null) AddMenuItem(menu, "프로필 가져오기…", () => { if (current()) ImportProfileRequested?.Invoke(); });
        if (ExportProfileRequested != null) AddMenuItem(menu, "현재 프로필 내보내기…", () => { if (current()) ExportProfileRequested?.Invoke(); });
        AddMenuItem(menu, "이전 배치 복원…", () => _ = ChooseSnapshot(owner));
        menu.Items.Add(new Separator());
        AddMenuItem(menu, "프로필 삭제…", () =>
        {
            if (current() && MessageBox.Show(owner, $"‘{name}’ 프로필과 안에 있는 페이지 및 키를 삭제할까요?", "프로필 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes && current())
                ChangeLayout(() => store.RemoveProfile(id), "✓ 프로필을 삭제했습니다.");
        }, profiles.Count > 1);
        menu.IsOpen = true;
    }

    private async Task ChooseSnapshot(Window owner)
    {
        bool Available() => IsLoaded && IsVisible && current() && ReferenceEquals(Window.GetWindow(this), owner);
        if (choosingSnapshot || !Available()) return;
        choosingSnapshot = true;
        try
        {
            // Every profile a snapshot holds can come back, not only the one active when it was taken.
            var snapshots = await Task.Run(() => store.ListSnapshots(includeInactiveProfiles: true));
            if (!Available()) return;
            if (snapshots.Count == 0)
            {
                Say("복원할 이전 XL 배치가 없습니다.");
                return;
            }

            var dialog = new ProPigWindow("이전 배치 복원", 452, 408)
            {
                Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 14)
            };
            var layout = new DockPanel { Margin = new Thickness(14) };
            var choices = new ListBox();
            AutomationProperties.SetName(choices, "이전 배치 목록");
            foreach (var snapshot in snapshots)
                choices.Items.Add(new ListBoxItem { Tag = snapshot, Content = $"{snapshot.LocalTime} · ‘{snapshot.ProfileName}’{(snapshot.IsActive ? " (사용 중이던 프로필)" : "")} · {snapshot.Counts}" });
            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "취소", IsCancel = true, Margin = new Thickness(0, 0, 6, 0) };
            cancel.SetResourceReference(StyleProperty, "HabitButton");
            var restore = new Button { Content = "새 프로필로 복원", IsDefault = true };
            restore.SetResourceReference(StyleProperty, "HabitPrimaryButton");
            restore.Click += (_, _) => dialog.DialogResult = true;
            actions.Children.Add(cancel);
            actions.Children.Add(restore);
            footer.Children.Add(preview);
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(choices);
            dialog.Content = layout;
            choices.SelectionChanged += (_, _) =>
            {
                if (choices.SelectedItem is not ListBoxItem { Tag: GeuttunDeckSnapshot selected }) return;
                preview.Text = $"‘{selected.ProfileName}’ · {selected.Counts} → ‘{selected.RestoredName}’";
                UIElementAutomationPeer.FromElement(preview)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            };
            choices.SelectedIndex = 0;
            dialog.Loaded += (_, _) => (choices.SelectedItem as ListBoxItem)?.Focus();
            if (dialog.ShowDialog() == true && Available() && choices.SelectedItem is ListBoxItem { Tag: GeuttunDeckSnapshot snapshotToRestore })
                ChangeLayout(() => store.RestoreSnapshot(snapshotToRestore, snapshotToRestore.ProfileId), $"✓ ‘{snapshotToRestore.RestoredName}’ 프로필로 복원했습니다.");
        }
        catch (Exception error) when (RegistrationError(error))
        {
            if (Available()) Say("! " + ErrorText(error), warning: true);
        }
        finally { choosingSnapshot = false; }
    }
}
