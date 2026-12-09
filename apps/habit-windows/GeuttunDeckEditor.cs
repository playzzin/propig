using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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

    private static Button Command(string label, Action run, bool primary = false, Style? secondaryStyle = null)
    {
        var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(8, 4, 8, 4) };
        if (!primary && secondaryStyle != null) button.Style = secondaryStyle;
        else button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "HabitPrimaryButton" : "HabitButton");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private static TextBox Field(string name, string value, int max)
    {
        var field = new TextBox { Text = value, MaxLength = max, MinHeight = 30, Padding = new Thickness(7, 4, 7, 4) };
        field.SetResourceReference(FrameworkElement.StyleProperty, "WidgetManagerSearch");
        AutomationProperties.SetName(field, name);
        return field;
    }

    private static ComboBox Choices(string name, IEnumerable<(string Id, string Name)> values, string? selected)
    {
        var combo = new ComboBox { MinHeight = 31 };
        combo.SetResourceReference(FrameworkElement.StyleProperty, "WidgetWeatherCities");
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

    internal sealed record EditorSlot(string Name, GeuttunDeckKey? Original, Action<GeuttunDeckKey?> Save, Func<EditorSlot>? Next);

    internal static bool Edit(Window owner, EditorSlot first, IReadOnlyList<GeuttunDeckPage> pages, string? initialAction = null)
    {
        var window = Dialog(owner, first.Name + " 편집", 450, 640);
        bool anySaved = false;
        void Bind(EditorSlot slot, string? kind)
        {
            window.Title = slot.Name + " 편집";
            window.SurfaceName = owner is ProPigWindow { SurfaceName: { } name } ? $"{name} · {window.Title}" : window.Title;
            void Advance()
            {
                anySaved = true;
                try { Bind(slot.Next!(), null); }
                catch (Exception error) when (GeuttunDeckView.ExpectedError(error))
                { throw new InvalidOperationException("현재 키는 저장했습니다. 다음 키를 열 수 없습니다. " + GeuttunDeckView.ErrorText(error), error); }
            }
            var form = BuildForm(window, slot, pages, kind,
                saved: () => { anySaved = true; window.DialogResult = true; },
                advance: slot.Next == null ? null : Advance,
                cancel: () => window.DialogResult = false);
            GeuttunDeckView.ConnectCatalogEditor(window, slot, form);
            window.Content = form.Content;
            if (window.IsLoaded) window.Dispatcher.BeginInvoke(form.FocusName, System.Windows.Threading.DispatcherPriority.Loaded);
            else form.NameField.Loaded += (_, _) => form.FocusName();
        }
        Bind(first, initialAction);
        window.ShowDialog();
        return anySaved;
    }

    internal enum DraftChoice { Save, Discard, Cancel }

    internal static DraftChoice ConfirmDraft(Window owner, string slot, Style chipStyle, bool canSave)
    {
        var window = Dialog(owner, "저장하지 않은 변경", 360, 170);
        var choice = DraftChoice.Cancel;
        Button Pick(string label, DraftChoice result) => Command(label, () =>
        {
            choice = result;
            window.DialogResult = true;
        }, secondaryStyle: chipStyle);
        var body = new StackPanel { Margin = new Thickness(14, 8, 14, 10) };
        body.Children.Add(new TextBlock
        {
            Text = canSave ? $"{slot}의 변경 사항을 저장할까요?" : $"{slot}의 초안을 유지하려면 취소를 선택하세요.",
            TextWrapping = TextWrapping.Wrap
        });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        if (canSave) buttons.Children.Add(Pick("저장", DraftChoice.Save));
        buttons.Children.Add(Pick("저장 안 함", DraftChoice.Discard));
        var cancel = Pick("취소", DraftChoice.Cancel);
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);
        window.Content = body;
        window.Loaded += (_, _) => cancel.Focus();
        window.ShowDialog();
        return choice;
    }

    private sealed class KeyFieldsScrollViewer : ScrollViewer
    {
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (VerticalScrollBarVisibility != ScrollBarVisibility.Disabled) base.OnMouseWheel(e);
        }
    }

    internal sealed record KeyForm(FrameworkElement Content, ScrollViewer Scroll, TextBox NameField, Func<bool> HasDraft,
        Func<bool> SaveDraft, Action RefreshPreview, Action<bool> SetSaveAvailable,
        Func<string, bool> HasDraftForAction, Action<IReadOnlyList<GeuttunDeckPage>> RefreshCatalog)
    {
        internal void FocusName()
        {
            if (!NameField.IsVisible) return;
            NameField.Focus();
            NameField.SelectAll();
        }
    }

    internal static KeyForm BuildForm(Window owner, EditorSlot slot, IReadOnlyList<GeuttunDeckPage> pages, string? initialAction,
        Action saved, Action? advance, Action cancel, Style? inspectorChip = null)
    {
        var original = slot.Original;
        var docked = inspectorChip != null;
        var body = new DockPanel { Margin = docked ? new Thickness(0) : new Thickness(14, 3, 14, 10) };
        Button FormCommand(string label, Action run, bool primary = false) => Command(label, run, primary, inspectorChip);
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        var error = Validation();
        var errorStyle = new Style(typeof(TextBlock));
        var empty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
        empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        errorStyle.Triggers.Add(empty);
        error.Style = errorStyle;
        footer.Children.Add(error);
        var buttons = new Grid();
        buttons.RowDefinitions.Add(new() { Height = GridLength.Auto }); buttons.RowDefinitions.Add(new() { Height = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new()); buttons.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); buttons.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        footer.Children.Add(buttons);
        var preview = new KeyPreview(slot.Name);
        if (!docked)
        {
            DockPanel.SetDock(preview, Dock.Top);
            body.Children.Add(preview);
        }
        var form = new StackPanel { Margin = new Thickness(0, 0, 4, 6) };
        var scroll = new KeyFieldsScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(scroll);
        var search = new StackPanel();
        if (docked)
        {
            form.Children.Add(preview);
            form.Children.Add(search);
        }

        var nameLabel = Label(form, "키 이름");
        var title = Field("키 이름", original?.Title ?? "", 48);
        AutomationProperties.SetLabeledBy(title, nameLabel);
        form.Children.Add(title);
        var actionLabel = Label(form, "누를 때 실행할 동작");
        if (!docked) form.Children.Add(search);
        var main = new ActionPicker(owner, form, pages, "키 동작", new(original?.Action ?? "widget", original?.Target ?? ""), error, inspectorChip);
        AutomationProperties.SetLabeledBy(main.Choice, actionLabel);
        var sequence = new SequenceFields(owner, form, pages, original?.Steps, error, inspectorChip);
        sequence.Show(main.KindId == "sequence");

        Label(form, "누르는 방법");
        var holdLabel = Label(form, "길게 누르면");
        var hold = new ActionPicker(owner, form, pages, holdLabel.Text, original?.Hold ?? new("none", ""), error, inspectorChip,
            unset: "없음", targetContext: holdLabel.Text);
        AutomationProperties.SetLabeledBy(hold.Choice, holdLabel);
        var doubleLabel = Label(form, "두 번 누르면");
        var twice = new ActionPicker(owner, form, pages, doubleLabel.Text, original?.Double ?? new("none", ""), error, inspectorChip,
            unset: "없음", targetContext: doubleLabel.Text);
        AutomationProperties.SetLabeledBy(twice.Choice, doubleLabel);

        string autoTitle = "";
        void SuggestTitle(string value)
        {
            if (string.IsNullOrWhiteSpace(title.Text) || title.Text == autoTitle) { autoTitle = value; title.Text = value; }
        }
        main.SuggestTitle = SuggestTitle;
        var refreshSearch = AddSearch(search, pages, main.ApplyPick, inspectorChip);
        void RefreshCatalog(IReadOnlyList<GeuttunDeckPage> availablePages)
        {
            main.RefreshPages(availablePages);
            hold.RefreshPages(availablePages);
            twice.RefreshPages(availablePages);
            sequence.RefreshPages(availablePages);
            refreshSearch(availablePages);
        }

        var colorLabel = Label(form, "키 색상");
        var colors = new WrapPanel();
        form.Children.Add(colors);
        var color = Field("키 색상 코드", original?.Color ?? Swatches[0].Color, 7);
        AutomationProperties.SetLabeledBy(color, colorLabel);
        colors.Children.Add(color);
        color.Width = 88;
        color.Margin = new Thickness(0, 2, 4, 2);
        foreach (var swatch in Swatches)
        {
            var pick = FormCommand(swatch.Name, () => color.Text = swatch.Color);
            pick.Padding = new Thickness(4);
            pick.Width = 31;
            pick.MinHeight = 30;
            pick.ToolTip = swatch.Name;
            pick.Content = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7),
                Background = (Brush)new BrushConverter().ConvertFromString(swatch.Color)! };
            colors.Children.Add(pick);
        }

        var iconLabel = Label(form, "아이콘");
        var graphics = new DockPanel();
        form.Children.Add(graphics);
        var symbol = Choices("기본 아이콘", Symbols.Select(s => (s.Id, s.Name)), original?.Icon);
        AutomationProperties.SetLabeledBy(symbol, iconLabel);
        graphics.Children.Add(symbol);
        string? image = original?.Image;
        var pictureButtons = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        form.Children.Add(pictureButtons);
        Button restore = null!;
        restore = FormCommand("기본 아이콘 사용", () => { image = null; ShowIcon(); });
        var pickImage = FormCommand("이미지 선택…", () =>
        {
            var files = new OpenFileDialog { Title = "키 아이콘 이미지 선택", Filter = "키 이미지|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico", CheckFileExists = true };
            if (files.ShowDialog(owner) != true) return;
            TrySave(() => { image = GeuttunDeckArtwork.Import(files.FileName, legacyFormats: true); ShowIcon(); error.Text = ""; }, error);
        });
        pictureButtons.Children.Add(pickImage);
        pictureButtons.Children.Add(restore);
        GeuttunDeckKey Draft()
        {
            return new(title.Text, main.KindId, main.Target, color.Text, Selection(symbol), image,
                hold.OptionalStep, twice.OptionalStep, main.KindId == "sequence" ? sequence.Steps : null);
        }
        void ShowIcon()
        {
            var draft = Draft();
            preview.Update(draft with { Color = draft.Color.Trim() }, main.TargetName);
            restore.Visibility = image != null ? Visibility.Visible : Visibility.Collapsed;
            symbol.IsEnabled = image == null;
        }
        // A newly picked target gets the same artwork as a drop. Preserve the user's styling on an existing key.
        if (original == null)
        {
            var autoColor = color.Text; var autoIcon = Selection(symbol); string? autoImage = image;
            main.SuggestArtwork = draft =>
            {
                if (color.Text == autoColor) color.Text = autoColor = draft.Color;
                if (Selection(symbol) == autoIcon)
                {
                    autoIcon = draft.Icon;
                    symbol.SelectedItem = symbol.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, autoIcon));
                }
                if (image == autoImage) image = autoImage = draft.Image;
                ShowIcon();
            };
        }
        main.Changed += () =>
        {
            sequence.Show(main.KindId == "sequence");
            if (main.KindId == "audio")
            {
                var audio = AudioKey(main.Target);
                SuggestTitle(audio.Title);
                main.SuggestArtwork?.Invoke(audio);
            }
            else if (main.KindId == "sequence") SuggestTitle("연속 동작");
            ShowIcon();
        };
        hold.Changed += ShowIcon;
        twice.Changed += ShowIcon;
        sequence.Changed += ShowIcon;
        title.TextChanged += (_, _) => ShowIcon();
        color.TextChanged += (_, _) => ShowIcon();
        symbol.SelectionChanged += (_, _) => ShowIcon();
        var baseline = Draft();
        if (initialAction != null) Choose(main.Choice, initialAction);
        ShowIcon();
        Button? clear = null;
        if (original != null)
        {
            clear = FormCommand("키 비우기", () =>
            {
                if (MessageBox.Show(owner, $"‘{original.Title}’ 키를 비울까요?", "키 비우기", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                    TrySave(() => { slot.Save(null); baseline = Draft(); saved(); }, error);
            });
            clear.HorizontalAlignment = HorizontalAlignment.Left;
            buttons.Children.Add(clear);
        }

        bool SaveDraft()
        {
            error.Text = "";
            var draft = Draft();
            if (KeyLogicError(draft) is { } problem)
            {
                ShowValidation(error, "! " + problem);
                return false;
            }
            if (draft.Action == "hotkey" && draft.Target.Length == 0)
            {
                ShowValidation(error, "! 사용할 단축키를 먼저 입력해 주세요.");
                return false;
            }
            if (string.IsNullOrWhiteSpace(draft.Title))
            {
                if (draft.Action == "web" && !TrySave(() => SuggestTitle(GeuttunDeckDropTargets.FromText(draft.Target).Title), error))
                    return false;
                if (draft.Action == "hotkey") SuggestTitle(draft.Target);
            }
            draft = Draft();
            if (!TrySave(() => slot.Save(draft with { Title = draft.Title.Trim(), Color = draft.Color.Trim() }), error))
                return false;
            baseline = draft;
            return true;
        }
        void SaveThen(Action finish)
        {
            if (SaveDraft()) TrySave(finish, error);
        }

        var dismiss = FormCommand(docked ? "되돌리기" : "취소", cancel);
        dismiss.IsCancel = !docked;
        var accept = FormCommand("저장", () => SaveThen(saved), primary: true);
        accept.IsDefault = !docked;
        var next = FormCommand("저장 후 다음 키", () => { if (advance != null) SaveThen(advance); });
        next.IsEnabled = advance != null;
        next.ToolTip = next.IsEnabled ? "현재 키를 저장하고 다음 번호의 키를 편집합니다." : "마지막 키입니다.";
        if (!docked && !next.IsEnabled) next.ToolTip = "마지막 키입니다. 저장을 눌러 편집을 마치세요.";
        ToolTipService.SetShowOnDisabled(next, true);
        AutomationProperties.SetHelpText(next, (string)next.ToolTip);
        dismiss.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(accept, 2); Grid.SetColumn(next, 3);
        buttons.Children.Add(dismiss); buttons.Children.Add(accept); buttons.Children.Add(next);
        void FitButtons()
        {
            var narrow = original != null && buttons.ActualWidth < 320;
            Grid.SetColumn(dismiss, narrow ? 3 : 1);
            Grid.SetRow(accept, narrow ? 1 : 0); Grid.SetRow(next, narrow ? 1 : 0);
        }
        buttons.SizeChanged += (_, _) => FitButtons();
        FitButtons();
        return new KeyForm(body, scroll, title, () => Draft() != baseline, SaveDraft, ShowIcon, available =>
        {
            accept.IsEnabled = available;
            next.IsEnabled = available && advance != null;
            if (clear != null) clear.IsEnabled = available;
        }, kind => original == null && main.KindId == kind && (initialAction == kind || Draft() != baseline), RefreshCatalog);
    }
}
