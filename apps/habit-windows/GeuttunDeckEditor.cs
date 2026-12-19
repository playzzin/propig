using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProPig.Habits;

internal static partial class GeuttunDeckEditor
{
    private static readonly (string Id, string Name, string Glyph)[] Symbols =
    [
        ("grid", "위젯", "\uECA5"), ("clock", "시계", "\uE917"), ("star", "별", "\uE734"),
        ("folder", "폴더", "\uE8B7"), ("globe", "웹", "\uE774"), ("app", "앱", "\uE71D"),
        ("music", "음악", "\uE8D6"), ("note", "메모", "\uE70B"), ("arrow", "화살표", "\uE72A"),
        ("chart", "차트", "\uE9EC")
    ];

    private static readonly (string Name, string Color)[] Swatches =
    [
        ("민트", "#79E4B5"), ("하늘", "#75BCFF"), ("라일락", "#BC9BFA"),
        ("살구", "#FFA778"), ("분홍", "#F991B4"), ("노랑", "#F1CE67")
    ];
    internal static Brush OnColor(SolidColorBrush brush)
    {
        // WPF ScRGB channels are linear. Pick whichever foreground has greater WCAG contrast.
        var color = brush.Color;
        return .2126 * color.ScR + .7152 * color.ScG + .0722 * color.ScB > .179 ? Brushes.Black : Brushes.White;
    }

    internal static FrameworkElement Graphic(string? id, double size, Brush? ink = null, bool previous = false)
    {
        if (id == "chart")
        {
            var bar = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1,17 v-6 h3 v6 Z M7,17 V6 h3 v11 Z M13,17 V1 h3 v16 Z"),
                Width = size * .78, Height = size * .78, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (ink == null) bar.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "HabitText"); else bar.Fill = ink;
            return bar;
        }
        var glyph = id == "arrow" && previous ? "\uE72B" : Symbols.FirstOrDefault(symbol => symbol.Id == id).Glyph ?? Symbols[0].Glyph;
        return Glyph(glyph, size, ink);
    }

    internal static TextBlock Glyph(string glyph, double size, Brush? ink = null)
    {
        var text = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (ink == null) text.SetResourceReference(TextBlock.ForegroundProperty, "HabitText"); else text.Foreground = ink;
        return text;
    }

    private static ProPigWindow Dialog(Window owner, string title, double width, double height) =>
        new(title, width, height, owner is ProPigWindow { SurfaceName: { } name } ? $"{name} · {title}" : title)
    {
        Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 14), MaxWidth = Math.Max(290, SystemParameters.WorkArea.Width - 14)
    };

    private static Button Command(string label, Action? run, bool primary = false, Style? secondaryStyle = null)
    {
        var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(8, 4, 8, 4) };
        if (!primary && secondaryStyle != null) button.Style = secondaryStyle;
        else button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "HabitPrimaryButton" : "XlChip");
        AutomationProperties.SetName(button, label);
        if (run != null) button.Click += (_, _) => run();
        return button;
    }

    internal static void AddSwatches(Panel panel, Style chip, Action<string> apply, bool multiple = false)
    {
        foreach (var swatch in Swatches)
        {
            var label = multiple ? $"선택한 키에 {swatch.Name}색 적용" : swatch.Name;
            var pick = Command(label, () => apply(swatch.Color), secondaryStyle: chip);
            pick.Padding = new Thickness(4);
            pick.Width = 31;
            pick.MinHeight = 30;
            pick.ToolTip = label;
            pick.Content = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7),
                Background = (Brush)new BrushConverter().ConvertFromString(swatch.Color)! };
            panel.Children.Add(pick);
        }
    }

    private static TextBox Field(string name, string value, int max, bool autoSave = false)
    {
        var field = new TextBox { Text = value, MaxLength = max, MinHeight = 30, Padding = new Thickness(7, 4, 7, 4) };
        field.IsUndoEnabled = !autoSave;
        field.SetResourceReference(FrameworkElement.StyleProperty, "WidgetManagerSearch");
        field.SetResourceReference(Control.BorderBrushProperty, "WidgetFlatEdge");
        AutomationProperties.SetName(field, name);
        return field;
    }

    private static ComboBox Choices(string name, IEnumerable<(string Id, string Name)> values, string? selected)
    {
        var combo = new ComboBox { MinHeight = 31 };
        combo.SetResourceReference(FrameworkElement.StyleProperty, "XlList");
        AutomationProperties.SetName(combo, name);
        foreach (var (id, caption) in values)
        {
            var item = new ComboBoxItem { Tag = id, Content = caption };
            combo.Items.Add(item);
            if (id == selected) combo.SelectedItem = item;
        }
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0) combo.SelectedIndex = 0;
        return combo;
    }

    private static string Selection(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
    private static TextBlock Label(Panel panel, string title)
    {
        var label = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        panel.Children.Add(label);
        return label;
    }

    private static TextBlock Validation()
    {
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 2, 4) };
        message.SetResourceReference(TextBlock.ForegroundProperty, "GeuttunBrushStatusAttention");
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        var style = new Style(typeof(TextBlock));
        var empty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
        empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        style.Triggers.Add(empty);
        message.Style = style;
        return message;
    }

    private static bool TrySave(Action apply, TextBlock error)
    {
        try { apply(); return true; }
        catch (Exception e) when (GeuttunDeckView.ExpectedError(e))
        {
            ShowValidation(error, "! " + GeuttunDeckView.ErrorText(e));
            return false;
        }
    }

    private static void ShowValidation(TextBlock error, string message)
    {
        error.Text = message;
        UIElementAutomationPeer.FromElement(error)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal static bool PageName(Window owner, string caption, string initial, Action<string> apply, string fieldLabel = "페이지 이름")
    {
        var window = Dialog(owner, caption, 375, 235);
        window.MinHeight = 215;
        var panel = new StackPanel { Margin = new Thickness(16, 8, 16, 12) };
        Label(panel, fieldLabel);
        var input = Field(fieldLabel, initial, GeuttunDeckStore.PageNameLimit);
        panel.Children.Add(input);
        var error = Validation();
        panel.Children.Add(error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Command("취소", () => window.DialogResult = false);
        cancel.IsCancel = true;
        var accept = Command("저장", () =>
        {
            if (TrySave(() => apply(input.Text.Trim()), error)) window.DialogResult = true;
            else input.Focus();
        }, true);
        accept.IsDefault = true;
        actions.Children.Add(cancel);
        actions.Children.Add(accept);
        panel.Children.Add(actions);
        window.Content = panel;
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return window.ShowDialog() == true;
    }


    private sealed class KeyFieldsScrollViewer : ScrollViewer
    {
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (VerticalScrollBarVisibility != ScrollBarVisibility.Disabled) base.OnMouseWheel(e);
        }
    }

    internal sealed record GroupEditor(Action? Create, Action? Open, bool CloseAfterRun, Action<bool>? SetCloseAfterRun);

    internal sealed record KeyForm(FrameworkElement Content, ScrollViewer Scroll, TextBox NameField, TextBox SearchField, Func<bool> Flush,
        Action Stop, Action RefreshPreview, Action<string> SelectAction, Action<string> QuickAdd, Func<bool> IsPristine)
    {
        internal void FocusSearch(string? text = null)
        {
            if (!SearchField.IsVisible) return;
            SearchField.BringIntoView();
            SearchField.Focus();
            if (text != null) SearchField.Text = text;
            SearchField.CaretIndex = SearchField.Text.Length;
        }

        internal void FocusName()
        {
            if (!NameField.IsVisible) return;
            NameField.Focus();
            NameField.SelectAll();
        }
    }

    internal static KeyForm BuildForm(Window owner, string slot, GeuttunDeckKey? original, IReadOnlyList<GeuttunDeckPage> pages,
        Style chip, Action<GeuttunDeckKey, object?> save, Action runKey, Action? previous, Action? next,
        bool advancedExpanded, Action<bool> rememberAdvanced, Func<string, string?>? shortcutReferences = null,
        GroupEditor? groupEditor = null, Action<string>? openWidgetSettings = null,
        Func<IReadOnlyList<LauncherGroupChoice>>? launcherChoices = null, IReadOnlyList<(string Id, string Name)>? profiles = null)
    {
        var body = new DockPanel();
        Button FormCommand(string label, Action? run = null) => Command(label, run, secondaryStyle: chip);
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        var error = Validation();
        footer.Children.Add(error);
        var row = new DockPanel();
        footer.Children.Add(row);
        var navigation = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(navigation, Dock.Right);
        row.Children.Add(navigation);
        var saveState = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(2, 0, 4, 0), FontSize = 11.5, FontWeight = FontWeights.SemiBold
        };
        AutomationProperties.SetAutomationId(saveState, "XLKeySaveState");
        var retrySave = FormCommand("다시 저장");
        retrySave.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(retrySave, "XLKeyRetrySave");
        row.Children.Add(new Grid { Children = { saveState, retrySave } });
        string committed = "자동 저장";
        void Report(string text, bool retry = false)
        {
            if (saveState.Text == text) return;
            saveState.Text = text;
            saveState.ToolTip = text == "자동 저장" ? "입력을 멈추면 이 PC에 저장해요." : text;
            saveState.SetResourceReference(TextBlock.ForegroundProperty, text switch
            {
                "저장됨" => "GeuttunBrushStatusApplied",
                "확인 필요" or "대상 필요" => "GeuttunBrushStatusAttention",
                _ => "HabitMuted"
            });
            retrySave.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
            saveState.Visibility = retry ? Visibility.Collapsed : Visibility.Visible;
        }
        Report(committed);
        void Move(string label, Action? move)
        {
            var button = FormCommand(label, () => move?.Invoke());
            button.IsEnabled = move != null;
            navigation.Children.Add(button);
        }
        Move("이전 키 ‹", previous);
        Move("다음 키 ›", next);

        var form = new StackPanel { Margin = new Thickness(0, 0, 4, 6) };
        var scroll = new KeyFieldsScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.SetResourceReference(FrameworkElement.StyleProperty, "HabitScrollViewer");
        body.Children.Add(scroll);
        var run = FormCommand("▶ 실행해 보기", runKey);
        ToolTipService.SetShowOnDisabled(run, true);
        var preview = new KeyPreview(slot, run);
        var search = new StackPanel();
        if (original == null) form.Children.Add(search);
        form.Children.Add(preview);
        var nameLabel = Label(form, "키 이름");
        var title = Field("키 이름", original?.Title ?? "", GeuttunDeckTargets.LabelLimit, autoSave: true);
        AutomationProperties.SetLabeledBy(title, nameLabel);
        form.Children.Add(title);
        if (original != null)
        {
            search.Margin = new Thickness(0, 10, 0, 0);
            form.Children.Add(search);
        }
        var actionLabel = Label(form, "누를 때 실행할 동작");
        var main = new ActionPicker(owner, form, pages, "키 동작", new(original?.Action ?? "none", original?.Target ?? ""), error, chip,
            shortcutReferences: shortcutReferences, launcherChoices: launcherChoices, profiles: profiles);
        AutomationProperties.SetLabeledBy(main.Choice, actionLabel);
        var configureWidget = FormCommand("이 위젯 설정 →", () => openWidgetSettings?.Invoke(main.Target));
        void WidgetLink() => configureWidget.Visibility =
            openWidgetSettings != null && main.KindId == "widget" && main.Target.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        WidgetLink();
        form.Children.Add(configureWidget);
        var sequence = new SequenceFields(owner, form, pages, original?.Steps, error, chip, shortcutReferences);
        sequence.Show(main.KindId == "sequence");
        bool quickReplacement = false;
        void ChooseFromCatalog(Pick pick)
        {
            quickReplacement = pick.Quick;
            if (pick.Action == "group") groupEditor?.Create?.Invoke();
            else main.ApplyPick(pick);
        }
        var searchField = AddSearch(search, pages, ChooseFromCatalog, chip, groupEditor?.Create != null, () => main.KindId, out var refreshTiles);
        if (groupEditor?.Open is { } openGroup)
            form.Children.Add(FormCommand("키 폴더 열어 편집", openGroup));

        var colorLabel = Label(form, "키 색상");
        var colors = new WrapPanel();
        form.Children.Add(colors);
        var color = Field("키 색상 코드", original?.Color ?? Swatches[0].Color, 7, autoSave: true);
        AutomationProperties.SetLabeledBy(color, colorLabel);
        colors.Children.Add(color);
        color.Width = 88;
        color.Margin = new Thickness(0, 2, 4, 2);
        var colorHint = Validation();
        form.Children.Add(colorHint);

        var iconLabel = Label(form, "아이콘");
        var symbol = Choices("기본 아이콘", Symbols.Select(s => (s.Id, s.Name)), original?.Icon);
        AutomationProperties.SetLabeledBy(symbol, iconLabel);
        form.Children.Add(symbol);
        string? image = original?.Image;
        var pictureButtons = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        form.Children.Add(pictureButtons);
        var pickImage = FormCommand("이미지 선택…");
        var restore = FormCommand("기본 아이콘 사용");
        pictureButtons.Children.Add(pickImage);
        pictureButtons.Children.Add(restore);

        var advancedFields = new StackPanel { Margin = new Thickness(7, 0, 0, 5) };
        var advancedHeader = new StackPanel();
        advancedHeader.Children.Add(new TextBlock { Text = "고급", FontWeight = FontWeights.SemiBold });
        var summary = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        summary.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        advancedHeader.Children.Add(summary);
        var advanced = new Expander { Header = advancedHeader, Content = advancedFields, IsExpanded = advancedExpanded,
            Margin = new Thickness(0, 10, 0, 0) };
        advanced.SetResourceReference(Control.ForegroundProperty, "HabitText");
        AutomationProperties.SetName(advanced, "고급");
        AutomationProperties.SetAutomationId(advanced, "XLAdvancedOptions");
        form.Children.Add(advanced);
        if (groupEditor?.SetCloseAfterRun is { } setClose)
        {
            var close = new CheckBox { Content = "실행 후 닫기", IsChecked = groupEditor.CloseAfterRun };
            close.SetResourceReference(Control.ForegroundProperty, "HabitText");
            close.Click += (_, _) => setClose(close.IsChecked == true);
            advancedFields.Children.Add(close);
        }
        Label(advancedFields, "누르는 방법");
        var holdLabel = Label(advancedFields, "길게 누르면");
        var hold = new ActionPicker(owner, advancedFields, pages, holdLabel.Text, original?.Hold ?? new("none", ""), error, chip,
            step: true, targetContext: holdLabel.Text, shortcutReferences: shortcutReferences);
        AutomationProperties.SetLabeledBy(hold.Choice, holdLabel);
        var doubleLabel = Label(advancedFields, "두 번 누르면");
        var twice = new ActionPicker(owner, advancedFields, pages, doubleLabel.Text, original?.Double ?? new("none", ""), error, chip,
            step: true, targetContext: doubleLabel.Text, shortcutReferences: shortcutReferences);
        AutomationProperties.SetLabeledBy(twice.Choice, doubleLabel);

        GeuttunDeckKey Draft() => new(title.Text, main.KindId, main.Target, color.Text.Trim(), Selection(symbol), image,
            hold.OptionalStep, twice.OptionalStep, main.KindId == "sequence" ? sequence.Steps : null)
        {
            Look = original?.Look,
            ButtonLocked = original?.ButtonLocked ?? false
        };
        var baseline = Draft();
        var savedColor = baseline.Color;
        var timer = new DispatcherTimer(DispatcherPriority.Background, body.Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        TextBox? pendingText = null, composing = null;
        object? editGroup = null;
        bool updating = false, stopped = false;

        static bool ValidColor(string value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);
        string EffectiveTitle(GeuttunDeckKey draft)
        {
            var name = draft.Title.Trim();
            if (GeuttunDeckTargets.ValidLabel(name)) return name;
            name = draft.Action == "web" && draft.MissingTarget() == null && Uri.TryCreate(draft.Target, UriKind.Absolute, out var url)
                ? url.Host : Kind(draft.Action).Name;
            return GeuttunDeckTargets.ValidLabel(name) ? name : slot;
        }

        void ShowPreview()
        {
            var draft = Draft();
            bool automatic = string.IsNullOrWhiteSpace(draft.Title) && draft.Action != "none";
            nameLabel.Text = automatic ? "키 이름 · 비우면 자동" : "키 이름";
            preview.Update(automatic ? draft with { Title = EffectiveTitle(draft) } : draft, main.TargetName);
            refreshTiles();
            restore.Content = draft.Action == "web" ? "사이트 로고 사용" : "기본 아이콘 사용";
            restore.Visibility = image != null || draft.Action == "web" && draft.Icon != "globe" ? Visibility.Visible : Visibility.Collapsed;
            symbol.IsEnabled = image == null;
            var hint = draft.MissingTarget();
            var disabledReason = draft.Action == "none" ? "동작 없음" : hint;
            run.IsEnabled = disabledReason == null;
            run.ToolTip = disabledReason;
            AutomationProperties.SetHelpText(run, disabledReason ?? "");
            sequence.ShowHint(draft.Steps == null ? null : hint);
            summary.Text = $"길게: {Kind(hold.KindId).Name} · 두 번: {Kind(twice.KindId).Name}";
            AutomationProperties.SetHelpText(advanced, summary.Text);
            summary.Visibility = !advanced.IsExpanded && (draft.Hold != null || draft.Double != null)
                ? Visibility.Visible : Visibility.Collapsed;
            colorHint.Text = ValidColor(draft.Color) ? "" : "#RRGGBB 형식으로 입력하면 색상을 바꿀 수 있어요.";
        }

        bool Flush()
        {
            timer.Stop();
            if (stopped || updating) return true;
            var draft = Draft();
            if (draft == baseline)
            {
                error.Text = "";
                Report(committed);
                return true;
            }
            // An empty target is an in-progress replacement, not a request to delete a
            // working binding (or its entire child page). Keep the last committed draft.
            var previous = baseline.ForStorage();
            var candidate = draft.ForStorage();
            var losesBinding = previous.Action != "none" && draft.Action != "none" &&
                (candidate.Action == "none" || draft.Action == "sequence" && draft.MissingTarget() != null &&
                    (previous.Action != "sequence" || (candidate.Steps?.Count ?? 0) < previous.Steps!.Count));
            var losesGesture = previous.Hold != null && draft.Hold != null && candidate.Hold == null ||
                               previous.Double != null && draft.Double != null && candidate.Double == null;
            if (losesBinding || losesGesture ||
                (quickReplacement || draft.Action == "launcher-group") && draft.Action != baseline.Action && draft.MissingTarget() != null)
            {
                error.Text = losesBinding || losesGesture ? "대상을 입력하면 저장됩니다. 그전까지 기존 동작은 유지됩니다." :
                    baseline.Action == "none" ? "대상을 정하면 이 키에 등록됩니다." : "대상을 정하면 기존 동작이 바뀝니다.";
                Report("대상 필요");
                return true;
            }

            GeuttunDeckStep Clean(GeuttunDeckStep step) =>
                GeuttunDeckKeyLogic.TargetHint(step.Action, step.Target) == null ? step : step with { Target = "" };
            var name = EffectiveTitle(draft);
            // Unfinished actions are saved as none so earlier versions still open the layout; the panel keeps the choice.
            var value = (draft with
            {
                Title = name,
                Target = draft.Action == "sequence" ? "" : Clean(new(draft.Action, draft.Target)).Target,
                Color = ValidColor(draft.Color) ? draft.Color : savedColor,
                Hold = draft.Hold == null ? null : Clean(draft.Hold),
                Double = draft.Double == null ? null : Clean(draft.Double),
                Steps = draft.Steps == null ? null : new(draft.Steps.Select(Clean))
            }).ForStorage();
            if (!TrySave(() => save(value, editGroup), error))
            {
                Report("저장 실패", retry: true);
                if (form.IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox input)
                    input.Dispatcher.InvokeAsync(() =>
                    {
                        if (!stopped && input.IsKeyboardFocusWithin) input.BringIntoView();
                    }, DispatcherPriority.Loaded);
                return false;
            }
            savedColor = value.Color;
            quickReplacement = false;
            baseline = draft;
            bool invalidName = !string.IsNullOrWhiteSpace(draft.Title) && !GeuttunDeckTargets.ValidLabel(draft.Title.Trim());
            bool unfinished = draft.MissingTarget() != null || draft.Hold != null && value.Hold == null ||
                draft.Double != null && value.Double == null;
            committed = !ValidColor(draft.Color) || invalidName ? "확인 필요" : unfinished ? "대상 필요" : "저장됨";
            Report(committed);
            error.Text = "";
            return true;
        }
        retrySave.Click += (_, _) => Flush();

        void Changed(TextBox? field = null)
        {
            if (updating || stopped) return;
            ShowPreview();
            Report("입력 중");
            if (field == null)
            {
                pendingText = null;
                editGroup = null;
                Flush();
                return;
            }
            if (field != pendingText)
            {
                pendingText = field;
                editGroup = new object();
            }
            timer.Stop();
            if (field != composing) timer.Start();
        }

        AddSwatches(colors, chip, value =>
        {
            color.Text = value;
            Changed();
        });
        pickImage.Click += (_, _) =>
        {
            var files = new OpenFileDialog { Title = "키 아이콘 이미지 선택", Filter = "키 이미지|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico", CheckFileExists = true };
            if (files.ShowDialog(owner) != true) return;
            if (TrySave(() => image = GeuttunDeckArtwork.Import(files.FileName, legacyFormats: true), error)) Changed();
        };
        restore.Click += (_, _) =>
        {
            image = null;
            if (main.KindId == "web") Choose(symbol, "globe");
            Changed();
        };
        form.Children.Insert(form.Children.IndexOf(symbol) + 1, IconGallery(chip, id =>
        {
            image = null;
            if (Selection(symbol) == id) Changed();
            else Choose(symbol, id);
        }));

        // A playback key that still has its supplied name follows the chosen item. A typed name always stays.
        string autoTitle = original is { Action: GeuttunDeckActions.Media } &&
            GeuttunDeckMedia.Find(original.Target)?.Title == original.Title ? original.Title : "";
        void SuggestTitle(string value)
        {
            if (!string.IsNullOrWhiteSpace(title.Text) && title.Text != autoTitle) return;
            var wasUpdating = updating;
            updating = true;
            title.Text = autoTitle = value;
            updating = wasUpdating;
        }
        main.SuggestTitle = SuggestTitle;
        // Start a new key with the same artwork as a drop. Keep custom styling on an existing key.
        if (original == null)
        {
            var autoColor = color.Text;
            var autoIcon = Selection(symbol);
            string? autoImage = image;
            main.SuggestArtwork = draft =>
            {
                var wasUpdating = updating;
                updating = true;
                if (color.Text == autoColor) color.Text = autoColor = draft.Color;
                if (Selection(symbol) == autoIcon)
                {
                    autoIcon = draft.Icon;
                    Choose(symbol, autoIcon);
                }
                if (image == autoImage) image = autoImage = draft.Image;
                updating = wasUpdating;
            };
        }
        var previousKind = main.KindId;
        main.Changed += field =>
        {
            WidgetLink();
            updating = true;
            if (main.KindId == "web" && previousKind != "web" && image == null &&
                original is null or { Action: "none" } && Selection(symbol) == "grid")
                Choose(symbol, "globe");
            previousKind = main.KindId;
            sequence.Show(main.KindId == "sequence");
            if (main.KindId == "audio" && main.Target.Length != 0)
            {
                var audio = AudioKey(main.Target);
                SuggestTitle(audio.Title);
                main.SuggestArtwork?.Invoke(audio);
            }
            else if (main.KindId == GeuttunDeckActions.Media && GeuttunDeckMedia.Find(main.Target)?.ToKey() is { } media)
            {
                SuggestTitle(media.Title);
                main.SuggestArtwork?.Invoke(media);
            }
            else if (main.KindId is "launcher-group" or GeuttunDeckActions.Profile && main.Target.Length > 0 &&
                main.TargetName.Length > 0) SuggestTitle(main.TargetName);
            else if (main.KindId == "sequence") SuggestTitle("연속 동작");
            updating = false;
            Changed(field);
        };
        hold.Changed += Changed;
        twice.Changed += Changed;
        sequence.Changed += Changed;
        title.TextChanged += (_, _) => Changed(title);
        color.TextChanged += (_, _) => Changed(color);
        symbol.SelectionChanged += (_, _) => Changed();
        advanced.Expanded += (_, _) => { rememberAdvanced(true); ShowPreview(); };
        advanced.Collapsed += (_, _) => { rememberAdvanced(false); ShowPreview(); };

        timer.Tick += (_, _) => Flush();
        form.AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (pendingText == null || e.OriginalSource != pendingText) return;
            Flush();
            pendingText = composing = null;
            editGroup = null;
        }), handledEventsToo: true);
        void StartComposition(object sender, TextCompositionEventArgs e)
        {
            composing = e.OriginalSource as TextBox;
            if (composing == pendingText) timer.Stop();
        }
        form.AddHandler(TextCompositionManager.PreviewTextInputStartEvent, new TextCompositionEventHandler(StartComposition), true);
        form.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent, new TextCompositionEventHandler(StartComposition), true);
        form.AddHandler(TextCompositionManager.TextInputEvent, new TextCompositionEventHandler((_, e) =>
        {
            if (composing == null || e.OriginalSource != composing) return;
            if (composing == pendingText) timer.Start();
            composing = null;
        }), true);
        ShowPreview();
        return new(body, scroll, title, searchField, Flush, () => { stopped = true; timer.Stop(); }, ShowPreview,
            action => Choose(main.Choice, action), action => ChooseFromCatalog(new(action, null, Kind(action).Name, "", "", Quick:true)),
            () => !stopped && !updating && composing == null && Draft() == baseline);
    }
}
