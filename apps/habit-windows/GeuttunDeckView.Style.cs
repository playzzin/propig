using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

// Appearance is independent of the key's original colour, shortcut and image.
internal sealed record DeckLook(int Surface, int Frame, int Ink, int Size);

internal sealed partial class GeuttunDeckView
{
    private static readonly string[] Surfaces = ["#182234", "#113639", "#312249", "#421F30", "#25334B", "#F1F5FB"];
    private static readonly string[] Trims = ["#77C4FF", "#69E1C3", "#C6AAFF", "#FF9DAF", "#FFD07C", "#7184AD"];
    private static readonly string[] Inks = ["#FFFFFF", "#A9E5FF", "#A6F6DE", "#FFE3A1", "#222A39"];

    private void Decorate(Grid face, TextBlock? caption, DeckLook look, double factor)
    {
        int bg = Math.Clamp(look.Surface, 0, Surfaces.Length-1);
        var panel = new Border { Background = KeyColor(Surfaces[bg]), CornerRadius = new(8), IsHitTestVisible = false };
        if (look.Frame is > 0 and <= 6)
        {
            panel.BorderBrush = KeyColor(Trims[look.Frame-1]);
            panel.BorderThickness = new(1.5);
        }
        Grid.SetRowSpan(panel, Math.Max(1, face.RowDefinitions.Count));
        Grid.SetColumnSpan(panel, Math.Max(1, face.ColumnDefinitions.Count));
        face.Children.Insert(0,panel);
        if (caption == null) return;
        caption.Foreground = KeyColor(Inks[bg == 5 ? 4 : Math.Clamp(look.Ink, 0, 3)]);
        caption.FontSize = Math.Clamp(look.Size,10,16) * factor;
        caption.MaxHeight = Math.Max(caption.MaxHeight,caption.FontSize*1.5);
    }

    private void StyleButtons(int slot, bool batch)
    {
        if (!CanLocate || !FlushInspectorEdit() || Page is not { } page || Window.GetWindow(this) is not { } owner ||
            !page.Keys.TryGetValue(slot,out var sample)) return;
        var keys = page.Keys.Where(p => batch ? selectedSlots.Contains(p.Key) : p.Key == slot).ToArray();
        if (keys.Length == 0 || keys.Any(p => p.Value.ButtonLocked))
        {
            Say("잠긴 버튼은 선택에서 빼거나 먼저 잠금을 풀어 주세요.",warning:true);
            return;
        }
        var at = RegistrationAt(slot,GeuttunDeckBatchKind.Edit);
        var initial = sample.Look ?? new DeckLook(0,1,0,12);
        var work = (owner as ProPigWindow)?.MonitorWorkArea() ?? SystemParameters.WorkArea;
        var dialog = new ProPigWindow($"버튼 꾸미기  ·  {keys.Length}개",Math.Min(work.Width,396),Math.Min(work.Height-8,452))
            { Owner=owner, ShowInTaskbar=false, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        var root = new DockPanel { Margin=new(16,8,16,14) };
        dialog.Content=root;
        var footer = new System.Windows.Controls.Primitives.UniformGrid { Rows=1, Margin=new(0,8,0,0) };
        DockPanel.SetDock(footer,Dock.Bottom);
        root.Children.Add(footer);
        var form = new StackPanel();
        root.Children.Add(new ScrollViewer { Content=form, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        var preview = new Grid { Width=126,Height=100,Margin=new(0,0,0,6) };
        form.Children.Add(preview);
        if (sample.Image is { } picture && GeuttunDeckArtwork.LoadKeyImage(picture) is { } art)
            preview.Children.Add(new Image { Source=art.Poster,Stretch=Stretch.Uniform,Margin=new(7,7,7,26) });
        else preview.Children.Add(new TextBlock {Text="Aa",FontSize=30,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,0,16)});
        var title = new TextBlock { Text=sample.Title,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center,
            Margin=new(6),VerticalAlignment=VerticalAlignment.Bottom,FontWeight=FontWeights.SemiBold };
        preview.Children.Add(title);
        ComboBox Field(string label, int index, params string[] choices)
        {
            var row = new DockPanel { Margin=new(2,4,2,4) };
            form.Children.Add(row);
            row.Children.Add(new TextBlock { Text=label, Width=106, VerticalAlignment=VerticalAlignment.Center });
            var picker = new ComboBox { ItemsSource=choices, SelectedIndex=Math.Clamp(index,0,choices.Length-1), MinHeight=34 };
            picker.SetResourceReference(StyleProperty,"WidgetAppearancePicker");
            AutomationProperties.SetName(picker,label);
            row.Children.Add(picker);
            return picker;
        }
        var bg = Field("배경",initial.Surface,"밤하늘","딥 민트","바이올렛","와인","슬레이트","눈꽃");
        var trim = Field("테두리",initial.Frame,"없음","하늘","민트","보라","로즈","골드","회청");
        var ink = Field("글자 색",initial.Ink,"흰색","하늘","민트","크림","짙은 남색");
        var size = Field("글자 크기",initial.Size-10,"10","11","12","13","14","15","16");
        DeckLook? result=null;
        void Update()
        {
            ink.IsEnabled = bg.SelectedIndex != 5;
            if (!ink.IsEnabled) ink.SelectedIndex=4;
            else if (ink.SelectedIndex==4) ink.SelectedIndex=0;
            if (preview.Children[0] is Border) preview.Children.RemoveAt(0);
            result=new(bg.SelectedIndex,trim.SelectedIndex,ink.SelectedIndex,size.SelectedIndex+10);
            Decorate(preview,title,result,1);
            if (preview.Children[1] is TextBlock symbol) symbol.Foreground=title.Foreground;
        }
        foreach(var field in new[]{bg,trim,ink,size}) field.SelectionChanged+=(_,_)=>Update();
        Update();
        form.Children.Add(new TextBlock {Text="그림과 실행 동작은 유지돼요. 글자는 이름 표시가 켜져 있을 때 보여요.",FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new(2,5,2,0)});
        foreach(var name in new[]{"취소","기본 모양","적용"})
        {
            var button = new Button { Content=name,Margin=new(2),MinHeight=38,IsCancel=name=="취소",IsDefault=name=="적용" };
            AutomationProperties.SetAutomationId(button,name=="적용"?"DeckStyleApply":name=="취소"?"DeckStyleCancel":"DeckStyleReset");
            button.SetResourceReference(StyleProperty,name=="적용" ? "HabitPrimaryButton":"HabitButton");
            if (name!="취소") button.Click+=(_,_)=> { if(name=="기본 모양") result=null; dialog.DialogResult=true; };
            footer.Children.Add(button);
        }
        if (dialog.ShowDialog()!=true || !SameRegistration(at)) return;
        var changes=keys.Where(p=>p.Value.Look!=result).Select(p=>new GeuttunDeckSlotChange(p.Key,p.Value,p.Value with {Look=result})).ToArray();
        if (changes.Length>0 && CommitSlotChanges(at,changes,false,"버튼 꾸미기"))
            ShowLayoutNotice($"버튼 {changes.Length}개를 꾸몄어요");
    }
}
