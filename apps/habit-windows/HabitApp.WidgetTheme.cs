using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    internal WidgetThemeResources ThemeResources { get; } = new(Application.Current);
    private readonly List<(WidgetTheme? Theme, RadioButton Option)> themeOptions = [];
    private readonly ComboBox accentOptions = new(), fontOptions = new();
    private readonly ComboBoxItem unavailableAccent = new() { Content = "테마 기본값 (임시)", IsEnabled = false };
    private readonly TextBlock accentNotice = new() {
        Text = "저장한 강조색은 이 테마에서 사용할 수 없습니다.", TextWrapping = TextWrapping.Wrap, FontSize = 12
    };
    private readonly Button clearUnusedAccent = new(), clearMissingFont = new();
    private readonly DispatcherTimer saveAppearance = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private IReadOnlyList<WidgetAccentVariant>? displayedAccents;
    private bool updatingAppearance, fontListLoaded, pendingAccent, pendingFont;

    private FrameworkElement MakeThemePicker()
    {
        var choicesPanel = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (theme, label) in new (WidgetTheme? Theme, string Label)[]
        {
            (null, "기본값 따르기"),
            (WidgetTheme.NeonGlass, "네온 글래스"), (WidgetTheme.Calm, "차분"),
            (WidgetTheme.Paper, "페이퍼"), (WidgetTheme.Minimal, "미니멀")
        })
        {
            var option = new RadioButton
            {
                Content = label, GroupName = "WidgetTheme", IsChecked = theme == choices.Theme,
                Style = (Style)Application.Current.FindResource("WidgetChoice")
            };
            option.Click += (_, _) => SetWidgetTheme(theme);
            themeOptions.Add((theme, option));
            choicesPanel.Children.Add(option);
        }
        var heading = Text("테마·글꼴 설정", 21);
        heading.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLabeledBy(choicesPanel, heading);
        return new StackPanel { Margin = new Thickness(16, 4, 16, 0), Children = { heading, choicesPanel, AppearanceOptions() } };
    }

    private void SetWidgetTheme(WidgetTheme? theme)
    {
        if (theme == SelectedControlTheme && (WindowsThemeState != null || theme != null || choices.StoredTheme == null)) return;
        SaveAppearance(settings => settings.Theme = theme);
    }

    private FrameworkElement AppearanceOptions()
    {
        var swatch = new System.Windows.Shapes.Rectangle { Width = 12, Height = 12, RadiusX = 3, RadiusY = 3,
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        swatch.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "HabitMint");
        var accent = MakeAppearanceField("강조색", accentOptions, swatch);
        var font = MakeAppearanceField("글꼴", fontOptions);
        AddOption(fontOptions, "제품 기본값", null);
        accentOptions.SelectionChanged += (_, _) => QueueAppearanceSave(accentChanged: true);
        fontOptions.SelectionChanged += (_, _) => QueueAppearanceSave(accentChanged: false);
        accentOptions.DropDownOpened += (_, _) => saveAppearance.Stop();
        fontOptions.DropDownOpened += (_, _) => saveAppearance.Stop();
        accentOptions.DropDownClosed += (_, _) => SaveAppearance();
        fontOptions.DropDownClosed += (_, _) => SaveAppearance();
        saveAppearance.Tick += (_, _) => SaveAppearance();
        main.Closing += (_, _) => SaveAppearance();
        accentNotice.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        ResetButton(clearUnusedAccent, "저장한 강조색 지우기", settings => settings.AccentId = null);
        ResetButton(clearMissingFont, "사용할 수 없는 글꼴 선택 지우기", settings => settings.FontName = null);
        var fields = new WrapPanel { Children = { accent, font } };
        var resets = new WrapPanel { Children = { clearUnusedAccent, clearMissingFont } };
        var scope = Text("네이티브 위젯과 Windows 창 장식에 적용됩니다.", 11, Muted);
        scope.Margin = new Thickness(0, 0, 0, 4);
        var content = new StackPanel { Margin = new Thickness(8, 4, 0, 4), Children = { scope, fields, accentNotice, resets } };
        var group = new Expander { Header = "강조색·글꼴", Content = content, Margin = new Thickness(0, 2, 0, 0) };
        group.SetResourceReference(Control.ForegroundProperty, "HabitText");
        group.Expanded += (_, _) =>
        {
            if (fontListLoaded) return;
            foreach (var family in WidgetAppearance.Fonts) AddOption(fontOptions, family.Label, family.Name);
            fontListLoaded = true;
            SelectCurrentAppearance();
        };
        return group;

        void ResetButton(Button button, string title, Action<Choices> reset)
        {
            button.Content = title;
            button.Style = (Style)Application.Current.FindResource("HabitButton");
            button.Visibility = Visibility.Collapsed;
            button.Margin = new Thickness(0, 4, 8, 0);
            button.Click += (_, _) => SaveAppearance(reset);
        }
    }

    private static FrameworkElement MakeAppearanceField(string title, ComboBox picker, FrameworkElement? swatch = null)
    {
        picker.Style = (Style)Application.Current.FindResource("WidgetAppearancePicker");
        picker.HorizontalAlignment = HorizontalAlignment.Left;
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        AutomationProperties.SetLabeledBy(picker, label);
        AutomationProperties.SetName(picker, title);
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
        if (swatch != null) heading.Children.Add(swatch);
        heading.Children.Add(label);
        return new StackPanel { Margin = new Thickness(0, 0, 10, 5), Children = { heading, picker } };
    }

    private static void AddOption(ComboBox picker, string label, string? value) =>
        picker.Items.Add(new ComboBoxItem { Content = label, Tag = value });

    private void QueueAppearanceSave(bool accentChanged)
    {
        var picker = accentChanged ? accentOptions : fontOptions;
        if (updatingAppearance || picker.SelectedItem is not ComboBoxItem { IsEnabled: true }) return;
        if (accentChanged) pendingAccent = true;
        else pendingFont = true;
        saveAppearance.Stop();
        if (!accentOptions.IsDropDownOpen && !fontOptions.IsDropDownOpen) saveAppearance.Start();
    }

    private void SaveAppearance(Action<Choices>? change = null, bool refreshUi = true, bool propagateError = false)
    {
        saveAppearance.Stop();
        var accentItem = accentOptions.SelectedItem as ComboBoxItem;
        var accent = accentItem?.Tag as string;
        var font = (fontOptions.SelectedItem as ComboBoxItem)?.Tag as string;
        var saveAccent = pendingAccent && accentItem is { IsEnabled: true } &&
            (WindowsThemeState != null ? accent != SelectedControlAccent :
                accent == null ? choices.StoredAccent != null : accent != choices.AccentId);
        var saveFont = pendingFont && !string.Equals(font, choices.FontName, StringComparison.OrdinalIgnoreCase);
        pendingAccent = pendingFont = false;
        if (!saveAccent && !saveFont && change == null) return;
        try
        {
            if (firebase.Uid is { } uid && uid == layoutStore.PlacementOwner && SessionRestored)
            {
                var selected = new Choices { Theme = SelectedControlTheme, AccentId = SelectedControlAccent, FontName = choices.FontName };
                if (saveAccent) selected.AccentId = accent;
                if (saveFont) selected.FontName = font;
                change?.Invoke(selected);
                var selectedAccent = selected.AccentId;
                if (selected.Theme is { } explicitTheme && selectedAccent != null &&
                    !WidgetAppearance.CommonAccentIds(explicitTheme).Contains(selectedAccent))
                    selectedAccent = null;
                var next = new ControlTheme(selected.Theme is { } theme ? WidgetThemes.Id(theme) : null, selectedAccent);
                if (next != new ControlTheme(SelectedControlTheme is { } previous ? WidgetThemes.Id(previous) : null, SelectedControlAccent))
                {
                    var guard = firebase.MemoSessionGuard(uid);
                    savedLayout = layoutStore.ReadOrUpdate(layout =>
                    {
                        guard();
                        layout.ControlState(uid, true)!.PendingDeviceTheme = next;
                    });
                    NotifyDeviceLayoutChanged();
                }
                if (selected.FontName != choices.FontName) SaveChoices(settings => settings.FontName = selected.FontName);
            }
            else SaveChoices(settings =>
            {
                if (saveAccent) settings.AccentId = accent;
                if (saveFont) settings.FontName = font;
                change?.Invoke(settings);
            });
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            if (propagateError) throw;
            if (refreshUi)
            {
                SelectCurrentAppearance();
                MessageBox.Show(main, "모양 설정을 저장할 수 없습니다. 잠시 후 다시 선택해 주세요.", "그뚠뎃 · 위젯 테마",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else System.Diagnostics.Trace.TraceWarning("Could not save widget appearance: {0}", error.Message);
            return;
        }
        if (refreshUi) ApplyWidgetTheme();
    }

    private void ApplyWidgetTheme()
    {
        if (WindowsThemeState is { } remote)
        {
            var (theme, accent) = ControlTheme.Resolve(remote.PendingDeviceTheme ?? remote.DeviceTheme, remote.AccountTheme);
            ThemeResources.Apply(theme, accent, choices.FontName);
        }
        else ThemeResources.Apply(WidgetThemes.Resolve(choices.Theme), choices.AccentId, choices.FontName);
        foreach (var (window, placement) in trackedPlacements)
            ApplyWindowControlTheme(window, savedLayout.Placement(placement.Id));
        SelectCurrentAppearance();
        ScheduleWidgetTabRefresh();
    }

    private WindowsControlState? WindowsThemeState => firebase.Uid is { } uid && layoutStore.PlacementOwner == uid
        ? savedLayout.ControlState(uid) : null;
    private ControlTheme? ExplicitControlTheme => WindowsThemeState?.PendingDeviceTheme ?? WindowsThemeState?.DeviceTheme;
    private WidgetTheme? SelectedControlTheme => WindowsThemeState != null ? WidgetThemes.Parse(ExplicitControlTheme?.Theme) : choices.Theme;
    private string? SelectedControlAccent => WindowsThemeState != null ? ExplicitControlTheme?.Accent : choices.AccentId;

    private void ApplyWindowControlTheme(ProPigWindow window, DesktopWidgetPlacement placement)
    {
        var remote = WindowsThemeState;
        if (remote == null && placement.ControlTheme == null && !window.HasControlTheme) return;
        var device = remote == null
            ? new ControlTheme(choices.Theme is { } local ? WidgetThemes.Id(local) : null, choices.AccentId)
            : remote.PendingDeviceTheme ?? remote.DeviceTheme;
        var (theme, accent) = ControlTheme.Resolve(placement.ControlTheme, device, remote?.AccountTheme);
        window.ApplyControlTheme(theme, accent, choices.FontName);
    }

    private void SelectCurrentAppearance()
    {
        foreach (var (theme, option) in themeOptions) option.IsChecked = theme == SelectedControlTheme;
        updatingAppearance = true;
        try
        {
            var available = ThemeResources.AccentOptions;
            if (!ReferenceEquals(displayedAccents, available))
            {
                accentOptions.Items.Clear();
                AddOption(accentOptions, "테마 기본값", null);
                foreach (var option in available) AddOption(accentOptions, option.Preset.Label, option.Preset.Id);
                displayedAccents = available;
            }
            var accentUnavailable = WindowsThemeState == null
                ? choices.StoredAccent != null && ThemeResources.EffectiveAccent == null
                : SelectedControlAccent != null && ThemeResources.EffectiveAccent != SelectedControlAccent;
            if (accentUnavailable)
            {
                if (!accentOptions.Items.Contains(unavailableAccent)) accentOptions.Items.Add(unavailableAccent);
                accentOptions.SelectedItem = unavailableAccent;
            }
            else
            {
                accentOptions.Items.Remove(unavailableAccent);
                SelectOption(accentOptions, WindowsThemeState == null ? ThemeResources.EffectiveAccent : SelectedControlAccent);
            }
            SelectOption(fontOptions, choices.FontName);
            accentNotice.Visibility = accentUnavailable ? Visibility.Visible : Visibility.Collapsed;
            clearUnusedAccent.Visibility = accentNotice.Visibility;
            clearMissingFont.Visibility = fontListLoaded && choices.StoredFontFamily != null && fontOptions.SelectedIndex == 0
                ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { updatingAppearance = false; }

        static void SelectOption(ComboBox picker, string? value)
        {
            picker.SelectedItem = picker.Items.Cast<ComboBoxItem>().FirstOrDefault(item =>
                string.Equals(item.Tag as string, value, StringComparison.OrdinalIgnoreCase)) ?? picker.Items[0];
        }
    }
}
