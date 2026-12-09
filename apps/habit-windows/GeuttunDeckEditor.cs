using System.IO;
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
        var action = ActionChoices(original?.Action ?? "widget");
        AutomationProperties.SetLabeledBy(action, actionLabel);
        form.Children.Add(action);
        var targetLabel = Label(form, "위젯");
        var targets = new DockPanel();
        form.Children.Add(targets);
        var widget = Choices("열 위젯", GeuttunDeckStore.WidgetTargets.Select(kv => (kv.Key, kv.Value)), original?.Target);
        var page = Choices("이동할 페이지", pages.Select(p => (p.Id, p.Name)), original?.Target);
        string autoTitle = "";
        void SuggestTitle(string value)
        {
            if (string.IsNullOrWhiteSpace(title.Text) || title.Text == autoTitle) { autoTitle = value; title.Text = value; }
        }
        Action paint = () => { };
        GeuttunDeckShortcutField MakeHotkey(string? value)
        {
            var field = new GeuttunDeckShortcutField(value, name => { SuggestTitle(name); paint(); });
            field.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler((_, _) => paint()), true);
            field.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => paint()), true);
            return field;
        }
        var hotkey = MakeHotkey(original?.Action == "hotkey" ? original.Target : null);
        var address = Field("동작 대상", "", 2048);
        foreach (var field in new FrameworkElement[] { widget, page, address })
            AutomationProperties.SetLabeledBy(field, targetLabel);
        var lastAction = "";
        var drafts = new Dictionary<string, string>();
        Action<GeuttunDeckKey>? suggestArtwork = null;
        var browse = FormCommand("찾아보기…", () =>
        {
            string? path = null;
            if (Selection(action) == "folder")
            {
                var picker = new OpenFolderDialog { Title = "열 폴더 선택" };
                if (picker.ShowDialog(owner) == true) path = picker.FolderName;
            }
            else
            {
                var app = Selection(action) == "app";
                var picker = new OpenFileDialog { Title = app ? "Windows 앱 또는 바로가기 선택" : "열 파일이나 링크 선택",
                    Filter = app ? "앱 · 바로가기|*.exe;*.lnk|모든 파일|*.*" : "모든 파일|*.*", CheckFileExists = true, DereferenceLinks = false };
                if (picker.ShowDialog(owner) == true) path = picker.FileName;
            }
            if (path == null) return;
            TrySave(() =>
            {
                var draft = Selection(action) == "reveal" && WindowsLaunchTarget.ResolveContainingFolder(path) != null
                    ? new GeuttunDeckKey(Path.GetFileName(path), "reveal", path, "#51412C", "folder")
                    : GeuttunDeckDropTargets.FromPath(path);
                drafts[draft.Action] = draft.Target;
                action.SelectedItem = action.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, draft.Action));
                address.Text = draft.Target;
                SuggestTitle(draft.Title);
                suggestArtwork?.Invoke(draft);
                error.Text = "";
            }, error);
        });
        DockPanel.SetDock(browse, Dock.Right);
        if (original != null) drafts[original.Action] = original.Target;
        void ShowTarget()
        {
            if (lastAction is "app" or "folder" or "web" or "file" or "reveal") drafts[lastAction] = address.Text;
            lastAction = Selection(action);
            targets.Children.Clear();
            var navigation = lastAction is "next-page" or "previous-page" or "none" or "layouts";
            targets.Visibility = targetLabel.Visibility = navigation ? Visibility.Collapsed : Visibility.Visible;
            if (navigation) return;
            if (lastAction == "widget") { targetLabel.Text = "위젯"; targets.Children.Add(widget); return; }
            if (lastAction == "page") { targetLabel.Text = "페이지"; targets.Children.Add(page); return; }
            if (lastAction == "hotkey") { targetLabel.Text = "단축키"; targets.Children.Add(hotkey); return; }
            targetLabel.Text = lastAction switch { "web" => "웹 주소", "app" => "실행 파일 또는 바로가기", "file" => "열 파일", "reveal" => "위치를 열 파일", _ => "폴더" };
            address.Text = drafts.GetValueOrDefault(lastAction) ?? "";
            if (lastAction is "app" or "folder" or "file" or "reveal") targets.Children.Add(browse);
            targets.Children.Add(address);
        }
        string Target(string kind) => kind switch { "widget" => Selection(widget), "hotkey" => hotkey.Value, "page" => Selection(page),
            "next-page" or "previous-page" or "none" or "layouts" => "", _ => address.Text.Trim() };
        action.SelectionChanged += (_, _) => { ShowTarget(); paint(); };
        ShowTarget();
        var refreshSearch = AddSearch(search, pages, pick =>
        {
            if (pick.Target != null)
            {
                if (pick.Action == "widget") Choose(widget, pick.Target);
                else if (pick.Action == "page") Choose(page, pick.Target);
                else if (pick.Action == "hotkey") hotkey = MakeHotkey(pick.Target);
                SuggestTitle(pick.Name);
            }
            if (Selection(action) == pick.Action) ShowTarget(); else Choose(action, pick.Action);
            paint();
            if (pick.Action == "widget") widget.Focus();
            else if (pick.Action == "page") page.Focus();
            else if (pick.Action == "hotkey") hotkey.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
            else if (targets.IsVisible) address.Focus();
            else action.Focus();
        }, inspectorChip);
        void RefreshCatalog(IReadOnlyList<GeuttunDeckPage> availablePages)
        {
            var selected = page.SelectedItem as ComboBoxItem;
            page.Items.Clear();
            foreach (var entry in availablePages)
                page.Items.Add(new ComboBoxItem { Tag = entry.Id, Content = entry.Name });
            if (selected?.Tag is string target)
            {
                Choose(page, target);
                if (page.SelectedItem == null)
                {
                    // Keep a removed target in the draft until the user picks another page.
                    selected.IsEnabled = false;
                    page.Items.Add(selected);
                    page.SelectedItem = selected;
                }
            }
            else if (page.Items.Count > 0) page.SelectedIndex = 0;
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
            var kind = Selection(action);
            return new(title.Text, kind, Target(kind), color.Text, Selection(symbol), image);
        }
        void ShowIcon()
        {
            var draft = Draft();
            var readable = draft.Action switch
            {
                "widget" => (widget.SelectedItem as ComboBoxItem)?.Content as string ?? "",
                "page" => (page.SelectedItem as ComboBoxItem)?.Content as string ?? "",
                _ => draft.Target
            };
            preview.Update(draft with { Color = draft.Color.Trim() }, readable);
            restore.Visibility = image != null ? Visibility.Visible : Visibility.Collapsed;
            symbol.IsEnabled = image == null;
        }
        // A newly picked target gets the same artwork as a drop. Preserve the user's styling on an existing key.
        if (original == null)
        {
            var autoColor = color.Text; var autoIcon = Selection(symbol); string? autoImage = image;
            suggestArtwork = draft =>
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
        paint = ShowIcon;
        title.TextChanged += (_, _) => paint();
        address.TextChanged += (_, _) => paint();
        page.SelectionChanged += (_, _) => paint();
        widget.SelectionChanged += (_, _) => paint();
        color.TextChanged += (_, _) => ShowIcon();
        symbol.SelectionChanged += (_, _) => ShowIcon();
        var baseline = Draft();
        if (initialAction != null) Choose(action, initialAction);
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
        }, kind => Selection(action) == kind && (initialAction == kind || Draft() != baseline), RefreshCatalog);
    }
}
