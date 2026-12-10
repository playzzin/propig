using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private static readonly (string Id, string Label)[] Arrangements =
        [("vertical","세로형"), ("horizontal","가로형"), ("honeycomb","벌집형"), ("square","정사각형"), ("radial","원형")];
    private bool showingConfiguration;
    private TextBox? profileDraftField;

    private void StepLauncherProfile(int delta)
    {
        if (delta == 0 || Position() is not {} at || state == null) return;
        var all = state.Profiles.ToArray();
        if (all.Length < 2) { ShowLauncherConfiguration(); return; }
        var from = Array.FindIndex(all,p => p.Id == state.ActiveProfileId);
        var next = all[(from + Math.Sign(delta) + all.Length) % all.Length];
        ChangeConfiguration(at, () => store.SelectProfile(at.Revision,next.Id), $"‘{next.Name}’ 프로필을 열었습니다.", showingConfiguration);
    }

    private void ChangeConfiguration(At at, Func<LauncherState> change, string message, bool keepSheet, string draft = "", string? focusId = null)
    {
        if (busy || !Valid(at) || state == null) return;
        try
        {
            var previous = state.ActiveProfileId;
            var next = change();
            bool switched = previous != next.ActiveProfileId;
            if (switched)
            {
                StopImport(); drag = null; ClearHighlight(); expanded.Clear(); lastRun = null; sheetGroup = null;
                if (menu != null) menu.IsOpen=false;
                lifetime++; // A delayed editor or drop from the old profile must never act on the new one.
            }
            state = next;
            if (switched) SetDockAppearance(accountAppearance);
            if (switched && !keepSheet && ManagerWindow != null) ManagerWindow.Close();
            RenderGroups();
            if (keepSheet) DrawConfiguration(draft,message,focusId);
            else Say(message);
        }
        catch (Exception error) when (Expected(error))
        {
            Report(at,error);
            if (keepSheet && Live && state != null) DrawConfiguration(draft,error.Message,focusId);
        }
    }

    private void ShowLauncherConfiguration() => DrawConfiguration("",null,null);

    private void DrawConfiguration(string draft, string? message, string? focusId, bool confirmDelete = false)
    {
        if (!compact || dockFolded || Position() is not {} at || state == null) return;
        var active = state.Profiles.First(p => p.Id == state.ActiveProfileId);
        sheetGroup = null;
        BeginForm("배치 · 프로필", null);
        showingConfiguration = true;
        standaloneForm = true;
        // Size before adding fields. The same sheet remains on the current monitor across changes.
        LayoutSheet();
        var ids = new Dictionary<string,Control>(StringComparer.Ordinal);
        TextBlock Heading(string text)
        {
            var h = Label(text,12);
            h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0,11,0,5); form.Children.Add(h); return h;
        }
        TextBlock Hint(string text)
        {
            var v = Label(text,11,"HabitMuted");
            v.TextWrapping = TextWrapping.Wrap; v.TextTrimming = TextTrimming.None; form.Children.Add(v); return v;
        }
        Button Option(string caption,string id,string detail,Action click,bool selected=false)
        {
            var b = Command(caption,id,detail,click);
            b.Margin = new Thickness(2); b.Padding = new Thickness(5,3,5,3);
            if (selected)
            {
                b.SetResourceReference(BorderBrushProperty,"QrAccent");
                b.SetResourceReference(BackgroundProperty,"QrHover");
                AutomationProperties.SetItemStatus(b,"선택됨");
            }
            ids[id] = b;
            return b;
        }
        TextBox? name = null;
        string Draft() => name?.Text.Trim() ?? draft;
        void Apply(Func<LauncherState> update,string note,string focus,bool clear = false) =>
            ChangeConfiguration(at,update,note,true,clear ? "" : Draft(),focus);

        Heading("프로필");
        var choices = new WrapPanel { Margin = new Thickness(-2,0,0,0) }; form.Children.Add(choices);
        foreach (var other in state.Profiles)
        {
            var key = "QuickLauncherProfileSelect-"+other.Id;
            var select = Option(other.Name,key,other.Name+" 프로필 선택",
                () => Apply(() => store.SelectProfile(at.Revision,other.Id), $"‘{other.Name}’ 프로필을 열었습니다.",key,true),other.Id==active.Id);
            select.MaxWidth = 142;
            select.Content = new TextBlock { Text = (other.Id == active.Id ? "✓ " : "") + other.Name, TextTrimming = TextTrimming.CharacterEllipsis };
            choices.Children.Add(select);
        }
        Heading("위젯 모양");
        var formats = new UniformGrid { Columns = Arrangements.Length, Margin = new Thickness(-2,0,-2,0) };
        form.Children.Add(formats);
        foreach (var (id,label) in Arrangements)
        {
            var key = "QuickLauncherConfigLayout-"+id;
            var choose = Option(label,key,label + " 배치", () => Apply(() => store.SetLayout(at.Revision,id),
                $"‘{active.Name}’에 {label} 배치를 적용했습니다.",key),state.Layout == id);
            choose.MinHeight = 56; choose.Padding = new Thickness(1,3,1,3);
            var stack = new StackPanel();
            stack.Children.Add(LayoutPreview(id,state.Layout == id ? Colors.Accent : Colors.SheetDim));
            var text = Label(label,11); text.HorizontalAlignment = HorizontalAlignment.Center; text.Margin = new Thickness(0,3,0,0);
            stack.Children.Add(text); choose.Content = stack; formats.Children.Add(choose);
        }
        if (Window.GetWindow(this) is ProPigWindow host) AddLauncherSizePicker(host,Draft,text => { Heading(text); },ids);
        Heading("한 화면의 버튼 수");
        var number = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-2,0,0,3) };
        form.Children.Add(number);
        foreach(var direction in new[] {-1,1})
        {
            if (direction==1)
            {
                var v=Identify(Label($"{state.ButtonCount}개",14),"QuickLauncherSlotsCount","현재 버튼 수");
                v.MinWidth=50; v.TextAlignment=TextAlignment.Center; number.Children.Add(v);
            }
            var key = direction < 0 ? "QuickLauncherSlotsLess" : "QuickLauncherSlotsMore";
            int n = state.ButtonCount + direction;
            var button=Option(direction < 0 ? "−" : "+",key,direction < 0 ? "버튼 한 칸 줄이기" : "버튼 한 칸 늘리기",
                () => Apply(() => store.SetButtonCount(at.Revision,n), $"한 화면에 버튼 {n}개를 표시합니다.",key));
            button.MinWidth=37; button.IsEnabled=n is >= QuickLauncherStore.MinButtonCount and <= QuickLauncherStore.MaxButtonCount; number.Children.Add(button);
        }
        Hint("1~12개를 표시합니다. 줄인 칸의 바로가기는 다음 페이지에 남습니다.");
        Heading("이 프로필의 그뚠이");
        var poses = new UniformGrid { Columns=6, Margin=new Thickness(-2,0,-2,0) }; form.Children.Add(poses);
        foreach (var (id,label) in QuickLauncherSkins.Mascots)
        {
            var key = "QuickLauncherConfigMascot-"+id;
            var pick = Option(label,key,label+" 캐릭터 선택",() => { if (Valid(at)) SetAppearance(appearance with { Mascot=id }); },appearance.Mascot==id);
            pick.MinHeight=53; pick.Padding=new Thickness(0,2,0,2);
            var face=new StackPanel();
            if(QuickLauncherCompanion.Portrait(id) is {} portrait)
                face.Children.Add(new Image {Source=portrait,Width=31,Height=27,Stretch=Stretch.Uniform});
            else face.Children.Add(new TextBlock {Text="—",Height=27,FontSize=17,TextAlignment=TextAlignment.Center});
            var caption=Label(label,10);caption.HorizontalAlignment=HorizontalAlignment.Center;face.Children.Add(caption);
            pick.Content=face; poses.Children.Add(pick);
        }
        Heading("프로필 관리");
        name = profileDraftField = Field("프로필 이름",draft);
        Identify(name,"QuickLauncherProfileNameInput","새 프로필 또는 변경할 이름");
        name.MaxLength = GeuttunDeckTargets.LabelLimit;
        name.ToolTip = "새 프로필을 만들거나 현재 프로필의 이름을 바꿉니다.";
        var actions = new WrapPanel { Margin = new Thickness(-2,1,0,2) }; form.Children.Add(actions);
        var create = Option("+ 새 프로필","QuickLauncherProfileCreate","입력한 이름으로 빈 프로필 만들기",
            () => Apply(() => store.AddProfile(at.Revision,Draft()),"새 프로필을 열었습니다.","QuickLauncherProfileNameInput",true));
        var rename = Option("이름 변경","QuickLauncherProfileRename","현재 프로필 이름 변경",
            () => Apply(() => store.RenameProfile(at.Revision,active.Id,Draft()),"프로필 이름을 변경했습니다.","QuickLauncherProfileNameInput",true));
        var remove = Option("삭제…","QuickLauncherProfileDelete","현재 프로필 삭제 확인",
            () => DrawConfiguration(Draft(),null,"QuickLauncherProfileCancelDelete",true));
        remove.IsEnabled = state.Profiles.Count>1;
        if (!remove.IsEnabled) remove.ToolTip="프로필을 하나 이상 남겨 두세요.";
        void NameChanged()
        {
            create.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) && state?.Profiles.Count < QuickLauncherStore.MaxProfiles;
            rename.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) && name.Text.Trim() != active.Name;
        }
        name.TextChanged += (_,_) => NameChanged();
        name.PreviewKeyDown += (_,e) =>
        {
            if(e.Key == Key.Enter && create.IsEnabled) { e.Handled=true; create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        };
        NameChanged();
        actions.Children.Add(create); actions.Children.Add(rename); actions.Children.Add(remove);
        if (confirmDelete && remove.IsEnabled)
        {
            var warning=Hint($"‘{active.Name}’ 프로필과 바로가기 {state.Groups.Count}개를 목록에서 지울까요? 원본 파일과 앱은 그대로 남습니다.");
            warning.Margin = new Thickness(0,6,0,2);
            var confirm = new WrapPanel(); form.Children.Add(confirm);
            confirm.Children.Add(Option("취소","QuickLauncherProfileCancelDelete","프로필 삭제 취소",() => DrawConfiguration(Draft(),null,"QuickLauncherProfileDelete")));
            confirm.Children.Add(Option("프로필 삭제","QuickLauncherProfileConfirmDelete","프로필 삭제 확인",
                () => Apply(() => store.RemoveProfile(at.Revision,active.Id),$"‘{active.Name}’ 프로필을 삭제했습니다.","QuickLauncherProfileNameInput",true)));
        }
        if (message != null)
        {
            var note = Identify(Hint(message),"QuickLauncherConfigStatus","설정 상태");
            note.Margin = new Thickness(0,6,0,0);
            AutomationProperties.SetLiveSetting(note,System.Windows.Automation.AutomationLiveSetting.Polite);
        }
        if(focusId != null && ids.TryGetValue(focusId,out var control) && control.IsEnabled) control.Focus();
        else if(focusId == "QuickLauncherProfileNameInput") name.Focus();
        else choices.Children.OfType<Button>().FirstOrDefault(b=>AutomationProperties.GetItemStatus(b)=="선택됨")?.Focus();
    }

    private static FrameworkElement LayoutPreview(string layout, Brush color)
    {
        var c=new Canvas { Width=31,Height=22, IsHitTestVisible=false, HorizontalAlignment=HorizontalAlignment.Center };
        Point[] points=layout switch
        {
            "horizontal" => [new(1,9),new(9,9),new(17,9),new(25,9)],
            "square" => [new(8,4),new(17,4),new(8,13),new(17,13)],
            "honeycomb" => [new(8,4), new(17,4), new(4,12),new(13,12),new(22,12)],
            "radial" => [new(13,1),new(22,8),new(18,16),new(8,16),new(4,8)],
            _ => [new(13,0),new(13,8),new(13,16)]
        };
        foreach(var point in points)
        {
            FrameworkElement marker=layout=="honeycomb" ? new System.Windows.Shapes.Polygon {
                Points=new PointCollection {new(3.5,0),new(7,2),new(7,5.5),new(3.5,7.5),new(0,5.5),new(0,2)},Fill=color }
                : new Border {Width=6,Height=6,CornerRadius=new CornerRadius(layout=="radial"?3:1.6),Background=color};
            Canvas.SetLeft(marker,point.X);Canvas.SetTop(marker,point.Y);c.Children.Add(marker);
        }
        return c;
    }
}
