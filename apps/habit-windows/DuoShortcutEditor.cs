using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ProPig.Habits;

// One draft for both surfaces. The caller owns the revision check, history and actual write.
internal static class DuoShortcutEditor
{
    internal sealed record Result(GeuttunDeckKey Key, bool Connect);

    internal static GeuttunDeckKey Validate(GeuttunDeckKey original, string title, string input)
    {
        if (!ProgramTransfer.CanBeButton(original) || !GeuttunDeckTargets.ValidLabel(title.Trim()))
            throw new ArgumentException("버튼 이름을 1~48자로 입력하세요.");
        var address = original.Action == "web" ? GeuttunQuickAdd.WebAddress(input) : input.Trim();
        if (original.Target != address || original.Action == "web")
        {
            var validated = QuickLauncherStore.FromEntry(new(false, address));
            if (original.Action != validated.Action)
                throw new ArgumentException("같은 종류의 대상을 선택하세요. 종류는 상세 편집에서 변경할 수 있어요.");
            address = validated.Target;
        }
        return original with { Title = title.Trim(), Target = address };
    }

    internal static Result? Show(Window owner, GeuttunDeckKey original, string source, bool deck, Func<bool> valid,
        GeuttunDeckLauncher? runner)
    {
        if (!ProgramTransfer.CanBeButton(original) || !valid()) return null;
        var bounds = (owner as ProPigWindow)?.MonitorWorkArea() ?? SystemParameters.WorkArea;
        var web = original.Action == "web";
        var dialog = new ProPigWindow("빠른 편집", Math.Min(402, bounds.Width), Math.Min(460, bounds.Height))
        {
            Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            MaxHeight = Math.Max(240, bounds.Height - 8)
        };
        var root = new DockPanel { Margin = new(15,9,15,13) };
        dialog.Content = root;
        var pane = new StackPanel { Margin = new(0,0,4,0) };
        var footer = new UniformGrid { Columns = 3, Margin = new(-3,7,-3,0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = pane, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        TextBlock Caption(string text, double size = 12)
        {
            var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
                Margin = new(0,6,0,3), VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            return label;
        }
        TextBox Field(string id, string label, string value, int limit)
        {
            pane.Children.Add(Caption(label));
            var field = new TextBox { Text = value, MaxLength = limit, FontSize = 14, MinHeight = 40,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new(7,4,7,4) };
            field.SetResourceReference(Control.ForegroundProperty, "HabitText");
            field.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushSurfaceSunken");
            field.SetResourceReference(Control.BorderBrushProperty, "HabitControlLine");
            field.SetResourceReference(TextBox.CaretBrushProperty, "HabitText");
            AutomationProperties.SetName(field,label);
            AutomationProperties.SetAutomationId(field,"Duo"+id);
            pane.Children.Add(field);
            return field;
        }
        Button Action(Panel host, string id, string label, System.Action click)
        {
            var b = new Button { Content = label, Margin = new(3), MinHeight = 44, Padding = new(4,2,4,2) };
            b.SetResourceReference(FrameworkElement.StyleProperty, id=="Save" ? "HabitPrimaryButton" : "HabitButton");
            AutomationProperties.SetAutomationId(b, "Duo"+id);
            b.Click += (_,_) => click();
            host.Children.Add(b);
            return b;
        }
        var header = new DockPanel();
        var preview = new ContentControl { Width = 52, Height = 52, Margin = new(0,0,12,0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        header.Children.Add(preview);
        var text = new StackPanel();
        text.Children.Add(Caption("빠른 편집  ·  "+source));
        var title = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Children.Add(title);
        header.Children.Add(text);
        pane.Children.Add(header);
        var name = Field("Name", "이름", original.Title, GeuttunDeckTargets.LabelLimit);
        var path = Field("Target", web ? "웹 주소" : "실행 경로",original.Target,4096);
        var imageRow = new UniformGrid { Columns = web ? 2 : 3, Margin = new(-3,5,-3,0) };
        pane.Children.Add(imageRow);
        var connect = new CheckBox { Content = "그뚠런처와 함께 사용", MinHeight = 38,
            VerticalContentAlignment = VerticalAlignment.Center, Visibility = deck ? Visibility.Visible : Visibility.Collapsed };
        connect.SetResourceReference(Control.ForegroundProperty, "HabitText");
        AutomationProperties.SetAutomationId(connect,"DuoConnect");
        pane.Children.Add(connect);
        var note = Caption("");
        pane.Children.Add(note);
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        var draft = original;
        bool pending = false;
        Result? saved = null;
        bool Current() => dialog.IsVisible && valid();
        void Status(string value, bool error = false)
        {
            note.Text = value;
            note.SetResourceReference(TextBlock.ForegroundProperty, error ? "GeuttunBrushStatusError" : "HabitMuted");
        }
        void UpdateHint() => Status(connect.IsChecked == true ? "기존 런처 버튼이 있으면 연결하고 이 키의 그림은 유지해요." :
            web ? GeuttunQuickAdd.AddressHint(path.Text) : deck ? "실행 테스트는 저장하지 않고 대상을 엽니다." :
            "연결된 그뚠뎃 키에도 새 실행 대상과 이름이 적용됩니다.");
        void RefreshArt()
        {
            preview.Content = GeuttunDeckArtwork.Preview(draft.Image) is { } image
                ? new Image { Source = image, Width = 50, Height = 50, Stretch = Stretch.Uniform }
                : GeuttunDeckEditor.Graphic(draft.Icon,32);
        }
        void Busy(bool value) { pending = value; footer.IsEnabled = pane.IsEnabled = !value; }
        static bool Expected(Exception e) => e is ArgumentException or InvalidOperationException or IOException or
            UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception or
            System.Runtime.InteropServices.COMException or System.Security.SecurityException or InvalidDataException;
        async Task PickImage()
        {
            if (pending || !Current()) return;
            var file = new OpenFileDialog { Filter = "그림 파일|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico", Title = "버튼 그림 선택" };
            try
            {
                if (file.ShowDialog(dialog) != true || !Current()) return;
                Busy(true);
                var sourcePath = file.FileName;
                var image = await Task.Run(() => GeuttunDeckArtwork.Import(sourcePath, legacyFormats:true));
                if (Current()) { draft = draft with { Image = image }; RefreshArt(); UpdateHint(); }
            }
            catch (Exception e) when (Expected(e)) { Status("그림을 열 수 없어요. 다른 파일을 선택해 주세요.",true); }
            finally { Busy(false); }
        }
        Action(imageRow,"Image","그림 변경", () => _ = PickImage());
        Action(imageRow,"Auto",web?"사이트 로고":"기본 그림",() =>
        {
            draft = draft with { Image = null, Icon = web ? "globe" : original.Action switch
                { "app" => "app", "folder" => "folder", _ => "note" } };
            RefreshArt();
            Status(web ? "저장하면 사이트 로고를 가져옵니다." : "기본 그림을 사용합니다.");
        });
        if (!web) Action(imageRow,"Browse","경로 선택",() =>
        {
            try { if (GeuttunQuickAdd.BrowseReplacement(dialog,original.Action) is {} value) path.Text = value; }
            catch (Exception e) when (Expected(e)) { Status("새 경로를 열 수 없어요.", true); }
        });
        async Task Submit(bool test)
        {
            if (pending || !Current()) return;
            var label = name.Text;
            var address = path.Text;
            Busy(true);
            try
            {
                var value = await Task.Run(() => Validate(draft, label, address));
                if (!Current()) return;
                if (test)
                {
                    if (runner == null) return;
                    Status("실행 대상을 확인하고 있어요.");
                    var message = await runner.RunAsync(value, null, 0, Current);
                    if (Current()) Status(message,message.StartsWith('!'));
                    return;
                }
                saved = new(value,deck && connect.IsChecked == true);
                dialog.DialogResult = true;
            }
            catch (Exception e) when (Expected(e))
            { Status(e is ArgumentException ? e.Message : "대상을 확인하지 못했어요. 경로를 다시 확인해 주세요.", true); }
            finally { Busy(false); }
        }
        Action(footer,"Try","실행 테스트", () => _ = Submit(true)).IsEnabled = runner != null;
        Action(footer,"Cancel","취소",dialog.Close).IsCancel = true;
        Action(footer,"Save","저장",() => _ = Submit(false)).IsDefault = true;
        connect.Checked += (_,_) => UpdateHint();
        connect.Unchecked += (_,_) => UpdateHint();
        path.TextChanged += (_,_) => UpdateHint();
        title.Text = name.Text;
        name.TextChanged += (_,_) => title.Text = name.Text;
        RefreshArt(); UpdateHint();
        dialog.Loaded += (_,_) => { name.Focus(); name.SelectAll(); };
        return dialog.ShowDialog() == true && valid() ? saved : null;
    }
}
