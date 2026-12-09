using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ProPig.Habits;

internal static class GeuttunDeckEditor
{
    private static readonly (string Id, string Name, string Glyph)[] Symbols =
    [
        ("grid", "위젯", "\uECA5"), ("clock", "시계", "\uE917"), ("star", "별", "\uE734"),
        ("folder", "폴더", "\uE8B7"), ("globe", "웹", "\uE774"), ("app", "앱", "\uE71D"),
        ("music", "음악", "\uE8D6"), ("note", "메모", "\uE70B"), ("arrow", "화살표", "\uE72A"),
        ("chart", "차트", "\uE9EC")
    ];

    private static readonly (string Id, string Name)[] Actions =
    [
        ("widget", "그뚠뎃 위젯 열기"), ("web", "웹 주소 열기"), ("app", "Windows 앱 열기"),
        ("folder", "폴더 열기"), ("next-page", "다음 페이지"), ("previous-page", "이전 페이지")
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

    private static Button Command(string label, Action run, bool primary = false)
    {
        var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(8, 4, 8, 4) };
        button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "HabitPrimaryButton" : "HabitButton");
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
            error.Text = "! " + GeuttunDeckView.ErrorText(e);
            return false;
        }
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

    internal static bool Edit(Window owner, string slotName, GeuttunDeckKey? original, Action<GeuttunDeckKey?> apply, IReadOnlyList<GeuttunDeckPage>? pages = null, string? initialAction = null)
    {
        var window = Dialog(owner, slotName + " 편집", 418, 575);
        var body = new DockPanel { Margin = new Thickness(14, 3, 14, 10) };
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        var error = Validation();
        footer.Children.Add(error);
        var buttons = new DockPanel { LastChildFill = false };
        footer.Children.Add(buttons);
        var form = new StackPanel { Margin = new Thickness(0, 0, 4, 6) };
        body.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        window.Content = body;

        Label(form, "키 이름");
        var title = Field("키 이름", original?.Title ?? "", 48);
        form.Children.Add(title);
        Label(form, "누를 때 실행할 동작");
        var choices = Actions.Concat([("file", "파일 열기"), ("reveal", "파일 위치 열기"), ("page", "지정한 페이지로 이동"), ("hotkey", "Windows · 브라우저 · OBS 단축키"), ("layouts", "저장한 위젯 배치 열기"), ("none", "동작 미지정")]).ToArray();
        var action = Choices("키 동작", choices, initialAction ?? original?.Action ?? "widget");
        form.Children.Add(action);
        var targetLabel = Label(form, "위젯");
        var targets = new DockPanel();
        form.Children.Add(targets);
        var widget = Choices("열 위젯", GeuttunDeckStore.WidgetTargets.Select(kv => (kv.Key, kv.Value)), original?.Target);
        var page = Choices("이동할 페이지", (pages ?? []).Select(p => (p.Id, p.Name)), original?.Target);
        string autoTitle = "";
        void SuggestTitle(string value)
        {
            if (string.IsNullOrWhiteSpace(title.Text) || title.Text == autoTitle) { autoTitle = value; title.Text = value; }
        }
        var hotkey = new GeuttunDeckShortcutField(original?.Action == "hotkey" ? original.Target : null, SuggestTitle);
        var address = Field("동작 대상", "", 2048);
        var lastAction = "";
        var drafts = new Dictionary<string, string>();
        Action<GeuttunDeckKey>? suggestArtwork = null;
        var browse = Command("찾아보기…", () =>
        {
            string? path = null;
            if (Selection(action) == "folder")
            {
                var picker = new OpenFolderDialog { Title = "열 폴더 선택" };
                if (picker.ShowDialog(window) == true) path = picker.FolderName;
            }
            else
            {
                var app = Selection(action) == "app";
                var picker = new OpenFileDialog { Title = app ? "Windows 앱 또는 바로가기 선택" : "열 파일이나 링크 선택",
                    Filter = app ? "앱 · 바로가기|*.exe;*.lnk|모든 파일|*.*" : "모든 파일|*.*", CheckFileExists = true, DereferenceLinks = false };
                if (picker.ShowDialog(window) == true) path = picker.FileName;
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
        action.SelectionChanged += (_, _) => ShowTarget();
        ShowTarget();

        Label(form, "키 색상");
        var colors = new WrapPanel();
        form.Children.Add(colors);
        var color = Field("키 색상 코드", original?.Color ?? Swatches[0].Color, 7);
        colors.Children.Add(color);
        color.Width = 88;
        color.Margin = new Thickness(0, 2, 4, 2);
        foreach (var swatch in Swatches)
        {
            var pick = Command(swatch.Name, () => color.Text = swatch.Color);
            pick.Padding = new Thickness(4);
            pick.Width = 31;
            pick.MinHeight = 30;
            pick.ToolTip = swatch.Name;
            pick.Content = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7),
                Background = (Brush)new BrushConverter().ConvertFromString(swatch.Color)! };
            colors.Children.Add(pick);
        }

        Label(form, "아이콘");
        var graphics = new DockPanel();
        form.Children.Add(graphics);
        var preview = new Border { Width = 44, Height = 39, Margin = new Thickness(0, 0, 9, 0), CornerRadius = new CornerRadius(5) };
        preview.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken");
        DockPanel.SetDock(preview, Dock.Left);
        graphics.Children.Add(preview);
        var symbol = Choices("기본 아이콘", Symbols.Select(s => (s.Id, s.Name)), original?.Icon);
        graphics.Children.Add(symbol);
        string? image = original?.Image;
        var pictureButtons = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        form.Children.Add(pictureButtons);
        Button restore = null!;
        restore = Command("기본 아이콘 사용", () => { image = null; ShowIcon(); });
        var pickImage = Command("이미지 선택…", () =>
        {
            var files = new OpenFileDialog { Title = "키 아이콘 이미지 선택", Filter = "키 이미지|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico", CheckFileExists = true };
            if (files.ShowDialog(window) != true) return;
            TrySave(() => { image = GeuttunDeckArtwork.Import(files.FileName, legacyFormats: true); ShowIcon(); error.Text = ""; }, error);
        });
        pictureButtons.Children.Add(pickImage);
        pictureButtons.Children.Add(restore);
        void ShowIcon()
        {
            var raw = color.Text.Trim();
            SolidColorBrush? fill = raw.Length == 7 && raw[0] == '#' && raw.Skip(1).All(char.IsAsciiHexDigit) && !SystemParameters.HighContrast
                ? (SolidColorBrush)new BrushConverter().ConvertFromString(raw)! : null;
            if (fill == null) preview.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken"); else preview.Background = fill;
            var bitmap = GeuttunDeckArtwork.Preview(image);
            preview.Child = bitmap != null ? new Image { Source = bitmap, Stretch = Stretch.Uniform, Margin = new Thickness(2) }
                : Graphic(Selection(symbol), 20, fill == null ? null : OnColor(fill), Selection(action) == "previous-page");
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
        color.TextChanged += (_, _) => ShowIcon();
        symbol.SelectionChanged += (_, _) => ShowIcon();
        ShowIcon();
        if (original != null)
        {
            var clear = Command("키 비우기", () =>
            {
                if (MessageBox.Show(window, $"‘{original.Title}’ 키를 비울까요?", "키 비우기", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes && TrySave(() => apply(null), error))
                    window.DialogResult = true;
            });
            DockPanel.SetDock(clear, Dock.Left);
            buttons.Children.Add(clear);
        }
        var accept = Command("저장", () =>
        {
            var kind = Selection(action);
            var target = kind switch { "widget" => Selection(widget), "hotkey" => hotkey.Value, "page" => Selection(page), "next-page" or "previous-page" or "none" or "layouts" => "", _ => address.Text.Trim() };
            if (kind == "hotkey" && target.Length == 0) { error.Text = "! 사용할 단축키를 먼저 입력해 주세요."; return; }
            if (string.IsNullOrWhiteSpace(title.Text))
            {
                if (kind == "web") TrySave(() => SuggestTitle(GeuttunDeckDropTargets.FromText(target).Title), error);
                if (kind == "hotkey") SuggestTitle(target);
            }
            var key = new GeuttunDeckKey(title.Text.Trim(), kind, target, color.Text.Trim(), Selection(symbol), image);
            if (TrySave(() => apply(key), error)) window.DialogResult = true;
        }, primary: true);
        accept.IsDefault = true;
        DockPanel.SetDock(accept, Dock.Right);
        buttons.Children.Add(accept);
        var cancel = Command("취소", () => window.DialogResult = false);
        cancel.IsCancel = true;
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(cancel);
        window.Loaded += (_, _) => { title.Focus(); title.SelectAll(); };
        return window.ShowDialog() == true;
    }
}
