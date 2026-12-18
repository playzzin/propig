using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    internal Popup? XlCharacterPicker { get; private set; }
    internal GeuttunDeckView? CurrentDeck { get; set; }
    private DeckPreferences? quickDeckPreferences;

    internal DeckPreferences? CreateDeckStylePicker(GeuttunDeckView source, Func<bool> accept)
    {
        if (!IsXlCharacterEnabled || source != CurrentDeck) return null;
        var picker = new DeckPreferences(change =>
        {
            if (IsLoaded && CurrentDeck == source && accept()) changeWidgetOptions?.Invoke(change);
        }, styleOnly: true);
        picker.Refresh(presentation?.Window ?? new());
        return picker;
    }

    internal void OpenDeckTools(Button source)
    {
        if (IsXlCharacterEnabled)
            ShowDeckPicker(source, character: false);
    }
    private bool IsXlCharacterEnabled => widgetEntry?.Surface == DesktopSurface.GeuttunXL && changeWidgetOptions != null;
    private string XlPose => QuickLauncherCompanion.Supports(presentation?.Window.XlCharacter)
        ? presentation!.Window.XlCharacter! : QuickLauncherSkins.DefaultMascot;

    internal void RefreshXlCharacter(WidgetCharacterButton face)
    {
        if (!IsXlCharacterEnabled) return;
        face.CommandParameter = face;
        face.ToolTip = ShowHeaderCharacter ? "그뚠이 표정 바꾸기" : "그뚠이 표시";
        AutomationProperties.SetName(face, (string)face.ToolTip);
        const string gestures = "클릭 · 표정과 메뉴    두 번 클릭 · 찾기\n길게 누르기 · 설정    끌기 · 창 이동";
        AutomationProperties.SetHelpText(face,gestures);
        if (ShowHeaderCharacter) face.ToolTip=gestures;
        face.ApplyTemplate();
        if (face.Template?.FindName("Character", face) is Image image &&
            QuickLauncherCompanion.Portrait(XlPose) is { } portrait)
            image.Source = portrait;
    }

    private void ShowDeckPicker(FrameworkElement face, bool character)
    {
        if (XlCharacterPicker is { IsOpen: true } open) { open.IsOpen = false; return; }
        if (!IsLoaded || !face.IsVisible || Window.GetWindow(face) != this) return;
        var form = new StackPanel { Width = 274 };
        var body = new ScrollViewer { Content = form, MaxHeight = Math.Min(602,
            Math.Max(160, MonitorWorkArea().Height * .68)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
          HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
        var panel = new Grid();
        var surface = new Border { Margin = new Thickness(7) };
        surface.SetResourceReference(StyleProperty, "WidgetFlyoutSurface");
        surface.SetResourceReference(BackgroundProperty, "DeckLauncherPanel");
        panel.Children.Add(surface);
        body.Margin = new Thickness(18);
        panel.Children.Add(body);
        var title = new TextBlock { Text = character ? "그뚠이 표정" : "빠른 설정", FontSize = 14,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(4,0,0,5) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        form.Children.Add(title);
        var popup = new Popup
        {
            Placement = PlacementMode.Bottom, PlacementTarget = face, VerticalOffset = 4,
            StaysOpen = false, AllowsTransparency = true, Child = panel
        };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        var deck = CurrentDeck;
        Button? focus = null;
        Panel group = form;
        void Section(string caption)
        {
            var label = new TextBlock { Text = caption, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(4,7,0,3) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            form.Children.Add(label);
            group = new UniformGrid { Columns = 2 };
            form.Children.Add(group);
        }
        void ActionChip(string id, string text, Action run)
        {
            var chip = new Button { Content = text, MinHeight = 44, Margin = new Thickness(2) };
            chip.SetResourceReference(StyleProperty, "XlChip");
            chip.SetResourceReference(BackgroundProperty, "DeckLauncherSlot");
            AutomationProperties.SetAutomationId(chip, id);
            AutomationProperties.SetName(chip,text);
            var glyph = id switch
            {
                "DeckScreens" => "\uE7F4", "DeckOpenLauncher" => "\uE8A7", "DeckProfiles" => "\uE8B7",
                "DeckFaceFind" => "\uE721", _ => "\uE713"
            };
            GeuttunQuickAdd.Tile(chip,text,glyph);
            chip.Click += (_, _) =>
            {
                if (!Current() || deck != CurrentDeck) return;
                popup.IsOpen = false;
                run();
            };
            group.Children.Add(chip);
        }
        if (character)
        {
            focus = AddPoses(form, Current, () => popup.IsOpen = false);
            if (deck is { InWidgetSettings:false } && !IsWidgetCollapsed)
            {
                Section("빠른 메뉴");
                ActionChip("DeckFaceFind","찾기",deck.SearchFromCharacter);
                ActionChip("DeckFaceOptions","빠른 설정",()=>OpenDeckTools((Button)face));
            }
        }
        else
        {
            var preferences = new DeckPreferences(change =>
            {
                if (Current() && deck == CurrentDeck) changeWidgetOptions?.Invoke(change);
            }, quick: true);
            quickDeckPreferences = preferences;
            preferences.Refresh(presentation?.Window ?? new());
            form.Children.Add(preferences);
            if (deck is { InWidgetSettings: false } && !IsWidgetCollapsed)
            {
                Section("연결");
                ActionChip("DeckScreens", "실행 모니터", () => deck.ShowScreens(true));
                ActionChip("DeckOpenLauncher", "그뚠런처 열기", deck.OpenLinkedLauncher);
                ActionChip("DeckSmartSearch", "빠른 실행", () => deck.QuickSearch());
                ActionChip("DeckWindowTools", "실행 상태 · 창", deck.WindowOptions);
                ActionChip("DeckWorkspaces", "작업 환경", () => deck.PickWorkspace());
                ActionChip("DeckPrivacy", "개인정보 보호", DuoPrivacy.Current.Hide);
                Section("관리");
                ActionChip("DeckProfiles", "프로필 · 백업", () => deck.ShowProfileMenu(face));
                ActionChip("DeckAllSettings", "전체 설정", () => WidgetSettingsCommand.Execute(WidgetSettingsTab.Display, this));
            }
        }
        // The character (or gear) stays available even with the toolbar hidden.
        if (character && WidgetActionLabel == null)
            ActionChip("XLCharacterSettings", "전체 설정  ›", () => WidgetSettingsCommand.Execute(WidgetSettingsTab.Display, this));
        bool Current() => XlCharacterPicker == popup && popup.IsOpen && face.IsVisible && IsLoaded;
        void ClosePicker(object? sender, EventArgs e) => popup.IsOpen = false;
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
            face.Focus();
        };
        popup.Opened += (_, _) =>
        {
            if (focus != null) focus.Focus();
            else form.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        };
        popup.Closed += (_, _) =>
        {
            LocationChanged -= ClosePicker;
            Closed -= ClosePicker;
            if (XlCharacterPicker != popup) return;
            XlCharacterPicker = null;
            quickDeckPreferences = null;
            SetWidgetMenuActive(false);
        };
        LocationChanged += ClosePicker;
        Closed += ClosePicker;
        XlCharacterPicker = popup;
        SetWidgetMenuActive(true);
        popup.IsOpen = true;
    }

    private Button? AddPoses(StackPanel form, Func<bool> current, Action close)
    {
        var choices = new UniformGrid { Columns = 3 };
        form.Children.Add(choices);
        Button? focus = null;
        var active = ShowHeaderCharacter ? XlPose : "none";
        foreach (var (id, label) in QuickLauncherSkins.Mascots)
        {
            bool selected = id == active;
            var option = new Button { Margin = new Thickness(2), Padding = new Thickness(2,4,2,5), ToolTip = label };
            option.SetResourceReference(StyleProperty, "XlChip");
            option.SetResourceReference(BackgroundProperty, selected ? "DeckLauncherSelected" : "DeckLauncherSlot");
            option.Content = QuickLauncherCompanion.PoseChoice(id,
                new TextBlock { Text = (selected ? "✓ " : "") + label, FontSize = 11 });
            AutomationProperties.SetName(option, id == "none" ? "그뚠이 숨기기" : label + " 표정 선택");
            AutomationProperties.SetAutomationId(option, "XLCharacter-" + id);
            if (selected)
            {
                focus = option;
                AutomationProperties.SetItemStatus(option, "선택됨");
            }
            option.Click += (_, _) =>
            {
                if (!current()) return;
                close();
                if (selected) return;
                changeWidgetOptions?.Invoke(old => id == "none"
                    ? old with { HideHeaderCharacter = true }
                    : old with { HideHeaderCharacter = false, XlCharacter = id == QuickLauncherSkins.DefaultMascot ? null : id });
            };
            choices.Children.Add(option);
        }
        return focus;
    }
}
