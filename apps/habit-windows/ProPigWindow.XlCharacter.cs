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
            ShowXlCharacterPicker(source, () => WidgetSettingsCommand.Execute(WidgetSettingsTab.Display, this));
    }
    private bool IsXlCharacterEnabled => widgetEntry?.Surface == DesktopSurface.GeuttunXL && changeWidgetOptions != null;
    private string XlPose => QuickLauncherCompanion.Supports(presentation?.Window.XlCharacter)
        ? presentation!.Window.XlCharacter! : QuickLauncherSkins.DefaultMascot;

    internal void RefreshXlCharacter(WidgetCharacterButton face)
    {
        if (!IsXlCharacterEnabled) return;
        face.CommandParameter = face;
        SetCharacterHint(face);
        face.ApplyTemplate();
        if (face.Template?.FindName("Character", face) is Image image &&
            QuickLauncherCompanion.Portrait(XlPose) is { } portrait)
            image.Source = portrait;
    }

    internal void RefreshDeckProfile()
    {
        if (!IsXlCharacterEnabled || CurrentDeck == null) return;
        if (Template?.FindName("SettingsButton", this) is WidgetCharacterButton face) SetCharacterHint(face);
    }

    private void SetCharacterHint(WidgetCharacterButton face)
    {
        var profile = CurrentDeck?.ActiveProfileName;
        var name = (profile == null ? "" : profile + " · ") + "프로필 전환 · 그뚠이 · 위젯 설정";
        face.ToolTip = name;
        AutomationProperties.SetName(face, name);
        AutomationProperties.SetHelpText(face, "클릭하면 프로필과 표정을 고르고, 끌면 위젯을 이동합니다.");
    }

    private void ShowXlCharacterPicker(FrameworkElement face, Action settings)
    {
        if (XlCharacterPicker is { IsOpen: true } open) { open.IsOpen = false; return; }
        if (!IsLoaded || !face.IsVisible || Window.GetWindow(face) != this) return;
        var form = new StackPanel { Width = 274 };
        var actions = new UniformGrid { Columns = 2, Margin = new Thickness(0,0,0,8) };
        var body = new ScrollViewer { Content = form, MaxHeight = Math.Min(602,
            Math.Max(160, MonitorWorkArea().Height * .68)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.SetResourceReference(StyleProperty, "HabitScrollViewer");
        var panel = new Grid();
        var surface = new Border { Margin = new Thickness(7) };
        surface.SetResourceReference(StyleProperty, "WidgetFlyoutSurface");
        if (UseGlass)
        {
            surface.SetResourceReference(BackgroundProperty, "DeckGlassSurface");
            surface.SetResourceReference(BorderBrushProperty, "WidgetGlassEdge");
        }
        panel.Children.Add(surface);
        body.Margin = new Thickness(18);
        panel.Children.Add(body);
        var title = new TextBlock { Text = "제목줄 그뚠이", FontWeight = FontWeights.SemiBold, Margin = new Thickness(4,0,0,7) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        var choices = new UniformGrid { Columns = 3 };
        var popup = new Popup
        {
            Placement = PlacementMode.Bottom, PlacementTarget = face, VerticalOffset = 4,
            StaysOpen = false, AllowsTransparency = true, Child = panel
        };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        var deck = CurrentDeck;
        void ActionChip(string id, string text, Action run)
        {
            var chip = new Button { Content = text, MinHeight = 32, Margin = new Thickness(2) };
            chip.SetResourceReference(StyleProperty, "XlChip");
            AutomationProperties.SetAutomationId(chip, id);
            if (id is "DeckGlass" or "DeckDesktopPet")
            {
                bool selected = text.StartsWith('✓');
                AutomationProperties.SetName(chip, text.TrimStart('✓', ' '));
                AutomationProperties.SetItemStatus(chip, selected ? "켜짐" : "꺼짐");
                if (selected) chip.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
                chip.ToolTip = id == "DeckGlass" ? "창의 유리 질감 켜기·끄기" : "바탕화면에서 그뚠이를 끌거나 클릭해 두 프로그램 열기";
            }
            chip.Click += (_, _) =>
            {
                if (!Current() || deck != CurrentDeck) return;
                popup.IsOpen = false;
                run();
            };
            actions.Children.Add(chip);
        }
        if (deck != null && !IsWidgetCollapsed)
        {
            if (!deck.InWidgetSettings) ActionChip("DeckQuickAdd", "＋ 키 추가", deck.AddFromFlyout);
            ActionChip("DeckQuickEdit", deck.IsEditing ? "편집 완료" : "키 편집", deck.QuickEdit);
        }
        ActionChip("DeckGlass", UseGlass ? "✓ 유리 효과" : "유리 효과", ToggleGlass);
        if (PetControl is { } pet)
            ActionChip("DeckDesktopPet", pet.Visible() ? "✓ 바탕화면 그뚠이" : "바탕화면 그뚠이", pet.Toggle);
        var profiles = !IsWidgetCollapsed ? deck?.ProfilePicker(face, Current, () =>
        {
            popup.IsOpen = false;
            face.Focus();
        }) : null;
        if (profiles != null) form.Children.Add(profiles);
        if (actions.Children.Count > 0) form.Children.Add(actions);
        form.Children.Add(title);
        form.Children.Add(choices);
        Button? focus = null;
        var active = ShowHeaderCharacter ? XlPose : "none";
        foreach (var (id, label) in QuickLauncherSkins.Mascots)
        {
            bool selected = id == active;
            var option = new Button { Margin = new Thickness(2), Padding = new Thickness(2,4,2,5), ToolTip = label };
            option.SetResourceReference(StyleProperty, "XlChip");
            option.Content = QuickLauncherCompanion.PoseChoice(id,
                new TextBlock { Text = (selected ? "✓ " : "") + label, FontSize = 11 });
            AutomationProperties.SetName(option, id == "none" ? "그뚠이 숨기기" : label + " 표정 선택");
            AutomationProperties.SetAutomationId(option, "XLCharacter-" + id);
            if (selected)
            {
                focus = option;
                option.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
                AutomationProperties.SetItemStatus(option, "선택됨");
            }
            option.Click += (_, _) =>
            {
                if (!Current()) return;
                popup.IsOpen = false;
                if (selected) return;
                changeWidgetOptions?.Invoke(old => id == "none"
                    ? old with { HideHeaderCharacter = true }
                    : old with { HideHeaderCharacter = false, XlCharacter = id == QuickLauncherSkins.DefaultMascot ? null : id });
            };
            choices.Children.Add(option);
        }
        var preferences = new DeckPreferences(change =>
        {
            if (Current() && deck == CurrentDeck) changeWidgetOptions?.Invoke(change);
        });
        quickDeckPreferences = preferences;
        preferences.Refresh(presentation?.Window ?? new());
        form.Children.Add(preferences);
        var configure = new Button { Content = "전체 위젯 설정  ›", Margin = new Thickness(2,7,2,1) };
        configure.SetResourceReference(StyleProperty, "XlChip");
        AutomationProperties.SetAutomationId(configure, "XLCharacterSettings");
        configure.Click += (_, _) =>
        {
            if (!Current()) return;
            popup.IsOpen = false;
            settings();
        };
        form.Children.Add(configure);
        bool Current() => XlCharacterPicker == popup && popup.IsOpen && face.IsVisible && IsLoaded && deck == CurrentDeck;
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
            if (profiles != null) profiles.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            else focus?.Focus();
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
}
