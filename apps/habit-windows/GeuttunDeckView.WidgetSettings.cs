using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private GeuttunDeckWidgetSettings? widgetSettings;
    private WidgetSettingsPanel? widgetPanel;
    private WidgetEntry? selectedWidget;
    private string? selectedLayout;
    private bool globalSettings, addWidgets;
    private Button[] widgetCards = [];
    private (WidgetEntry Entry, WidgetCardState Status)[] cardStates = [];
    private readonly List<WidgetOptionEdit> widgetUndo = [], widgetRedo = [];
    private WidgetOptionEdit? widgetNotice;
    private FrameworkElement? widgetSecondary;
    internal bool InWidgetSettings { get; private set; }
    internal string? ExecutionScreenId => state?.SelectedMonitorId;

    internal void SetWidgetSettingsSource(GeuttunDeckWidgetSettings source)
    {
        widgetSettings = source;
        if (store.CompactCatalog)
        {
            WidgetMode.Content = "창 설정";
            AutomationProperties.SetName(WidgetMode, "그뚠뎃과 런처 창 설정");
            AddWidget.Visibility = Visibility.Collapsed;
        }
        PaintWidgetMode();
    }

    internal void ShowSavedWidgetLayouts()
    {
        if (!editing) OpenEditor();
        SetWidgetMode(true);
        if (!InWidgetSettings) return;
        SaveWidgetLayout.BringIntoView();
        SaveWidgetLayout.Focus();
    }

    private void ConfigureWidgetTab()
    {
        WidgetCards.SizeChanged += (_, _) => FitWidgetCards();
        KeyMode.Click += (_, _) => SetWidgetMode(false);
        WidgetMode.Click += (_, _) => SetWidgetMode(true);
        AddWidget.Click += (_, _) =>
        {
            addWidgets = !addWidgets;
            RefreshWidgetTab();
            if (addWidgets)
            {
                WidgetChoices.Focus();
                WidgetChoices.IsDropDownOpen = WidgetChoices.HasItems;
            }
        };
        SaveWidgetLayout.Click += (_, _) => WidgetFeedback(() =>
        {
            if (widgetSettings?.SaveLayout(RememberWidgetEdit) is { } name) SelectWidgetLayout(name);
        });
        WidgetChoices.SelectionChanged += (_, _) =>
        {
            if (WidgetChoices.SelectedItem is not ComboBoxItem { Tag: WidgetEntry entry }) return;
            addWidgets = false;
            WidgetFeedback(() =>
            {
                widgetSettings?.Show(entry, RememberWidgetEdit);
                SelectWidget(entry);
            });
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!InWidgetSettings || e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.OriginalSource is Button button && Array.IndexOf(widgetCards, button) is >= 0 and var index)
            {
                if (e.Key == Key.Enter)
                {
                    if (button.Tag is WidgetEntry entry) SelectWidget(entry);
                    if (widgetPanel?.FirstSetting?.Focus() != true) InspectorHost.Focus();
                    e.Handled = true;
                }
                else if (e.Key is Key.Left or Key.Up or Key.Right or Key.Down)
                {
                    var at = Math.Clamp(index + (e.Key is Key.Left or Key.Up ? -1 : 1), 0, widgetCards.Length - 1);
                    if (widgetCards[at].Tag is WidgetEntry entry) SelectWidget(entry);
                    widgetCards[at].Focus();
                    e.Handled = true;
                }
            }
        };
    }

    private void SetWidgetMode(bool enabled, string? id = null)
    {
        if (!editing || !current() || widgetSettings == null || !FlushInspectorEdit()) return;
        if (enabled != InWidgetSettings)
        {
            InWidgetSettings = enabled;
            moving = null;
            HideLayoutNotice();
            ReleaseWidgetPanel();
            InspectorContent.Content = enabled ? null : inspector?.Form.Content;
        }
        if (enabled && id != null && WidgetEntry.ById(id) is { } entry) SelectWidget(entry);
        Display();
        if (store.CompactCatalog)
        {
            if (enabled) Say("");
            else EditingHint();
        }
        if (enabled && WidgetCards.IsKeyboardFocusWithin == false && !InspectorHost.IsKeyboardFocusWithin)
            widgetCards.FirstOrDefault(button => Equals(button.Tag, selectedWidget))?.Focus();
        else if (!enabled) FocusInspectorDeck();
    }

    private void PaintWidgetMode()
    {
        EditorModes.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        KeyMode.Visibility = WidgetMode.Visibility = widgetSettings != null ? Visibility.Visible : Visibility.Collapsed;
        EditActions.Visibility = InWidgetSettings ? Visibility.Collapsed : Visibility.Visible;
        XlPager.Visibility = KeyViewport.Visibility = DeckBody.Visibility = InWidgetSettings ? Visibility.Collapsed : Visibility.Visible;
        WidgetCatalog.Visibility = InWidgetSettings ? Visibility.Visible : Visibility.Collapsed;
        UpdateProfileVisibility();
        if (InWidgetSettings) GroupLocation.Visibility = Visibility.Collapsed;
        KeyMode.SetResourceReference(StyleProperty, InWidgetSettings ? "XlChip" : "HabitPrimaryButton");
        WidgetMode.SetResourceReference(StyleProperty, InWidgetSettings ? "HabitPrimaryButton" : "XlChip");
        AutomationProperties.SetItemStatus(KeyMode, InWidgetSettings ? "" : "선택됨");
        AutomationProperties.SetItemStatus(WidgetMode, InWidgetSettings ? "선택됨" : "");
        AutomationProperties.SetName(InspectorHost, InWidgetSettings ? "그뚠뎃 위젯 설정 패널" : "그뚠뎃 키 편집 패널");
    }

    private void SelectWidget(WidgetEntry entry)
    {
        if (widgetPanel?.Entry == entry && widgetSecondary == null) return;
        ReleaseWidgetPanel();
        selectedWidget = entry;
        RefreshWidgetTab();
    }

    private void ReleaseWidgetPanel()
    {
        var hadPanel = widgetPanel != null || widgetSecondary != null;
        widgetPanel = null;
        widgetSecondary = null;
        globalSettings = false;
        selectedLayout = null;
        if (hadPanel) InspectorContent.Content = null;
    }

    private void ShowXLGlobalAppearance()
    {
        if (widgetSettings == null) return;
        ReleaseWidgetPanel();
        globalSettings = true;
        widgetSecondary = widgetSettings.GlobalPanel((Style)FindResource("XlChip"), RememberWidgetEdit, () =>
        {
            ReleaseWidgetPanel();
            RefreshWidgetTab();
        });
        InspectorContent.Content = widgetSecondary;
        InspectorViewport.ScrollToTop();
    }

    internal void RefreshWidgetTab()
    {
        if (!InWidgetSettings || !current() || widgetSettings == null) return;
        var catalog = widgetSettings.Read();
        var chosen = catalog.Widgets.FirstOrDefault(card => card.Entry == selectedWidget) ?? catalog.Widgets.FirstOrDefault();
        selectedWidget = chosen?.Entry;
        PaintWidgetCards(catalog.Widgets);
        PaintWidgetMap(catalog.Monitors, catalog.Widgets);
        PaintWidgetLayouts(catalog.Layouts);
        if (selectedLayout != null && !catalog.Layouts.Contains(selectedLayout, WidgetLayoutPreset.Names))
            ReleaseWidgetPanel();

        if (widgetSecondary is WidgetGlobalAppearancePanel global) global.RefreshChoices();
        if (!globalSettings && selectedLayout == null)
        {
            if (chosen != null)
            {
                if (widgetPanel?.Entry != chosen.Entry)
                {
                    widgetPanel = widgetSettings.MakePanel(chosen.Entry, (Style)FindResource("XlChip"), RememberWidgetEdit, ShowXLGlobalAppearance);
                    widgetPanel.RunChange = WidgetFeedback;
                    InspectorContent.Content = widgetPanel;
                    InspectorViewport.ScrollToTop();
                }
                widgetPanel.Refresh(chosen.Placement, chosen.Size, chosen.Open, hidden: chosen.Hidden);
            }
            else
            {
                widgetPanel = null;
                InspectorContent.Content = null;
            }
        }
        InspectorEmpty.Visibility = InspectorContent.Content == null ? Visibility.Visible : Visibility.Collapsed;
        InspectorEmpty.Text = "설정할 위젯을 선택하세요.";
        EmptyKeyActions.Visibility = Visibility.Collapsed;
        InspectorTransfer.Visibility = Visibility.Collapsed;
        InspectorClear.Visibility = Visibility.Collapsed;
        SyncHistoryButtons();
        FitInspector();
        FitInspectorScroll();
    }

    private void PaintWidgetCards(WidgetSettingsCard[] cards)
    {
        var states = cards.Select(card => (card.Entry, card.Status)).ToArray();
        if (!cardStates.SequenceEqual(states))
        {
            var focused = widgetCards.FirstOrDefault(button => button.IsKeyboardFocused)?.Tag;
            cardStates = states;
            WidgetCards.Children.Clear();
            widgetCards = cards.Select(card =>
            {
                var button = Chip(card.Entry.Label, $"{card.Entry.Label} · {card.StateText}", "XLWidget-" + card.Entry.Id, false,
                    () => SelectWidget(card.Entry), 165);
                var title = new TextBlock { Text = card.Entry.Label, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };
                var status = new TextBlock { Text = card.StateText, FontSize = 11 };
                status.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
                var parts = new DockPanel();
                var icon = GeuttunDeckEditor.Graphic(WidgetIcon(card.Entry.Id), 14);
                icon.Margin = new Thickness(0, 0, 5, 0);
                DockPanel.SetDock(icon, Dock.Left);
                parts.Children.Add(icon);
                parts.Children.Add(new StackPanel { Children = { title, status } });
                button.Content = parts;
                button.Tag = card.Entry;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                WidgetCards.Children.Add(button);
                return button;
            }).ToArray();
            FitWidgetCards();
            widgetCards.FirstOrDefault(button => Equals(button.Tag, focused))?.Focus();
        }
        foreach (var button in widgetCards)
        {
            var selected = Equals(button.Tag, selectedWidget);
            if (selected) button.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
            else button.ClearValue(BackgroundProperty);
            AutomationProperties.SetItemStatus(button, selected ? "선택됨" : "");
        }
        WidgetChoices.Visibility = addWidgets ? Visibility.Visible : Visibility.Collapsed;
        if (!addWidgets) return;
        var available = cards.Where(card => card.Status == WidgetCardState.Closed).Select(card => card.Entry).ToArray();
        if (!WidgetChoices.Items.OfType<ComboBoxItem>().Select(item => item.Tag).SequenceEqual(available))
            WidgetChoices.ItemsSource = available.Select(entry => new ComboBoxItem { Tag = entry, Content = entry.Label }).ToArray();
    }

    private void FitWidgetCards()
    {
        if (WidgetCards.ActualWidth <= 0) return;
        var width = Math.Max(64, Math.Min(165, WidgetCards.ActualWidth - 4));
        foreach (var button in widgetCards) button.MaxWidth = width;
    }

    private static string WidgetIcon(string id) => id switch
    {
        "clock" => "clock", "system" or "usage" or "market" => "chart", "todo-planner" => "note",
        "memo-workspace" or "sticky-notes" => "note", "bookmarks" => "star", _ => "grid"
    };

    private void PaintWidgetMap(WidgetMonitor[] monitors, WidgetSettingsCard[] cards)
    {
        WidgetMap.Children.Clear();
        if (monitors.Length == 0) return;
        var area = monitors.Select(monitor => monitor.WorkPixels).Aggregate(Rect.Union);
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) return;
        var scale = Math.Min(320 / area.Width, 118 / area.Height);
        WidgetMap.Width = area.Width * scale;
        WidgetMap.Height = area.Height * scale;
        Rect Transform(Rect bounds) => new((bounds.X - area.X) * scale, (bounds.Y - area.Y) * scale, bounds.Width * scale, bounds.Height * scale);
        void Place(FrameworkElement element, Rect position)
        {
            element.Width = position.Width;
            element.Height = position.Height;
            Canvas.SetLeft(element, position.X);
            Canvas.SetTop(element, position.Y);
            WidgetMap.Children.Add(element);
        }
        foreach (var monitor in monitors)
        {
            var outline = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), IsHitTestVisible = false };
            outline.SetResourceReference(Border.BorderBrushProperty, "HabitControlLine");
            outline.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken");
            Place(outline, Transform(monitor.WorkPixels));
        }
        foreach (var card in cards.Where(card => card.Status == WidgetCardState.Open && !card.ScreenBounds.IsEmpty)
            .OrderByDescending(card => card.ScreenBounds.Width * card.ScreenBounds.Height))
        {
            var bounds = Rect.Intersect(area, card.ScreenBounds);
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
            var button = Chip("", card.Entry.Label + " 선택", "XLWidgetMap-" + card.Entry.Id, card.Entry == selectedWidget, () => SelectWidget(card.Entry), 320);
            button.IsTabStop = false;
            button.Padding = new Thickness(0);
            button.MinHeight = button.MinWidth = 0;
            button.Margin = new Thickness(0);
            Place(button, Transform(bounds));
        }
    }

    private void PaintWidgetLayouts(string[] names)
    {
        if (WidgetLayouts.Children.OfType<Button>().Select(button => button.Tag as string).SequenceEqual(names)) return;
        WidgetLayouts.Children.Clear();
        foreach (var name in names)
        {
            var chip = Chip(name, name + " 배치 적용", "XLWidgetLayout-" + name, false, () => WidgetFeedback(() =>
            {
                widgetSettings?.ApplyLayout(name, RememberWidgetEdit);
                SelectWidgetLayout(name);
            }), 165);
            chip.Tag = name;
            WidgetLayouts.Children.Add(chip);
        }
    }

    private void SelectWidgetLayout(string name)
    {
        ReleaseWidgetPanel();
        selectedLayout = name;
        var field = new TextBox { Text = name, MaxLength = WidgetLayoutPreset.MaxNameLength };
        field.SetResourceReference(StyleProperty, "WidgetManagerSearch");
        AutomationProperties.SetName(field, "배치 이름");
        var title = new TextBlock { Text = "배치 이름", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 3) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        AutomationProperties.SetLabeledBy(field, title);
        void Rename() => WidgetFeedback(() =>
        {
            if (selectedLayout == name && widgetSettings?.RenameLayout(name, field.Text, RememberWidgetEdit) == true)
                SelectWidgetLayout(field.Text.Trim());
        });
        field.LostKeyboardFocus += (_, _) => Rename();
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Rename();
        };
        widgetSecondary = new StackPanel { Children = { title, field } };
        InspectorContent.Content = widgetSecondary;
        RefreshWidgetTab();
    }

    private void WidgetFeedback(Action run)
    {
        try { run(); }
        catch (Exception error) when (ExpectedError(error) || error is System.ComponentModel.Win32Exception)
        {
            Say("! " + ErrorText(error), warning: true);
            if (InWidgetSettings) RefreshWidgetTab();
        }
    }

    private void RememberWidgetEdit(WidgetOptionEdit edit)
    {
        if (!InWidgetSettings) return;
        widgetUndo.Add(edit);
        if (widgetUndo.Count > 60) widgetUndo.RemoveAt(0);
        widgetRedo.Clear();
        widgetNotice = edit;
        ShowUndoNotice(edit.Message, edit.Message);
        SyncHistoryButtons();
    }

    private void ApplyWidgetHistory(bool redo)
    {
        var from = redo ? widgetRedo : widgetUndo;
        var to = redo ? widgetUndo : widgetRedo;
        if (!InWidgetSettings || from.LastOrDefault() is not { } entry) return;
        WidgetFeedback(() =>
        {
            if (!(redo ? entry.Redo() : entry.Undo())) return;
            from.RemoveAt(from.Count - 1);
            to.Add(entry);
            HideLayoutNotice();
            Say(redo ? "✓ 위젯 설정을 다시 적용했어요" : "✓ 위젯 설정을 되돌렸어요");
            RefreshWidgetTab();
        });
    }
}
