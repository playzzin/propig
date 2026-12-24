using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private sealed record ScreenChoice(string? Id, string Label, bool Primary = false);
    private static readonly ScreenChoice AutomaticScreen = new(null, "자동");
    private ScreenChoice[] screenChoices = [AutomaticScreen];
    private double[]? screenWidths;
    private double receiptWidth;
    private (ScreenChoice[] Choices, string? Selected, int Columns, bool Compact, bool Classic)? screenButtons;
    private bool screenReadFailed;
    private bool screensExpanded;
    private bool choosingSnapshot;

    internal IGeuttunDeckForegroundSource AutoProfilesSource { get; init; } = new GeuttunDeckWindowsForegroundSource();
    private GeuttunDeckAutoProfiles? autoProfiles;
    private readonly DispatcherTimer autoProfileFeedback = new() { Interval = TimeSpan.FromSeconds(3) };
    private string? autoProfileMessage;

    // ConfigureXL registers the deck's page gestures here. Inspector keys stay on their WPF input route.
    private new event KeyEventHandler? PreviewKeyDown;

    private void ConfigureXLNavigation()
    {
        ConfigureXL();
        ScreenToggle.Click += (_, _) => ShowScreens(!screensExpanded);
        MonitorViewport.PreviewMouseWheel += (_, e) =>
        {
            // Scrolling a crowded tool column must never change the selected display.
            if (!sideTools || MonitorViewport.ScrollableHeight <= 0 || e.Delta == 0) return;
            MonitorViewport.ScrollToVerticalOffset(MonitorViewport.VerticalOffset - e.Delta * .4);
            e.Handled = true;
        };
        base.PreviewKeyDown += (sender, e) =>
        {
            if (!editorDialogOpen && !InspectorOwnsInput(e.OriginalSource as DependencyObject))
                PreviewKeyDown?.Invoke(sender, e);
        };

        Loaded += (_, _) =>
        {
            autoProfiles?.Disconnect();
            autoProfiles = new(Dispatcher, store, AutoProfilesSource, () => IsLoaded && current(), AutoProfileSwitchBlocked,
                ApplyAutomaticProfile, error => { if (IsLoaded) Say("! " + ErrorText(error), warning: true); });
        };
        Unloaded += (_, _) =>
        {
            if (ProfileMenu.ContextMenu is { } menu) menu.IsOpen = false;
            autoProfiles?.Disconnect();
            autoProfiles = null;
            autoProfileFeedback.Stop();
            autoProfileMessage = null;
        };
        IsVisibleChanged += (_, _) => autoProfiles?.Refresh(state);
        autoProfileFeedback.Tick += (_, _) =>
        {
            autoProfileFeedback.Stop();
            if (IsLoaded && Feedback.Text == autoProfileMessage)
            {
                // Return to the usual hint without a second live-region announcement.
                var hint = RestingStatus();
                Feedback.Text = hint;
                Feedback.ToolTip = hint;
                FitStatusText();
                SyncFooter();
            }
            autoProfileMessage = null;
        };
    }


    private bool AutoProfileSwitchBlocked() =>
        editing || editorDialogOpen || RegistrationInProgress ||
        launching || skydivePress != null || HasMultiSelection || choosingSnapshot || choosingBackground ||
        IsXLDropDownOpen ||
        ProfileMenu.ContextMenu?.IsOpen == true || buttons.Any(button => button.ContextMenu?.IsOpen == true) ||
        InputManager.Current.IsInMenuMode || Mouse.Captured is MenuBase or MenuItem || ComponentDispatcher.IsThreadModal ||
        (Window.GetWindow(this) is { } owner && GeuttunDeckWindowsForegroundSource.IsDisabledOwner(new WindowInteropHelper(owner).Handle));

    private void ApplyAutomaticProfile(GeuttunDeckState updated, GeuttunDeckApp app)
    {
        state = updated;
        moving = null;
        Display();
        var active = store.ActiveProfile(updated);
        var name = store.Profiles(updated).First(profile => profile.Id == active).Name;
        var message = $"{app.Name} 앱 → ‘{name}’ 프로필";
        // Keep a warning (for example from a key run) in place; the profile box already shows the new profile.
        if (feedbackWarning && Feedback.Text.Length > 0) return;
        // Announce only while the user is in this window, not over the app that just came to the front.
        if (Feedback.Text != message) Say(message, announce: Window.GetWindow(this)?.IsActive == true);
        autoProfileMessage = message;
        autoProfileFeedback.Stop();
        autoProfileFeedback.Start();
    }

    // The profile selector wires this callback in ConfigureXL.
    private void Change(Func<GeuttunDeckState> selectProfile) =>
        ChangeLayout(selectProfile, "");

    internal event Action? ImportProfileRequested;
    internal event Action? ExportProfileRequested;
    internal void ReloadProfiles() { if (current()) LoadState(); }
    internal void ShowProfileStatus(string message) { if (current()) Say(message, message.StartsWith('!')); }

    private bool SingleProfile => state is { } loaded && (loaded.Profiles?.Count ?? 1) == 1;
    private bool sideTools;
    private bool SingleRow => !sideTools && !appearance.Classic && (editing
        ? SingleProfile && ActualWidth >= 620
        : ActualWidth >= 580 || SingleProfile && ActualWidth >= 360);
    private double ProfileWidth => ProfileRail.Visibility != Visibility.Visible ? 0 :
        (ActualWidth >= 900 && state != null && store.Profiles(state).Count >= 3 ? 310 : 166)
        + Math.Max(touchTarget - 27, 0) + Math.Max(touchTarget - 25, 0);

    private double touchTarget;
    private (Control Control, double Width, double Height)[]? regularTargets;

    private void FitTouchTargets(double target)
    {
        if (target == touchTarget) return;
        // Fixed-width profile and settings controls can still be smaller than a fingertip
        // after scaling the surrounding grid. Restore their normal minima off the panel.
        regularTargets ??= new Control[] { XlProfiles, ProfileMenu, NewProfile, ImagePage, ClipPage, FindKey, Edit, ModelPitch,
                ScreenToggle, DeckTools, UndoNotice, Pages, Previous, Next, PageMenu, WelcomeLink, WelcomeClose, GroupParent, GroupExit }
            .Select(control => (control, control.MinWidth, control.MinHeight)).ToArray();
        foreach (var (control, width, height) in regularTargets)
        {
            control.MinWidth = Math.Max(width, target);
            control.MinHeight = Math.Max(height, target);
        }
        touchTarget = target;
        screenButtons = null;
    }

    private void UpdateProfileVisibility()
    {
        // Pages belong to a profile even when the user has no other profile to switch to.
        bool switchable = !InWidgetSettings && state != null && store.Profiles(state).Count > 1;
        ProfileRail.Visibility = switchable ? Visibility.Visible : Visibility.Collapsed;
        ProfileLabel.Visibility = switchable && !sideTools && !SingleRow && ActualWidth >= 430 ? Visibility.Visible : Visibility.Collapsed;
    }

    // A 720-pixel touch display can lose another row to the taskbar and window header.
    // Move the tools beside the keys so neither a receipt nor F1 changes their hit areas.
    private void FitToolColumn(bool side)
    {
        if (sideTools == side) return;
        sideTools = side;
        screenButtons = null;
        ToolColumn.Width = new GridLength(side ? 480 : 0);
        int tools = side ? 1 : 0;
        Grid.SetColumn(XlHeader, tools);
        Grid.SetColumn(PageActions, tools);
        Grid.SetColumn(MonitorViewport, tools);
        Grid.SetRow(DeckWorkArea, side ? 0 : 3);
        Grid.SetRowSpan(DeckWorkArea, side ? 5 : 1);
        Grid.SetRow(MonitorViewport, side ? 3 : 4);
        MonitorViewport.VerticalScrollBarVisibility = side ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        MonitorViewport.PanningMode = side ? PanningMode.VerticalOnly : PanningMode.None;
        MonitorViewport.VerticalAlignment = side ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        Welcome.Margin = side ? new Thickness(5, 1, 5, 2) : new Thickness(5, 1, 5, 6);
        Welcome.Padding = side ? new Thickness(10, 2, 6, 2) : new Thickness(10, 6, 6, 6);
    }

    private void FitXL()
    {
        FitStatusText();
        // Large horizontal touch panels need larger navigation targets, without changing the key numbers.
        var touch = !editing && !InWidgetSettings && ActualHeight >= 256 && ActualWidth >= 1200 && ActualWidth >= 2.65 * ActualHeight;
        FitToolColumn(touch && ActualHeight < 480);
        double zoom = touch ? Math.Clamp(Math.Min(ActualHeight / 480, ActualWidth / 1450), 1, 1.48) : 1;
        if (!touch && !editing && !InWidgetSettings && host?.IsDeckFullscreen == true)
            zoom = Math.Clamp(Math.Min(ActualWidth / 1160, ActualHeight / 680), 1, 2.5);
        if(Math.Abs(Layout.LayoutTransform.Value.M11-zoom)>.01)
            Layout.LayoutTransform=zoom==1 ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(zoom,zoom);
        FitTouchTargets(touch ? Math.Ceiling(45 / Layout.LayoutTransform.Value.M11) : 0);
        FitWelcome();
        MonitorRow.MaxWidth = touch ? 1200 : double.PositiveInfinity;
        // The 200% setting on a 720-pixel panel leaves 360 DIPs. Trim decorative gaps
        // first, keeping five complete rows and both sets of touch controls usable.
        bool shortPanel = touch && ActualHeight < 400;
        Layout.Margin = shortPanel ? new Thickness(8, 2, 8, 3) : new Thickness(8, 3, 8, 6);
        XlHeader.Margin = shortPanel ? new Thickness(5, 1, 5, 2) : new Thickness(5, 2, 5, 5);
        MonitorRow.Margin = shortPanel ? new Thickness(11, 4, 5, 1) : new Thickness(11, 7, 5, 2);
        if (Gathered) FitRunKeys();
        var roomy = ActualWidth >= 430 && !SingleRow;
        UpdateProfileVisibility();
        FitShelfTabs();
        ProfileRail.Width = SingleRow ? ProfileWidth : double.NaN;
        ProfileRail.HorizontalAlignment = SingleRow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        Grid.SetRow(XlPager, SingleRow ? 0 : 1);
        Grid.SetColumn(XlPager, SingleRow ? 1 : 0);
        Grid.SetColumnSpan(XlPager, SingleRow ? 1 : 4);
        XlPager.Margin = SingleRow ? new Thickness(ProfileWidth > 0 ? ProfileWidth + 8 : 0,0,0,0) : sideTools ? new Thickness(0,2,0,0) : new Thickness(0,3,0,2);
        DeckTools.Visibility = InWidgetSettings ? Visibility.Collapsed : Visibility.Visible;
        FindKey.Visibility = InWidgetSettings ? Visibility.Collapsed : Visibility.Visible;
        FindKey.IsEnabled = state != null;
        FindLabel.Visibility = !sideTools && ActualWidth >= 700 ? Visibility.Visible : Visibility.Collapsed;
        FindHotkey.Visibility = !sideTools && ActualWidth >= 900 ? Visibility.Visible : Visibility.Collapsed;
        GridSymbol.Visibility = !sideTools && ActualWidth >= 380 ? Visibility.Visible : Visibility.Collapsed;
        ModelPitch.Visibility = InWidgetSettings ? Visibility.Collapsed : Visibility.Visible;
        PageLabel.Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
        DeckBody.Margin = new Thickness(shortPanel || ActualWidth < 400 || ActualHeight < 255 ? 1 : 2);
        PaintProfiles();
        PaintPages();
        PaintScreens();
    }

    private Button Chip(string caption, string name, string id, bool selected, Action click, double maxWidth)
    {
        var monitor = id.StartsWith("GeuttunXLMonitor-", StringComparison.Ordinal);
        var text = new TextBlock { Text = (selected && !monitor && (editing || appearance.Classic || SystemParameters.HighContrast) ? "✓ " : "") + caption, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            FontWeight = selected ? FontWeights.Bold : FontWeights.Normal };
        var chip = new Button { Style = (Style)FindResource("XlNavigation"), ToolTip = name, MaxWidth = maxWidth };
        if (touchTarget > 0)
        {
            chip.MinHeight = touchTarget;
            chip.MinWidth = Math.Min(maxWidth, touchTarget);
        }
        if (monitor && selected)
        {
            // Keep the same hit target and caption width, including in high contrast.
            text.TextDecorations = TextDecorations.Underline;
        }
        else if (!editing && !appearance.Classic && !SystemParameters.HighContrast)
        {
            if (id.StartsWith("GeuttunXLProfile-", StringComparison.Ordinal) && selected && maxWidth >= 85)
            {
                var profile = new DockPanel();
                var person = new System.Windows.Shapes.Path
                {
                    Data = System.Windows.Media.Geometry.Parse("M7,1 A3,3 0 1 1 6.99,1 M1,14 C1,7 13,7 13,14"),
                    Stretch = System.Windows.Media.Stretch.Uniform, StrokeThickness = 1.4,
                    Width = 12, Height = 14, Margin = new Thickness(0,0,6,0), VerticalAlignment = VerticalAlignment.Center
                };
                person.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "HabitText");
                profile.Children.Add(person);
                profile.Children.Add(text);
                chip.Content = profile;
            }
            if (id.StartsWith("GeuttunXLPage-", StringComparison.Ordinal))
            {
                text.FontSize = 12.5;
                if (selected)
                {
                    var label = new Grid { Margin = new Thickness(0,1,0,0) };
                    label.Children.Add(text);
                    var marker = new Border { Height = 2, Width = 13, CornerRadius = new(1),
                        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0,0,0,-3) };
                    marker.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushAccent");
                    label.Children.Add(marker);
                    chip.Content = label;
                }
            }
        }
        chip.Content ??= text;
        if (selected)
        {
            chip.SetResourceReference(BackgroundProperty, editing || appearance.Classic
                ? "GeuttunBrushChromeChoiceSelected" : "DeckLauncherSelected");
        }
        AutomationProperties.SetName(chip, name);
        AutomationProperties.SetAutomationId(chip, id);
        AutomationProperties.SetItemStatus(chip, selected ? "선택됨" : "");
        chip.Click += (_, _) => { if (chip.Parent != null && chip.IsEnabled) click(); };
        return chip;
    }

    private void PaintXLNavigation()
    {
        autoProfiles?.Refresh(state);
        choosingXL = true;
        try
        {
            SyncSelector(XlProfiles, state == null ? [] : store.Profiles(state).Select(p => (p.Id, p.Name)),
                state == null ? null : store.ActiveProfile(state), profile: true);
            XlProfiles.IsEnabled = ProfileMenu.IsEnabled = state != null;
        }
        finally { choosingXL = false; }
        FitXL();
    }

    private void PaintProfiles()
    {
        if (InWidgetSettings || !IsLoaded) return;
        bool hadFocus = ProfileChips.IsKeyboardFocusWithin;
        ProfileChips.Children.Clear();
        XlProfiles.Visibility = Visibility.Collapsed;
        NewProfile.IsEnabled = false;
        NewProfile.Visibility = Visibility.Collapsed;
        if (state == null || ProfileRail.Visibility != Visibility.Visible) return;
        var profiles = store.Profiles(state);
        if (profiles.Count == 0) return;
        var active = store.ActiveProfile(state);
        int index = Math.Max(0, profiles.ToList().FindIndex(p => p.Id == active));
        // Only the overflow arrow uses the full list. The selected profile stays a direct button.
        double room = ProfileRail.ActualWidth;
        bool add = !sideTools && !SingleRow && room >= 160 && profiles.Count < GeuttunDeckStore.MaxProfiles;
        NewProfile.IsEnabled = add;
        NewProfile.Visibility = add ? Visibility.Visible : Visibility.Collapsed;
        room = Math.Max(0, room - (add ? 2 : 1) * (Math.Max(27, touchTarget) + 3));
        bool overflow = profiles.Count > 1 && (sideTools || room < profiles.Count * 90);
        XlProfiles.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (overflow) room = Math.Max(0, room - Math.Max(25, touchTarget) - 4);
        int count = sideTools ? 1 : overflow ? Math.Clamp((int)(room / 90), 1, profiles.Count) : profiles.Count;
        int start = Math.Clamp(index - count / 2, 0, profiles.Count - count);
        // The active chip also carries an 18 DIP profile icon. Reserve its space before sharing the rest.
        int icon = !editing && !appearance.Classic && !SystemParameters.HighContrast && room / count >= 89 ? 18 : 0;
        int width = (int)Math.Clamp((room - icon) / count - 4, 1, 154);
        for (int i = start; i < start + count; i++)
        {
            var (id, name) = profiles[i];
            bool selected = id == active;
            var chip = Chip(name, $"{name} 프로필", "GeuttunXLProfile-" + id, selected, () =>
            {
                if (selected && overflow && current() && state != null && store.ActiveProfile(state) == id)
                {
                    XlProfiles.IsDropDownOpen = true;
                    return;
                }
                if (!current() || state == null || store.ActiveProfile(state) == id ||
                    !store.Profiles(state).Any(p => p.Id == id)) return;
                Change(() => store.SelectProfile(id));
            }, selected ? Math.Min(width + icon, 154) : width);
            chip.Tag = id;
            chip.PreviewMouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                ShowProfileCommands(chip, id);
            };
            chip.ToolTip = selected && overflow ? $"{name} · 눌러서 프로필 전환" : $"{name} · 오른쪽 클릭으로 프로필 복사·붙여넣기";
            ProfileChips.Children.Add(chip);
            if (selected && hadFocus) chip.Focus();
        }
    }

    private void PaintPages()
    {
        var chipHadFocus = PageChips.IsKeyboardFocusWithin;
        PageChips.Children.Clear();
        PageCounter.Text = $"{Math.Max(0, Pages.SelectedIndex + 1)} / {Pages.Items.Count}";
        PageCounter.ToolTip = $"현재 {Pages.SelectedIndex + 1}페이지, 총 {Pages.Items.Count}페이지 · Page Up, Page Down 또는 휠로 이동";
        AutomationProperties.SetName(PageCounter, PageCounter.ToolTip as string);
        var pages = state != null ? GeuttunDeckStore.VisiblePages(state) : [];
        var count = pages.Count;
        // The single-row pager is already measured after the profile rail, search and edit controls.
        var room = SingleRow ? Math.Max(0, XlPager.ActualWidth - (editing ? 152 : 0))
            : Math.Max(105, (sideTools ? ToolColumn.Width.Value : ActualWidth) - (editing ? 260 : 186));
        var minChip = SingleRow ? (ProfileWidth == 0 ? 43 : 61) : 71;
        var asChips = count > 0 && count <= Math.Clamp((int)(room / minChip), 1, SingleRow ? 8 : 5);
        PageCounter.Visibility = !SingleRow && !asChips && count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Previous.Visibility = Next.Visibility = count > 1 && (editing || !SingleRow) ? Visibility.Visible : Visibility.Collapsed;
        PageChips.Visibility = asChips ? Visibility.Visible : Visibility.Collapsed;
        Pages.Visibility = asChips ? Visibility.Collapsed : Visibility.Visible;
        if (!asChips || state == null) { if (chipHadFocus) Pages.Focus(); return; }
        var ownerId = GeuttunDeckStore.GroupOwner(state, state.ActivePageId)?.Page.Id;
        foreach (var page in pages)
        {
            var selected = page.Id == (ownerId ?? state.ActivePageId);
            var caption = showPageName ? page.Name : $"{PageChips.Children.Count + 1}";
            var chip = Chip(caption, $"{caption} 페이지{(selected ? " · 선택됨" : "")}", $"GeuttunXLPage-{page.Id}", selected,
                () => { if (Page?.Id != page.Id) SelectPageFromView(page.Id); }, Math.Clamp(room / count - 3, 1, 155));
            if (SingleRow && room / count < 61) chip.Padding = new Thickness(2,3,2,3);
            EnablePageDrop(chip, page);
            PageChips.Children.Add(chip);
            if (selected && chipHadFocus) chip.Focus();
        }
    }

    private void SelectPageFromView(string id)
    {
        var pages = state != null ? GeuttunDeckStore.VisiblePages(state) : [];
        var target = pages.FindIndex(p => p.Id == id);
        if (target < 0) return;
        ChangeLayout(() => store.SelectPage(id), "");
    }

    private void ReadScreens()
    {
        screenWidths = null;
        try
        {
            screenChoices = launcher.Displays().Where(s => !string.IsNullOrWhiteSpace(s.Id))
                .DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
                .Select(s => new ScreenChoice(s.Id, s.Label, s.Primary)).Prepend(AutomaticScreen).ToArray();
            screenReadFailed = false;
        }
        catch (Exception e) when (ExpectedError(e) || e is System.ComponentModel.Win32Exception)
        {
            screenChoices = [AutomaticScreen];
            screenReadFailed = true;
        }
    }

    private void PaintScreens()
    {
        var missing = state?.SelectedMonitorId is { } id &&
            !screenChoices.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        var notice = missing ? (screenReadFailed ? "! 화면 확인 필요" : "! 화면 분리됨") : screenReadFailed ? "! 화면 확인 필요" : "";
        var oldNotice = ScreenNotice.Text;
        ScreenNotice.Text = notice;
        var help = screenReadFailed ? "연결된 화면을 확인할 수 없습니다. Windows 디스플레이 설정을 확인하세요."
            : missing ? "저장한 화면이 연결되지 않았습니다. 화면을 다시 연결하거나 자동 또는 다른 화면을 선택하세요."
            : "자동은 앱·폴더·웹을 그뚠뎃이 있는 화면에서 엽니다. 위젯은 기존 배치를 유지합니다.";
        ScreenNotice.ToolTip = help;
        AutomationProperties.SetName(ScreenNotice, notice.Length > 0 ? help : "");
        ScreenNotice.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MonitorRow.ToolTip = help;
        if (oldNotice != notice && notice.Length > 0)
            UIElementAutomationPeer.FromElement(ScreenNotice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        MonitorRow.IsEnabled = state != null;
        var selected = screenChoices.FirstOrDefault(s => string.Equals(s.Id, state?.SelectedMonitorId, StringComparison.OrdinalIgnoreCase));
        string name = selected?.Label ?? "연결 확인";
        bool expanded = screensExpanded || editing;
        MonitorChips.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        ScreenArrow.Text = expanded ? "\uE70E" : "\uE70D";
        ScreenArrow.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        ScreenToggle.IsEnabled = !editing;
        MonitorLabel.Visibility = expanded && (sideTools || ActualWidth < 470) && screenChoices.Length > 4
            ? Visibility.Collapsed : Visibility.Visible;
        MonitorLabel.Text = expanded ? sideTools || ActualWidth < 540 ? "화면" : "실행 화면"
            : ActualWidth < 540 ? name : "실행 화면   " + name;
        var info = $"실행 화면 {name} · " + (editing ? "화면 선택" : expanded ? "목록 접기" : "화면 선택 펼치기");
        ScreenToggle.ToolTip = info;
        AutomationProperties.SetName(ScreenToggle, info);
        AutomationProperties.SetItemStatus(ScreenToggle, expanded ? "펼침" : "접힘");
        PaintScreenButtons();
    }

    internal void ShowScreens(bool expanded)
    {
        if (!IsLoaded || !current() || state == null || ShelfOpen) return;
        screensExpanded = expanded;
        PaintScreens();
        if (expanded)
        {
            var active = MonitorChips.Children.OfType<Button>().FirstOrDefault(b => AutomationProperties.GetItemStatus(b) == "선택됨");
            (active ?? MonitorChips.Children.OfType<Button>().FirstOrDefault())?.Focus();
        }
        else ScreenToggle.Focus();
    }

    private void MeasureScreenLabels()
    {
        // A short label such as “자동” can share space with “5 · 아래 오른쪽”.
        // Measure only when the display list changes, never on each frame or tap.
        var sample = new TextBlock { FontFamily = MonitorLabel.FontFamily,
            FontSize = MonitorLabel.FontSize, FontWeight = FontWeights.Bold };
        double WidthOf(string caption)
        {
            sample.Text = caption;
            sample.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(sample.DesiredSize.Width);
        }
        screenWidths = screenChoices.Select(screen => Math.Clamp(WidthOf(screen.Label) + 20, 52, 128)).ToArray();
        sample.FontFamily = LayoutNoticeText.FontFamily;
        sample.FontWeight = LayoutNoticeText.FontWeight;
        sample.FontSize = LayoutNoticeText.FontSize;
        var label = WidthOf("50번 키를 등록했어요 ·");
        sample.FontFamily = UndoNotice.FontFamily;
        sample.FontWeight = UndoNotice.FontWeight;
        sample.FontSize = UndoNotice.FontSize;
        receiptWidth = Math.Max(230, label + WidthOf("실행 취소") + 48);
    }

    private void PaintScreenButtons()
    {
        // Measure the space left by the two tool buttons, including touch/fullscreen scaling.
        // Never replace the controls with a list or select a different screen during a resize.
        double width = MonitorSpace.ActualWidth;
        if (width <= 0) return;
        var choices = screenChoices;
        // Reserve a stable space for the receipt before a command starts. Do not shrink
        // screen targets or turn full screen names into numbers just to show a receipt.
        if (screenWidths == null) MeasureScreenLabels();
        var preferred = screenWidths!;
        double allNames = preferred.Sum();
        bool compact = width < allNames;
        var budget = MonitorChips.Visibility != Visibility.Visible ? 0 :
            compact ? Math.Max(44, touchTarget + 2) * choices.Length : allNames;
        var space = Math.Floor(width - budget);
        inlineStatusWidth = !sideTools && space >= receiptWidth ? Math.Min(Math.Max(receiptWidth, 314), space) : 0;
        FitActionStatus();
        width -= inlineStatusWidth;
        int perRow = Math.Clamp((int)(width / Math.Max(32, touchTarget + 2)), 1, choices.Length);
        // Keep full screen names on two rows if there is room for a receipt as well.
        double spaceForScreens = ActualHeight - (shortcutsVisible ? 64 : 0) - (Page is { IsGroup: true } ? 50 : 0);
        if (sideTools && choices.Length > 4 && spaceForScreens >= 256)
            perRow = Math.Min(perRow, (choices.Length + 1) / 2);
        int rows = (choices.Length + perRow - 1) / perRow;
        int columns = (choices.Length + rows - 1) / rows;
        double LabelWidth(int column)
        {
            double size = preferred[column];
            for (int i = column + columns; i < choices.Length; i += columns)
                size = Math.Max(size, preferred[i]);
            return size;
        }
        if (sideTools && rows > 1)
        {
            // A column must fit the widest label in any of its rows.
            double labels = 0;
            for (int i = 0; i < columns; i++) labels += LabelWidth(i);
            compact = width < labels;
        }
        MonitorChips.Width = sideTools ? width : Math.Min(width, Math.Max(columns * 110, compact ? 0 : allNames));
        var next = (choices, state?.SelectedMonitorId, columns, compact, editing || appearance.Classic);
        if (screenButtons == next) return;
        screenButtons = next;
        bool hadFocus = MonitorChips.IsKeyboardFocusWithin;
        MonitorChips.Children.Clear();
        MonitorChips.ColumnDefinitions.Clear();
        MonitorChips.RowDefinitions.Clear();
        for (var column = 0; column < columns; ++column)
            MonitorChips.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = compact ? 0 : LabelWidth(column) });
        for (var row = 0; row < rows; ++row)
            MonitorChips.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Button? selectedButton = null;
        for (int i = 0; i < choices.Length; i++)
        {
            var screen = choices[i];
            bool selected = string.Equals(screen.Id, state?.SelectedMonitorId, StringComparison.OrdinalIgnoreCase);
            var description = screen.Label + (screen.Primary ? " · 주 화면" : "") + (selected ? " · 선택됨" : "");
            var caption = compact && screen.Id != null ? i.ToString() : screen.Label;
            var chip = Chip(caption, $"실행 화면 {description}", "GeuttunXLMonitor-" + (screen.Id ?? "auto"), selected,
                () => SelectScreen(screen), 128);
            chip.Padding = new Thickness(compact ? 1 : 2, 3, compact ? 1 : 2, 3);
            chip.Margin = new Thickness(1, rows > 1 ? 1 : 0, 1, rows > 1 ? 1 : 0);
            chip.MinHeight = Math.Max(28, touchTarget);
            Grid.SetRow(chip, i / columns);
            Grid.SetColumn(chip, i % columns);
            MonitorChips.Children.Add(chip);
            if (selected) selectedButton = chip;
        }
        if (hadFocus) (selectedButton ?? (Button)MonitorChips.Children[0]).Focus();
    }

    private void SelectScreen(ScreenChoice target)
    {
        if (state == null || !current() || !screenChoices.Contains(target) ||
            string.Equals(state.SelectedMonitorId, target.Id, StringComparison.OrdinalIgnoreCase)) return;
        ApplyDeckChange(() => store.SetMonitor(target.Id), "");
    }

    private void EditProfileName(Window owner, string id, string title, string initial, Func<string, GeuttunDeckState> save)
    {
        if (!current()) return;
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

    internal void ShowProfileMenu(FrameworkElement? anchor = null)
    {
        if (!current() || ProfileMenu.ContextMenu?.IsOpen == true || !FlushInspectorEdit() ||
            state is not { } snapshot || Window.GetWindow(this) is not { } owner) return;
        GeuttunDeckHistory.FileRevision? version;
        try { version = store.ProfileRevision; }
        catch (Exception e) when (RegistrationError(e)) { Say("! " + ErrorText(e), warning: true); return; }
        var profiles = store.Profiles(snapshot);
        var id = store.ActiveProfile(snapshot);
        var name = profiles.First(p => p.Id == id).Name;
        var menu = new ContextMenu { PlacementTarget = anchor ?? ProfileMenu, Placement = PlacementMode.Bottom };
        AddMenuItem(menu, "한눈에 보기 · 순서 변경", () => BrowseLayouts(true), icon:"\uE8A9");
        AddProfileTransfers(menu, id);
        menu.Items.Add(new Separator());
        AddAutoProfileItems(menu, owner, snapshot, id, name);
        menu.Items.Add(new Separator());
        AddMenuItem(menu, "프로필 추가…", () => EditProfileName(owner, id, "프로필 추가", "", store.AddProfile), profiles.Count < GeuttunDeckStore.MaxProfiles, "\uE710");
        AddMenuItem(menu, "빠른 작업 추가", () =>
        {
            if (current()) ChangeLayout(() => GeuttunXLStarter.Add(store), "✓ Windows · 브라우저 · OBS 빠른 작업을 새 프로필에 추가했습니다.");
        }, profiles.Count < GeuttunDeckStore.MaxProfiles, "\uE734");
        AddMenuItem(menu, "현재 프로필 복제…", () => EditProfileName(owner, id, "프로필 복제", (name.Length > 28 ? name[..28] : name) + " 복사", value => store.DuplicateProfile(id, value)), profiles.Count < GeuttunDeckStore.MaxProfiles, "\uE8C8");
        AddMenuItem(menu, "프로필 이름 변경…", () => EditProfileName(owner, id, "프로필 이름 변경", name, value => store.RenameProfile(id, value)), icon: "\uE70F");
        menu.Items.Add(new Separator());
        if (ImportProfileRequested != null) AddMenuItem(menu, "프로필 가져오기…", () => { if (current()) ImportProfileRequested?.Invoke(); }, icon: "\uE896");
        if (ExportProfileRequested != null) AddMenuItem(menu, "현재 프로필 내보내기…", () => { if (current()) ExportProfileRequested?.Invoke(); }, icon: "\uE898");
        var saveNow = AddMenuItem(menu,"지금 백업",() => _ = SaveDeckSnapshot(),icon:"\uE74E");
        AutomationProperties.SetAutomationId(saveNow,"DeckBackupNow");
        saveNow.ToolTip = $"이 PC에 현재 프로필과 페이지를 저장합니다. 최근 {GeuttunDeckSnapshots.Limit}개와 일별 {GeuttunDeckSnapshots.DailyLimit}일치를 따로 보관합니다.";
        AddMenuItem(menu, "이전 배치 복원…", () => _ = ChooseSnapshot(owner), icon: "\uE81C");
        AddMenuItem(menu, "백업 폴더 열기", () =>
        {
            if (!current()) return;
            try { store.OpenBackupFolder(); }
            catch (Exception e) when (ExpectedError(e) || e is System.ComponentModel.Win32Exception)
            { Say("백업 폴더를 열 수 없어요. 저장 위치와 권한을 확인해 주세요."); }
        }, icon: "\uE8B7");
        menu.Items.Add(new Separator());
        AddMenuItem(menu, "프로필 삭제…", () => ConfirmProfileChanges(owner, profiles, [id], null, version),
            profiles.Count > 1, "\uE74D");
        WidgetFlyout.Attach(menu);
        ProfileMenu.ContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(ProfileMenu.ContextMenu, menu)) ProfileMenu.ClearValue(ContextMenuProperty);
        };
        menu.IsOpen = true;
    }

    private void AddAutoProfileItems(ContextMenu menu, Window owner, GeuttunDeckState snapshot, string id, string name)
    {
        AddMenuItem(menu, "앱 연결…", () => EditProfileApps(owner, id, name), icon: "\uE71B");
        var partners = new MenuItem { Header = "같이 바꿀 런처 프로필", Icon = WidgetFlyout.Icon("\uE8FD") };
        AutomationProperties.SetAutomationId(partners, "XLLauncherPartner");
        var selected = snapshot.Profiles?.FirstOrDefault(p => p.Id == id)?.LauncherProfileId;
        void AddPartner(string? target, string title)
        {
            var item = new MenuItem { Header = ProfileMenuText(title), IsCheckable = true, IsChecked = selected == target };
            AutomationProperties.SetName(item, title);
            item.Click += (_, _) =>
            {
                if (!IsLoaded || !current()) return;
                WithFeedback(() =>
                {
                    state = store.SetLauncherProfile(id, target);
                    autoProfiles?.Refresh(state);
                    Say(target == null ? "런처 연결을 해제했습니다." : $"‘{title}’ 런처 프로필을 연결했습니다.");
                });
            };
            partners.Items.Add(item);
        }
        AddPartner(null, "연결 안 함");
        try
        {
            var profilesInLauncher = store.LinkedLauncher.Read().Profiles;
            if (selected != null && !profilesInLauncher.Any(p => p.Id == selected))
                partners.Items.Add(new MenuItem { Header = "연결 끊김 · 다시 선택해 주세요", IsEnabled = false });
            foreach (var profile in profilesInLauncher) AddPartner(profile.Id, profile.Name);
        }
        catch (Exception error) when (ExpectedError(error))
        { partners.Items.Add(new MenuItem { Header = "런처 프로필을 읽을 수 없습니다.", IsEnabled = false }); }
        menu.Items.Add(partners);
        var pin = new MenuItem { Header = "지금 프로필 잠그기", Icon = WidgetFlyout.Icon("\uE72E"), IsCheckable = true, IsChecked = snapshot.AutoProfilesLocked,
            ToolTip = "그뚠뎃과 런처의 자동 전환을 함께 잠급니다. 직접 선택은 가능합니다." };
        AutomationProperties.SetAutomationId(pin, "XLProfileLock");
        pin.Click += (_, _) =>
        {
            if (!IsLoaded || !current()) return;
            WithFeedback(() =>
            {
                state = store.SetAutoProfilesLocked(pin.IsChecked);
                autoProfiles?.Refresh(state);
                Say(pin.IsChecked ? "그뚠뎃과 런처 프로필을 잠갔습니다." : "프로필 잠금을 풀었습니다.");
            });
        };
        menu.Items.Add(pin);
        var toggle = new MenuItem { Header = "앱별 자동 전환", Icon = WidgetFlyout.Icon("\uE895"), IsCheckable = true, IsChecked = snapshot.AutoProfilesPaused != true };
        AutomationProperties.SetAutomationId(toggle, "XLProfileAutoSwitch");
        toggle.Click += (_, _) =>
        {
            if (!IsLoaded || !current()) return;
            WithFeedback(() =>
            {
                state = store.SetAutoProfilesPaused(!toggle.IsChecked);
                autoProfiles?.Refresh(state);
                Say(toggle.IsChecked ? "앱별 자동 전환을 켰습니다." : "앱별 자동 전환을 일시 정지했습니다.");
            });
        };
        menu.Items.Add(toggle);

        var profiles = store.Profiles(snapshot);
        var mappings = new MenuItem { Header = "프로필별 연결 앱", Icon = WidgetFlyout.Icon("\uE71D") };
        AutomationProperties.SetAutomationId(mappings, "XLProfileAppMappings");
        foreach (var profile in profiles)
        {
            var mapping = new MenuItem { Header = ProfileMenuText(profile.Name) };
            var apps = store.ProfileApps(snapshot, profile.Id);
            AutomationProperties.SetName(mapping, $"{profile.Name} · 연결된 앱 {apps.Count}개");
            AutomationProperties.SetHelpText(mapping, apps.Count == 0 ? "연결된 앱이 없습니다." : string.Join(", ", apps));
            if (apps.Count == 0) mapping.Items.Add(new MenuItem { Header = "연결된 앱이 없습니다.", IsEnabled = false });
            foreach (var app in apps)
            {
                var item = new MenuItem { Header = ProfileMenuText(app), IsEnabled = false };
                AutomationProperties.SetName(item, app);
                mapping.Items.Add(item);
            }
            mappings.Items.Add(mapping);
        }
        menu.Items.Add(mappings);

        var previewText = ProfileMenuText("");
        var preview = new MenuItem { Header = previewText, IsEnabled = false };
        AutomationProperties.SetAutomationId(preview, "XLProfileAppPreview");
        AutomationProperties.SetLiveSetting(previewText, AutomationLiveSetting.Polite);
        menu.Items.Add(preview);
        if (autoProfiles is not { } watcher)
        {
            preview.Visibility = Visibility.Collapsed;
            return;
        }
        void PaintPreview()
        {
            var app = watcher.LatestApp;
            var match = app == null ? default : profiles.FirstOrDefault(profile => store.ProfileApps(snapshot, profile.Id).Contains(app.Exe));
            var text = match.Id == null ? "" : $"최근 앱 · {app!.Name} → ‘{match.Name}’";
            if (text == previewText.Text && preview.Visibility == (text.Length == 0 ? Visibility.Collapsed : Visibility.Visible)) return;
            previewText.Text = text;
            preview.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(preview, text);
            if (menu.IsOpen && text.Length > 0)
                UIElementAutomationPeer.FromElement(previewText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        PaintPreview();
        watcher.LatestAppChanged += PaintPreview;
        menu.Closed += (_, _) => watcher.LatestAppChanged -= PaintPreview;
    }

    private static TextBlock ProfileMenuText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 230 };

    private void EditProfileApps(Window owner, string id, string name)
    {
        if (!IsLoaded || !current()) return;
        WithFeedback(() =>
        {
            var latest = store.Read();
            if (store.ActiveProfile(latest) != id) throw new InvalidOperationException("프로필 또는 계정이 바뀌었습니다.");
            var original = store.ProfileApps(latest, id);
            GeuttunDeckState? saved = null;
            if (!ShowEditorDialog(() => GeuttunDeckAppProfilesDialog.Create(owner, name,
                AutoProfilesSource.VisibleApps(), original, apps =>
                {
                    if (!IsLoaded || !current()) throw new InvalidOperationException("프로필 또는 계정이 바뀌었습니다.");
                    var beforeSave = store.Read();
                    if (store.ActiveProfile(beforeSave) != id) throw new InvalidOperationException("프로필이 바뀌었습니다.");
                    if (!store.ProfileApps(beforeSave, id).SequenceEqual(original))
                        throw new InvalidOperationException("연결된 앱이 바뀌었습니다. 앱 연결을 다시 열어 주세요.");
                    saved = store.SetProfileApps(id, apps);
                }).ShowDialog() == true) || saved == null || !IsLoaded || !current()) return;

            state = saved;
            autoProfiles?.Refresh(state);
            Say("✓ 앱 연결을 저장했습니다.");
        });
    }

    private async Task SaveDeckSnapshot()
    {
        if (choosingSnapshot || !IsLoaded || !current() || !FlushInspectorEdit()) return;
        choosingSnapshot=true;
        try
        {
            var saved = await Task.Run(store.BackupNow);
            if (IsLoaded && current()) Say($"✓ {saved.ToLocalTime():HH:mm:ss} 백업 확인 완료 · 이전 배치 복원에서 열 수 있어요.");
        }
        catch (Exception e) when (ExpectedError(e))
        { if (IsLoaded && current()) Say("! "+ErrorText(e),true); }
        finally { choosingSnapshot=false; }
    }

    private async Task ChooseSnapshot(Window owner)
    {
        bool Available() => IsLoaded && IsVisible && current() && ReferenceEquals(Window.GetWindow(this), owner);
        if (choosingSnapshot || !Available()) return;
        choosingSnapshot = true;
        try
        {
            // Every profile a snapshot holds can come back, not only the one active when it was taken.
            var snapshots = await Task.Run(() => store.ListSnapshots(includeInactiveProfiles: true, includeDaily: true));
            if (!Available()) return;
            if (snapshots.Count == 0)
            {
                Say("복원할 이전 그뚠뎃 배치가 없습니다.");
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
                bool room = state != null && store.Profiles(state).Count < GeuttunDeckStore.MaxProfiles;
                restore.IsEnabled = room;
                preview.Text = room ? $"‘{selected.ProfileName}’ · {selected.Counts}\n현재 설정을 유지하고 ‘{selected.RestoredName}’으로 추가합니다."
                    : "프로필이 가득 찼어요. 빈자리를 만든 뒤 새 프로필로 복원하세요.";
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
