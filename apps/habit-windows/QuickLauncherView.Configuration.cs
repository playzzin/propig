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
    private bool showingConfiguration, creatingProfile, managingProfile, choosingPose;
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
                creatingProfile=managingProfile=choosingPose=false;
                ClearLayoutEditing(); StopImport(); drag = null; ClearHighlight(); expanded.Clear(); lastRun = null; sheetGroup = null;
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

    private void ShowLauncherConfiguration()
    {
        creatingProfile=managingProfile=choosingPose=false;
        DrawConfiguration("",null,null);
    }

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
            Button? b=null;
            b=Command(caption,id,detail,()=>{if(Valid(at)&&showingConfiguration&&form.IsAncestorOf(b!))click();});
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

        var profileBar=new Grid { Margin=new Thickness(0,6,0,1) };
        profileBar.ColumnDefinitions.Add(new());profileBar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var profiles=Identify(new ComboBox { MinHeight=28,Padding=new Thickness(5,1,3,1),Margin=new Thickness(0,0,4,0),
            MaxDropDownHeight=225,VerticalContentAlignment=VerticalAlignment.Center },
            "QuickLauncherConfigProfile","현재 프로필 선택");
        profiles.SetResourceReference(StyleProperty,"WidgetAppearancePicker");
        foreach(var other in state.Profiles)
        {
            var item=Identify(new ComboBoxItem { Content=other.Name,Tag=other.Id },
                "QuickLauncherProfileSelect-"+other.Id,other.Name+" 프로필");
            profiles.Items.Add(item);
            if(other.Id==active.Id) profiles.SelectedItem=item;
        }
        profiles.ToolTip="현재 프로필 · "+active.Name;
        profiles.SelectionChanged+=(_,_)=>{
            if(Valid(at) && form.IsAncestorOf(profiles) && profiles.SelectedItem is ComboBoxItem {Tag:string id} && id!=active.Id)
                Apply(()=>store.SelectProfile(at.Revision,id),"프로필을 전환했습니다.","QuickLauncherConfigProfile",true);
        };
        ids["QuickLauncherConfigProfile"]=profiles;
        profileBar.Children.Add(profiles);
        var start=Option("+ 새 프로필","QuickLauncherProfileCreateStart","새 프로필 이름 입력",()=>{
            if(!Valid(at)) return;creatingProfile=true;managingProfile=false;
            DrawConfiguration("",null,"QuickLauncherProfileNameInput");
        });
        start.IsEnabled=state.Profiles.Count<QuickLauncherStore.MaxProfiles;
        if(!start.IsEnabled) start.ToolTip=$"프로필을 {QuickLauncherStore.MaxProfiles}개까지 만들 수 있습니다.";
        Grid.SetColumn(start,1);profileBar.Children.Add(start);form.Children.Add(profileBar);
        TextBox Input(string value,string detail,StackPanel area)
        {
            var field=Field(detail,value);
            if(!ReferenceEquals(area,form)) {form.Children.Remove(field);area.Children.Add(field);}
            Identify(field,"QuickLauncherProfileNameInput",detail);field.ToolTip=detail;field.MaxLength=GeuttunDeckTargets.LabelLimit;
            ids["QuickLauncherProfileNameInput"]=field;profileDraftField=field;return field;
        }
        if(creatingProfile)
        {
            name=Input(draft,"새 프로필 이름",form);
            var row=new WrapPanel();form.Children.Add(row);
            var create=Option("만들기","QuickLauncherProfileCreate","이름을 입력한 새 프로필 만들기",
                ()=>Apply(()=>store.AddProfile(at.Revision,Draft()),"새 프로필을 열었습니다.","QuickLauncherProfileCreateStart",true));
            void Ready() => create.IsEnabled=!string.IsNullOrWhiteSpace(name.Text)&&state.Profiles.Count<QuickLauncherStore.MaxProfiles;
            name.TextChanged+=(_,_)=>Ready();Ready();
            name.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter && create.IsEnabled){e.Handled=true;create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
            row.Children.Add(create);row.Children.Add(Option("취소","QuickLauncherProfileCreateCancel","새 프로필 만들기 취소",()=>{
                creatingProfile=false;DrawConfiguration("",null,"QuickLauncherProfileCreateStart");
            }));
        }
        Heading("위젯 모양");
        var formats = new UniformGrid { Columns = Arrangements.Length, Margin = new Thickness(-2,0,-2,0) };
        form.Children.Add(formats);
        foreach (var (id,label) in Arrangements)
        {
            var key = "QuickLauncherConfigLayout-"+id;
            var choose = Option(label,key,label + " 배치", () => Apply(() => store.SetLayout(at.Revision,id),
                $"‘{active.Name}’에 {label} 배치를 적용했습니다.",key),state.Layout == id);
            choose.MinHeight = 46; choose.Padding = new Thickness(1,3,1,3);
            var stack = new StackPanel();
            stack.Children.Add(LayoutPreview(id,state.Layout == id ? Colors.Accent : Colors.SheetDim));
            var text = Label(label,11); text.HorizontalAlignment = HorizontalAlignment.Center; text.Margin = new Thickness(0,3,0,0);
            stack.Children.Add(text); choose.Content = stack; formats.Children.Add(choose);
        }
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
        if (Window.GetWindow(this) is ProPigWindow host) AddLauncherSizePicker(host,Draft,text => { Heading(text); },ids);

        StackPanel Section(string title,string id,bool expanded,Action<bool> set)
        {
            var content=new StackPanel { Margin=new Thickness(2,2,2,4) };
            var toggle=Identify(new Expander { Header=title,Content=content, IsExpanded=expanded,
                Foreground=Colors.SheetInk,Background=Brushes.Transparent,BorderThickness=new Thickness(0),
                Padding=new Thickness(0),Margin=new Thickness(0,6,0,0),Focusable=true },id,title);
            ids[id]=toggle;form.Children.Add(toggle);
            void Change(bool next)
            {
                if(next==expanded || !Valid(at)||!form.IsAncestorOf(toggle)) return;
                set(next);DrawConfiguration(Draft(),null,id);
            }
            toggle.Expanded+=(_,e)=>{if(ReferenceEquals(e.OriginalSource,toggle))Change(true);};
            toggle.Collapsed+=(_,e)=>{if(ReferenceEquals(e.OriginalSource,toggle))Change(false);};
            return content;
        }
        var posesArea=Section("이 프로필의 그뚠이","QuickLauncherConfigPoses",choosingPose,on=>choosingPose=on);
        if(choosingPose)
        {
            var poses=new UniformGrid {Columns=6,Margin=new Thickness(-2,0,-2,0)};posesArea.Children.Add(poses);
            foreach(var(id,label) in QuickLauncherSkins.Mascots)
            {
                var key="QuickLauncherConfigMascot-"+id;
                var pick=Option(label,key,label+" 캐릭터 선택",()=>{if(Valid(at))SetAppearance(appearance with {Mascot=id});},appearance.Mascot==id);
                pick.MinHeight=47;pick.Padding=new Thickness(0,2,0,2);
                var face=new StackPanel();
                if(QuickLauncherCompanion.Portrait(id) is {} portrait)
                    face.Children.Add(new Image {Source=portrait,Width=31,Height=26,Stretch=Stretch.Uniform});
                else face.Children.Add(new TextBlock {Text="—",Height=26,FontSize=17,TextAlignment=TextAlignment.Center});
                var caption=Label(label,10);caption.HorizontalAlignment=HorizontalAlignment.Center;face.Children.Add(caption);
                pick.Content=face;poses.Children.Add(pick);
            }
        }
        var manage=Section("프로필 이름 변경 · 삭제","QuickLauncherConfigManagement",managingProfile,on=>{
            managingProfile=on;if(on)creatingProfile=false;
        });
        if(managingProfile)
        {
            name=Input(string.IsNullOrWhiteSpace(draft)?active.Name:draft,"현재 프로필 이름 변경",manage);
            var actions=new WrapPanel();manage.Children.Add(actions);
            var rename=Option("이름 변경","QuickLauncherProfileRename","현재 프로필 이름 변경",
                ()=>Apply(()=>store.RenameProfile(at.Revision,active.Id,Draft()),"프로필 이름을 변경했습니다.","QuickLauncherProfileNameInput",true));
            void Ready() => rename.IsEnabled=!string.IsNullOrWhiteSpace(name.Text)&&name.Text.Trim()!=active.Name;
            name.TextChanged+=(_,_)=>Ready();Ready();
            name.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&rename.IsEnabled){e.Handled=true;rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
            var remove=Option("삭제…","QuickLauncherProfileDelete","현재 프로필 삭제 확인",()=>DrawConfiguration(Draft(),null,"QuickLauncherProfileCancelDelete",true));
            remove.IsEnabled=state.Profiles.Count>1;if(!remove.IsEnabled)remove.ToolTip="프로필을 하나 이상 남겨 두세요.";
            actions.Children.Add(rename);actions.Children.Add(remove);
            if(confirmDelete&&remove.IsEnabled)
            {
                var warning=Label($"‘{active.Name}’ 프로필과 바로가기 {state.Groups.Count}개를 지울까요? 원본 파일과 앱은 그대로 남습니다.",11,"HabitMuted");
                warning.TextWrapping=TextWrapping.Wrap;warning.TextTrimming=TextTrimming.None;manage.Children.Add(warning);
                var confirm=new WrapPanel();manage.Children.Add(confirm);
                confirm.Children.Add(Option("취소","QuickLauncherProfileCancelDelete","프로필 삭제 취소",()=>DrawConfiguration(Draft(),null,"QuickLauncherProfileDelete")));
                confirm.Children.Add(Option("프로필 삭제","QuickLauncherProfileConfirmDelete","프로필 삭제 확인",
                    ()=>Apply(()=>store.RemoveProfile(at.Revision,active.Id),"프로필을 삭제했습니다.","QuickLauncherConfigProfile",true)));
            }
        }
        if (message != null)
        {
            var note = Identify(Hint(message),"QuickLauncherConfigStatus","설정 상태");
            note.Margin = new Thickness(0,6,0,0);
            AutomationProperties.SetLiveSetting(note,System.Windows.Automation.AutomationLiveSetting.Polite);
        }
        if(focusId != null && ids.TryGetValue(focusId,out var control) && control.IsEnabled) control.Focus();
        else profiles.Focus();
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
