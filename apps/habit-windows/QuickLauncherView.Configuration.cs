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
    private enum LauncherTab { Buttons, Character, Connections, Profiles }
    private LauncherTab launcherTab;
    private bool showingConfiguration, creatingProfile, managingProfile, copyingProfile, linkingApps;
    private TextBox? profileDraftField;

    private bool KeepProfileDraft()
    {
        if (!showingConfiguration || profileDraftField == null) return false;
        ManagerWindow?.Activate();
        profileDraftField.Focus();
        return true;
    }

    private void StepLauncherProfile(int delta)
    {
        if (delta == 0 || Position() is not {} at || state == null || KeepProfileDraft()) return;
        var all = state.Profiles.ToArray();
        if (all.Length < 2) { ShowLauncherConfiguration(LauncherTab.Profiles); return; }
        var from = Array.FindIndex(all,p => p.Id == state.ActiveProfileId);
        var next = all[(from + Math.Sign(delta) + all.Length) % all.Length];
        ChangeConfiguration(at, () => store.SelectProfile(at.Revision, next.Id, expected: at.SourceProof), $"‘{next.Name}’ 프로필을 열었습니다.", showingConfiguration);
    }

    private void ChangeConfiguration(At at, Func<LauncherState> change, string message, bool keepSheet, string draft = "", string? focusId = null,
        bool automatic = false, int? revealSlot = null)
    {
        if (busy || !Valid(at) || state == null) return;
        try
        {
            var previous = state.ActiveProfileId;
            var previousMascot = state.ProfileMascot;
            var next = change();
            bool switched = previous != next.ActiveProfileId;
            if (switched)
            {
                creatingProfile=managingProfile=copyingProfile=linkingApps=false;
                if (!automatic) HoldManualProfile();
                ClearLayoutEditing(); StopImport(); drag = null; ClearHighlight(); expanded.Clear(); lastRun = null; sheetGroup = null;
                if (menu != null) menu.IsOpen=false;
                lifetime++; // A delayed editor or drop from the old profile must never act on the new one.
            }
            state = next;
            if (switched || previousMascot != next.ProfileMascot) SetDockAppearance(accountAppearance);
            if ((switched || revealSlot != null) && !keepSheet && ManagerWindow != null) ManagerWindow.Close();
            RenderGroups();
            if (revealSlot is { } slot)
            {
                RevealAbsolute(slot);
                FocusGroup(next.Groups.First(g => g.Slot == slot).Id);
            }
            if (keepSheet) DrawConfiguration(draft,store.WithBackupNotice(message),focusId);
            else Say(message, offerUndo: !automatic && (lastEdit ?? redoEdit)?.Revision == next.Revision && next.Revision != at.Revision);
        }
        catch (Exception error) when (Expected(error))
        {
            Report(at,error);
            if (keepSheet && Live && state != null && error is not WidgetSettingsBusyException && !KeepProfileDraft())
                DrawConfiguration(draft,GeuttunDeckView.ErrorText(error),focusId);
        }
    }

    internal void OpenConfiguration() => ShowLauncherConfiguration();

    private void ShowLauncherConfiguration(LauncherTab tab = LauncherTab.Buttons, bool showDial = false)
    {
        if (busy || dockFolded || Position() == null) return;
        if (KeepProfileDraft()) return;
        launcherTab = showDial ? LauncherTab.Connections : tab;
        showingKnob=showDial;
        creatingProfile=managingProfile=copyingProfile=linkingApps=false;
        DrawConfiguration("", null, showDial ? "QuickLauncherKnob" : null);
    }

    private void DrawConfiguration(string draft, string? message, string? focusId, bool confirmDelete = false, string? profileAction = null)
    {
        if (!compact || dockFolded || Position() is not {} at || state == null) return;
        var active = state.Profiles.First(p => p.Id == state.ActiveProfileId);
        sheetGroup = null;
        BeginForm("런처 설정", null);
        showingConfiguration = true;
        standaloneForm = true;
        // Size before adding fields. The same sheet remains on the current monitor across changes.
        LayoutSheet();
        var ids = new Dictionary<string,Control>(StringComparer.Ordinal);
        TextBlock Heading(string text)
        {
            var h = Label(text,13);
            h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0,11,0,5); form.Children.Add(h); return h;
        }
        TextBlock Hint(string text)
        {
            var v = Label(text,12,"HabitMuted");
            v.TextWrapping = TextWrapping.Wrap; v.TextTrimming = TextTrimming.None; form.Children.Add(v); return v;
        }
        Button Option(string caption,string id,string detail,Action click,bool selected=false)
        {
            Button? b=null;
            b = Command(caption, id, detail, () =>
            {
                if (Valid(at) && showingConfiguration && (form.IsAncestorOf(b!) || sheetHeader.IsAncestorOf(b!))) click();
            });
            b.Margin = new Thickness(2); b.Padding = new Thickness(5,3,5,3); b.MinHeight = 35;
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
            ChangeConfiguration(at,launcherTab == LauncherTab.Buttons ? () => RememberEdit(at, update, note) : update,
                note,true,clear ? "" : Draft(),focus);

        var selected = state.Profiles.FirstOrDefault(p => p.Id == profileAction);
        profileActionPending = creatingProfile || selected != null;
        DrawSettingsHeader(at, selected ?? active, Option);
        var tabs = new UniformGrid { Columns = 4, Margin = new(-2, 0, -2, 1) };
        form.Children.Add(tabs);
        var sections = new[] { (LauncherTab.Buttons, "버튼"), (LauncherTab.Character, "그뚠이"),
            (LauncherTab.Connections, "연결"), (LauncherTab.Profiles, "프로필") };
        foreach (var (tab, label) in sections)
        {
            var key = "QuickLauncherTab-" + tab;
            bool on = launcherTab == tab;
            var button = Option(label, key, label + " 설정", () =>
            {
                if (!on && profileDraftField == null) ShowLauncherConfiguration(tab);
            }, on);
            button.MinHeight = 44;
            button.Padding = new Thickness(2);
            button.IsEnabled = !creatingProfile && selected == null;
            if (on)
            {
                button.SetResourceReference(BackgroundProperty, "QrAccent");
                button.SetResourceReference(ForegroundProperty, "QrOnAccent");
                button.FontWeight = FontWeights.SemiBold;
            }
            button.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Left or Key.Right) || !Valid(at) || !form.IsAncestorOf(button)) return;
                e.Handled = true;
                int i = Array.FindIndex(sections, pair => pair.Item1 == tab);
                ShowLauncherConfiguration(sections[(i + (e.Key == Key.Left ? sections.Length - 1 : 1)) % sections.Length].Item1);
            };
            tabs.Children.Add(button);
        }
        if (!profileActionPending) DrawShortcuts(Option);
        if (message != null)
        {
            var note = Identify(Hint(message),"QuickLauncherConfigStatus","설정 상태");
            note.Margin = new Thickness(0,6,0,0);
            AutomationProperties.SetLiveSetting(note,System.Windows.Automation.AutomationLiveSetting.Polite);
        }

        StackPanel Section(string title,string id,bool expanded,Action<bool> set)
        {
            var content=new StackPanel { Margin=new Thickness(2,2,2,4) };
            var toggle=Identify(new Expander { Header=title,Content=content, IsExpanded=expanded,
                Foreground=Colors.SheetInk,Background=Brushes.Transparent,BorderThickness=new Thickness(0),
                Padding=new Thickness(0),Margin=new Thickness(0,6,0,0) },id,title);
            toggle.SetResourceReference(StyleProperty, "QuickLauncherSection");
            toggle.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None ||
                    e.OriginalSource is not ToggleButton { TemplatedParent: Expander owner } || owner != toggle) return;
                e.Handled = true;
                if (!e.IsRepeat) toggle.IsExpanded = !toggle.IsExpanded;
            };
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

        knobProbe = null;
        updateDialStatus = null;
        if (launcherTab == LauncherTab.Character)
        {
            DrawCharacterChoices(Option, title => Heading(title));
        }
        else if (launcherTab == LauncherTab.Buttons)
        {
            Heading("버튼 배치");
            var formats = new UniformGrid { Columns = Arrangements.Length, Margin = new Thickness(-2,0,-2,0) };
            form.Children.Add(formats);
            foreach (var (id,label) in Arrangements)
            {
                var key = "QuickLauncherConfigLayout-"+id;
                var choose = Option(label,key,label + " 배치", () =>
                {
                    if (state.Layout != id) Apply(() => store.SetLayout(at.Revision,id),
                        $"‘{active.Name}’에 {label} 배치를 적용했습니다.",key);
                },state.Layout == id);
                choose.MinHeight = 46; choose.Padding = new Thickness(1,3,1,3);
                var stack = new StackPanel();
                stack.Children.Add(LayoutPreview(id,state.Layout == id ? Colors.Accent : Colors.SheetDim));
                var text = Label(label,11); text.HorizontalAlignment = HorizontalAlignment.Center; text.Margin = new Thickness(0,3,0,0);
                stack.Children.Add(text); choose.Content = stack; formats.Children.Add(choose);
            }
            var quantity = new DockPanel { Margin = new(0, 9, 0, 0) };
            form.Children.Add(quantity);
            var number = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(number, Dock.Right);
            quantity.Children.Add(number);
            var countLabel = Label("한 화면의 버튼 수", 12);
            countLabel.VerticalAlignment = VerticalAlignment.Center;
            quantity.Children.Add(countLabel);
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
            if (CountPerPage < state.ButtonCount)
                Hint($"현재 화면에서는 {CountPerPage}개씩 보여요. 넓은 화면에서는 {state.ButtonCount}개로 돌아와요.");
            if (PageCount() > 1) DrawPageSelector(Option);
            if (Window.GetWindow(this) is ProPigWindow host) AddLauncherSizePicker(host,Draft,text => { Heading(text); },ids);
            Heading("표시와 실행");
            void Switch(string key, string text, string tip, bool value, Func<bool, LauncherAppearance> update)
            {
                var toggle = Identify(new ToggleButton { Content = text, IsChecked = value, ToolTip = tip,
                    MinHeight = 36 }, key, text);
                toggle.SetResourceReference(StyleProperty, "LauncherReuseSwitch");
                AutomationProperties.SetHelpText(toggle, tip);
                AutomationProperties.SetItemStatus(toggle, value ? "켜짐" : "꺼짐");
                void Changed(object sender, RoutedEventArgs args)
                {
                    if (!Valid(at) || !showingConfiguration || !form.IsAncestorOf(toggle) || toggle.IsChecked == value) return;
                    SetAppearance(update(toggle.IsChecked == true), key);
                    // If writing failed, don't advertise the unsaved state.
                    if (form.IsAncestorOf(toggle)) toggle.IsChecked = value;
                }
                toggle.Checked += Changed;
                toggle.Unchecked += Changed;
                ids[key] = toggle;
                form.Children.Add(toggle);
            }
            Switch("QuickLauncherShowNames", "아이콘 아래에 이름 표시", "모든 런처 프로필에 적용합니다. 긴 이름은 마우스를 올리면 볼 수 있어요.",
                appearance.ShowNames, on => appearance with { ShowNames = on });
            Switch("QuickLauncherWheelSelection", "휠로 버튼 선택",
                "버튼 위에서 휠을 돌려 선택하고 7초 안에 휠을 누르거나 Enter로 엽니다. Esc로 취소합니다.",
                appearance.UseWheel, on => appearance with { WheelSelection = on });
            if (appearance.UseWheel)
                Hint("7초 안에 휠이나 Enter로 열어요. Esc로 취소해요.");
            if (PreviewExternal != null)
                Hint("연습용 · 앱 실행과 전역 단축키는 꺼져 있어요.");
            else
            {
                Switch("QuickLauncherReuseApps", "열린 앱은 앞으로 가져오기", LauncherGroupChoice.ReuseHint,
                    appearance.ReuseApps, on => appearance with { ReuseApps = on });
                Hint("문서·폴더·웹과 실행 옵션이 있는 앱은 새로 열어요.");

            }
        }
        else if (launcherTab == LauncherTab.Connections)
        {
            Heading("그뚠뎃과 함께 사용");
            var routes = routing?.Profiles?.Where(p => p.LauncherProfileId == active.Id).Select(p => p.Name).ToArray() ?? [];
            Hint(routes.Length > 0 ? "함께 바뀌는 프로필  ·  " + string.Join(", ", routes) :
                "사용 중인 앱에 맞춰 그뚠뎃과 런처 프로필을 함께 바꿀 수 있어요.");
            void Link(string title, string key, Action action)
            {
                var b = Option(title, key, title, action);
                b.MinHeight = 44;
                form.Children.Add(b);
            }
            if (PreviewExternal == null && LauncherWorkspaceSession.Host is { } host)
            {
                var shelves = new UniformGrid { Columns = 2, Margin = new(-3,2,-3,4) };
                void OpenShelf(bool images)
                {
                    if (!host.WorkspaceReady(store)) return;
                    ManagerWindow?.Close();
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (host.WorkspaceReady(store)) host.ToggleXLSummon(null, images);
                    }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                }
                shelves.Children.Add(GeuttunQuickAdd.Tile(Option("이미지", "LauncherOpenPictures",
                    "이미지 보관함 열기", () => OpenShelf(true)), "이미지", "\uEB9F", dock: true));
                shelves.Children.Add(GeuttunQuickAdd.Tile(Option("클립보드", "LauncherOpenClips",
                    "고정 문구와 복사 기록 열기", () => OpenShelf(false)), "클립보드", "\uE718", dock: true));
                form.Children.Add(shelves);
            }
            Link("앱 자동 전환 설정", "QuickLauncherConnectApps", () =>
            {
                launcherTab = LauncherTab.Profiles;
                linkingApps = true;
                DrawConfiguration("", null, "QuickLauncherProfileLinks");
            });
            if (settingsHost != null)
                Link("모니터 · 창 동작 설정", "QuickLauncherConnectWindow", () =>
                {
                    ManagerWindow?.Close();
                    settingsHost?.Invoke();
                });
            Heading("하드웨어");
            if (PreviewExternal != null) Hint("연습용에서는 전역 단축키가 꺼져 있어요.");
            else
            {
                const string knobKey="QuickLauncherKnob";
                string DialTitle() => "노브 단축키  " + (!appearance.KnobEnabled ? "꺼짐" : knob?.Error!=null ? "연결 확인" : "켜짐");
                var dial=Section(DialTitle(),
                    knobKey,showingKnob,on=>showingKnob=on);
                var header = (Expander)ids[knobKey];
                void UpdateTitle()
                {
                    header.Header = DialTitle();
                    AutomationProperties.SetName(header, DialTitle());
                }
                Action refreshDial = UpdateTitle;
                if(showingKnob)
                {
                    void Line(string text,bool emphasis=false)
                    {
                        var line=Label(text,11,emphasis?"HabitText":"HabitMuted");
                        line.TextWrapping=TextWrapping.Wrap; line.TextTrimming=TextTrimming.None;
                        line.Margin=new(2,3,0,3); dial.Children.Add(line);
                    }
                    var toggle=Option(appearance.KnobEnabled?"노브 사용 끄기":"노브 사용 켜기","QuickLauncherKnobToggle",
                        "이 PC에서 노브용 전역 단축키 세 개 사용",()=>
                        {
                            SetAppearance(appearance with { KnobEnabled=!appearance.KnobEnabled, WheelSelection=appearance.UseWheel },knobKey);
                        },appearance.KnobEnabled);
                    dial.Children.Add(toggle);
                    Line("켜면 그뚠뎃이 이 단축키를 PC 전체에서 사용합니다. Stream Dock에도 같은 조합을 지정하세요.");
                    var chords = appearance.KnobKeys ?? new LauncherKnobKeys();
                    foreach (var (id, title) in new[] { (1, "왼쪽 회전"), (2, "오른쪽 회전"), (3, "누르기") })
                    {
                        Line(title, true);
                        var status = Identify(Label("", 11, "HabitMuted"), $"KnobError{id}", title + " 등록 오류");
                        status.TextWrapping = TextWrapping.Wrap;
                        status.TextTrimming = TextTrimming.None;
                        if (!SystemParameters.HighContrast) status.Foreground = System.Windows.Media.Brushes.IndianRed;
                        void Error(string? message)
                        {
                            status.Text = message == null ? "" : "⚠ " + message;
                            status.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
                        }
                        GeuttunDeckShortcutField? field = null;
                        field = new(chords.For(id), (value, _) =>
                        {
                            if (!Valid(at) || !showingConfiguration || !form.IsAncestorOf(dial)) return;
                            SetAppearance(appearance with { KnobKeys = chords.Change(id, value) }, knobKey);
                        }, _ => null, active =>
                        {
                            if (active) { recordingDial = field; StopKnob(); }
                            else if (recordingDial == field)
                            {
                                recordingDial = null;
                                Dispatcher.InvokeAsync(SyncKnob);
                            }
                        })
                        {
                            ValidateCapture = value => Enumerable.Range(1, 3).Any(k => k != id && chords.For(k) == value)
                                ? "다른 동작에 지정된 조합이에요." : QuickLauncherKnobHotkeys.Invalid(value)
                        };
                        field.SetAutomationContext(title);
                        AutomationProperties.SetAutomationId(field, $"QuickLauncherRecord{id}");
                        dial.Children.Add(field);
                        refreshDial += () => Error(knob?.ErrorFor(id));
                        Error(knob?.ErrorFor(id));
                        dial.Children.Add(status);
                    }
                    if (appearance.KnobKeys != null)
                        dial.Children.Add(Option("기본 조합 복원", "KnobDefaults", "F7·F8·F9 기본 조합 복원",
                            () => SetAppearance(appearance with { KnobKeys = null }, knobKey)));
                    if(appearance.KnobEnabled)
                    {
                        var retry = Option("다시 연결", "QuickLauncherKnobReconnect", "실패한 단축키만 다시 등록", RetryDial);
                        void ShowRetry() => retry.Visibility = knob?.Error != null ? Visibility.Visible : Visibility.Collapsed;
                        refreshDial += ShowRetry;
                        ShowRetry();
                        dial.Children.Add(retry);
                        Line("여기서는 실행 없이 입력만 확인합니다.");
                        knobProbe=Identify(Label("",12,"HabitText"),"QuickLauncherKnobProbe","노브 입력 확인");
                        knobProbe.Margin=new(3,5,0,4);
                        knobProbe.TextWrapping=TextWrapping.Wrap;
                        knobProbe.TextTrimming=TextTrimming.None;
                        AutomationProperties.SetLiveSetting(knobProbe,AutomationLiveSetting.Polite);
                        dial.Children.Add(knobProbe);
                        ProbeKnob(null);
                        dial.Children.Add(Option("다시 확인","QuickLauncherKnobTestReset","노브 입력 확인 초기화",()=>ProbeKnob(null)));
                    }
                    Line("설정을 닫고 노브로 선택한 뒤 7초 안에 눌러 여세요.");
                }
                updateDialStatus = refreshDial;
                header.Unloaded += (_, _) =>
                {
                    if (updateDialStatus != refreshDial) return;
                    updateDialStatus = null;
                    knobProbe = null;
                };
            }
        }
        else
        {
            var profiles = Identify(new WrapPanel { Margin = new(0, 5, 0, 1) }, "QuickLauncherConfigProfile", "프로필 선택");
            form.Children.Add(profiles);
            System.Windows.Threading.DispatcherTimer? pending = null;
            void CancelSelection() { pending?.Stop(); pending = null; }
            profiles.Unloaded += (_, _) => CancelSelection();
            foreach (var other in state.Profiles)
            {
                var chipId = "QuickLauncherProfileSelect-" + other.Id;
                void SelectProfile()
                {
                    CancelSelection();
                    if (other.Id != active.Id && Valid(at) && form.IsAncestorOf(profiles))
                        Apply(() => store.SelectProfile(at.Revision, other.Id, expected: at.SourceProof), "프로필을 전환했습니다.", "QuickLauncherConfigProfile", true);
                }
                void Manage(bool delete)
                {
                    CancelSelection();
                    if (!Valid(at) || !form.IsAncestorOf(profiles)) return;
                    if (delete && state.Profiles.Count == 1) { Say("프로필을 하나 이상 남겨 두세요.", true); return; }
                    creatingProfile = copyingProfile = false;
                    DrawConfiguration(other.Name, null, delete ? "QuickLauncherProfileCancelDelete" : "QuickLauncherProfileNameInput",
                        delete, other.Id);
                }
                bool mouseClick = false;
                var chip = Option(other.Name, chipId, other.Name + " 프로필", () =>
                {
                    CancelSelection();
                    if (!mouseClick) { SelectProfile(); return; }
                    mouseClick = false;
                    if (active.Id == other.Id) return;
                    // Keep the clicked chip alive until we know whether the user meant rename.
                    pending = new() { Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime) };
                    pending.Tick += (_, _) => SelectProfile();
                    pending.Start();
                }, other.Id == active.Id);
                chip.MinWidth = 36;
                chip.MaxWidth = 144;
                chip.Padding = new(5, 4, 5, 4);
                chip.MinHeight = 48;
                var chipBody = new DockPanel { IsHitTestVisible = false };
                chipBody.Children.Add(DuoOverview.Portrait(other.PreviewItem is { } sample ? [ProgramTransfer.ItemKey(sample.Title,sample)] : [],32));
                var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                titles.Children.Add(new TextBlock { Text = (active.Id == other.Id ? "✓ " : "") + other.Name, TextTrimming = TextTrimming.CharacterEllipsis });
                titles.Children.Add(new TextBlock { Text = $"버튼 {other.GroupCount}개", FontSize = 11 });
                chipBody.Children.Add(titles);
                chip.Content = chipBody;
                chip.ToolTip = other.Name + "\n끌어서 프로필 순서 바꾸기\n더블클릭 또는 F2로 이름 변경 · 우클릭으로 관리";
                AutomationProperties.SetHelpText(chip, (string)chip.ToolTip);
                chip.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    CancelSelection();
                    mouseClick = true;
                    if (e.ClickCount == 2) { e.Handled = true; mouseClick = false; Manage(false); }
                };
                var actionsMenu = new ContextMenu { PlacementTarget = chip };
                void Entry(string header, string gesture, Action action)
                {
                    var item = new MenuItem { Header = header, InputGestureText = gesture };
                    item.Click += (_, _) =>
                    {
                        CancelSelection();
                        if (Valid(at) && !busy && form.IsAncestorOf(profiles) && profiles.IsEnabled) action();
                    };
                    actionsMenu.Items.Add(item);
                }
                Entry("프로필 복사", "Ctrl+C", () => CopyProfile(at, other.Id));
                if (state.Profiles.Count > 1) Entry("잘라내기", "Ctrl+X", () => CopyProfile(at, other.Id, true));
                Entry(clip?.Reorder != null ? "이 앞에 붙여넣기" : "붙여넣기", "Ctrl+V", () => Paste(at, null, profile: other.Id));
                actionsMenu.Items.Add(new Separator());
                var renameItem = new MenuItem { Header = "이름 변경…", InputGestureText = "F2" };
                renameItem.Click += (_, _) => Manage(false);
                actionsMenu.Items.Add(renameItem);
                if (state.Profiles.Count > 1)
                {
                    var deleteItem = new MenuItem { Header = "프로필 삭제…", InputGestureText = "Delete" };
                    deleteItem.Click += (_, _) => Manage(true);
                    actionsMenu.Items.Add(deleteItem);
                }
                actionsMenu.Opened += (_, _) => CancelSelection();
                DecorateLauncherMenu(actionsMenu);
                chip.ContextMenu = actionsMenu;
                chip.PreviewKeyDown += (_, e) =>
                {
                    mouseClick = false;
                    if (e.Key is not (Key.F2 or Key.Delete) || e.IsRepeat) return;
                    e.Handled = true;
                    Manage(e.Key == Key.Delete);
                };
                profiles.Children.Add(ProfileOrderChip(chip, other.Id, profiles.Children.Count, at, () =>
                {
                    mouseClick = false;
                    CancelSelection();
                }));
                if (other.Id == active.Id) ids["QuickLauncherConfigProfile"] = chip;
            }
            var start = Option("+ 새 프로필", "QuickLauncherProfileCreateStart", "새 프로필 추가", () =>
            {
                creatingProfile = true;
                managingProfile = copyingProfile = false;
                DrawConfiguration("", null, "QuickLauncherProfileNameInput");
            });
            start.MinWidth = 36;
            start.FontSize = 12;
            start.IsEnabled = state.Profiles.Count < QuickLauncherStore.MaxProfiles;
            if (!start.IsEnabled) start.ToolTip = $"프로필을 {QuickLauncherStore.MaxProfiles}개까지 만들 수 있습니다.";
            profiles.Children.Add(start);
            var order = state.Profiles.ToList().FindIndex(p => p.Id == active.Id);
            var tools = new DockPanel { Margin = new(0, 2, 0, 2) };
            form.Children.Add(tools);
            var edit = Option("이름 변경", "QuickLauncherProfileEdit", "현재 프로필 이름 변경", () =>
                DrawConfiguration(active.Name, null, "QuickLauncherProfileNameInput", profileAction: active.Id));
            DockPanel.SetDock(edit, Dock.Right);
            tools.Children.Add(edit);
            void StartNamedCopy()
            {
                creatingProfile = copyingProfile = true;
                managingProfile = false;
                DrawConfiguration("", null, "QuickLauncherProfileNameInput");
            }
            foreach (int step in new[] { 1, -1 })
            {
                if (state.Profiles.Count < 2) break;
                var key = step < 0 ? "QuickLauncherProfileEarlier" : "QuickLauncherProfileLater";
                var move = Option(step < 0 ? "←" : "→", key, step < 0 ? "프로필 순서 바꾸기 · 한 칸 앞으로" : "프로필 순서 바꾸기 · 한 칸 뒤로",
                    () => ChangeProfile(at, () => store.MoveProfile(at.Revision, active.Id, step), "프로필 순서를 변경했습니다.", key));
                move.MinWidth = 36;
                move.IsEnabled = order + step >= 0 && order + step < state.Profiles.Count;
                DockPanel.SetDock(move, Dock.Right);
                tools.Children.Add(move);
            }
            if (state.Profiles.Count > 1)
            {
                var label = Label("순서", 11, "HabitMuted");
                label.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new(4, 0, 3, 0);
                label.ToolTip = "프로필 순서 바꾸기 · 위의 프로필을 끌어서 옮길 수도 있어요.";
                DockPanel.SetDock(label, Dock.Right);
                tools.Children.Add(label);
            }
            var summary = Label(state.Profiles.Count == 1 ? "현재 프로필" :
                $"프로필 {order+1} / {state.Profiles.Count}", 12, "HabitMuted");
            summary.VerticalAlignment = VerticalAlignment.Center;
            tools.Children.Add(summary);
            bool drafting = creatingProfile || selected != null;
            tools.Visibility = drafting ? Visibility.Collapsed : Visibility.Visible;
            profiles.IsEnabled = !drafting;
            TextBox Input(string value,string detail,StackPanel area)
            {
                var field=Field(detail,value);
                if(!ReferenceEquals(area,form)) {form.Children.Remove(field);area.Children.Add(field);}
                Identify(field,"QuickLauncherProfileNameInput",detail);field.ToolTip=detail;field.MaxLength=GeuttunDeckTargets.LabelLimit;
                ids["QuickLauncherProfileNameInput"]=field;profileDraftField=field;return field;
            }
            if (selected != null && confirmDelete && state.Profiles.Count > 1)
            {
                // A long list of inactive profiles would push the reason and
                // the safe action outside the viewport on a short screen.
                tabs.Visibility = profiles.Visibility = Visibility.Collapsed;
                string? blocked;
                try { blocked = store.LinkedDeck.LauncherLinkNotice(removingProfile: selected.Id); }
                catch (Exception error) when (Expected(error))
                {
                    blocked = "그뚠뎃 연결을 확인할 수 없어 삭제를 멈췄어요. " + GeuttunDeckView.ErrorText(error);
                }
                var title = Heading(blocked != null ? $"‘{selected.Name}’ 프로필을 삭제할 수 없어요" : $"‘{selected.Name}’ 프로필을 지울까요?");
                title.TextWrapping = TextWrapping.Wrap;
                title.TextTrimming = TextTrimming.None;
                if (blocked != null)
                {
                    var notice = Identify(Hint(blocked), "QuickLauncherProfileLinked", blocked);
                    AutomationProperties.SetLiveSetting(notice, System.Windows.Automation.AutomationLiveSetting.Polite);
                }
                else Hint(selected.GroupCount == 0 ? "등록한 바로가기가 없는 프로필이에요." :
                    $"바로가기 {selected.GroupCount}개도 함께 지워져요. 원본 파일과 앱은 그대로 남습니다.");
                var actions = new UniformGrid { Columns = 2, Margin = new Thickness(-2, 6, -2, 0) };
                form.Children.Add(actions);
                actions.Children.Add(Option(blocked == null ? "취소" : "목록으로", "QuickLauncherProfileCancelDelete",
                    blocked == null ? "프로필 삭제 취소" : "프로필 목록으로 돌아가기",
                    () => DrawConfiguration("", null, "QuickLauncherProfileSelect-" + selected.Id)));
                if (blocked != null)
                    actions.Children.Add(Option("다시 확인", "QuickLauncherProfileRecheck", "그뚠뎃 연결 다시 확인",
                        () => DrawConfiguration(selected.Name, null, "QuickLauncherProfileCancelDelete", true, selected.Id)));
                else
                    actions.Children.Add(Option("프로필 삭제", "QuickLauncherProfileConfirmDelete", selected.Name + " 프로필 삭제 확인",
                        () => ChangeProfile(at, () => store.RemoveProfile(at.Revision, selected.Id), "프로필을 삭제했어요.")));
                foreach (Button action in actions.Children) action.MinHeight = 44;
            }
            else if (selected != null)
            {
                name = Input(draft, "프로필 이름 변경", form);
                var actions = new WrapPanel();
                form.Children.Add(actions);
                var rename = Option("이름 변경", "QuickLauncherProfileRename", "프로필 이름 저장",
                    () => ChangeProfile(at, () => store.RenameProfile(at.Revision, selected.Id, Draft()), "프로필 이름을 변경했어요."));
                void Ready() => rename.IsEnabled = name.Text.Trim().Length != 0 && name.Text.Trim() != selected.Name;
                name.TextChanged += (_, _) => Ready();
                Ready();
                name.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter || !rename.IsEnabled) return;
                    e.Handled = true;
                    rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                };
                actions.Children.Add(rename);
                actions.Children.Add(Option("취소", "LauncherRenameCancel", "이름 변경 취소",
                    () => DrawConfiguration("", null, "QuickLauncherProfileSelect-" + selected.Id)));
            }
            else if(creatingProfile)
            {
                if (copyingProfile) Hint("바로가기와 배치, 그뚠이를 복제합니다. 앱 자동 전환 연결은 원본에 남습니다.");
                name=Input(draft,copyingProfile ? "복제할 프로필 이름" : "새 프로필 이름",form);
                var row=new WrapPanel();form.Children.Add(row);
                var create=Option(copyingProfile ? "복제하기" : "만들기","QuickLauncherProfileCreate",copyingProfile ? "독립된 프로필로 복제" : "이름을 입력한 새 프로필 만들기",
                    ()=>ChangeProfile(at, ()=>copyingProfile ? store.CopyProfile(at.Revision,active.Id,Draft(),appearance.Mascot) : store.AddProfile(at.Revision,Draft()),
                        "새 프로필을 열었습니다."));
                void Ready() => create.IsEnabled=!string.IsNullOrWhiteSpace(name.Text)&&state.Profiles.Count<QuickLauncherStore.MaxProfiles;
                name.TextChanged+=(_,_)=>Ready();Ready();
                name.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter && create.IsEnabled){e.Handled=true;create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
                row.Children.Add(create);row.Children.Add(Option("취소","QuickLauncherProfileCreateCancel","새 프로필 만들기 취소",()=>{
                    creatingProfile=copyingProfile=false;DrawConfiguration("",null,"QuickLauncherProfileCreateStart");
                }));
            }
            if (!drafting)
            {
                var commands = new UniformGrid { Rows = 1, Margin = new(-2, 1, -2, 4) };
                form.Children.Add(commands);
                var copy = Option("복사", "QuickLauncherProfileCopy", "현재 프로필 복사 (Ctrl+C) · 앱 연결은 원본에 남아요",
                    () => CopyProfile(at, active.Id));
                var paste = Option("붙여넣기", "QuickLauncherProfilePaste", "새 프로필로 등록하거나 복사한 버튼을 배치합니다 (Ctrl+V)",
                    () => Paste(at, null, profile: active.Id));
                AutomationProperties.SetAcceleratorKey(copy, "Ctrl+C");
                AutomationProperties.SetAcceleratorKey(paste, "Ctrl+V");
                commands.Children.Add(copy);
                commands.Children.Add(paste);
                if (state.Profiles.Count > 1)
                    commands.Children.Add(Option("삭제…", "QuickLauncherProfileDelete", "현재 프로필 삭제 (Delete)",
                        () => DrawConfiguration(active.Name, null, "QuickLauncherProfileCancelDelete", true, active.Id)));
                var links=Section("그뚠뎃과 앱 자동 전환" + (routing?.SwitchingBlocked == true ? "  ·  정지" : ""),
                    "QuickLauncherProfileLinks",linkingApps,on=>linkingApps=on);
                if (linkingApps)
                {
                    const string linkKey = "QuickLauncherProfileLinks";
                    var deck = store.LinkedDeck;
                    var routes = routing?.Profiles?.Where(p => p.LauncherProfileId == active.Id).Select(p => p.Name).ToArray() ?? [];
                    var info = Label(routing == null ? "그뚠뎃 설정을 읽을 수 없습니다. 그뚠뎃 배치 파일을 확인해 주세요." :
                        (routes.Length > 0 ? $"함께 전환할 그뚠뎃 프로필 · {string.Join(", ", routes)}\n" : "") +
                        "그뚠뎃 프로필 메뉴에서 ‘앱 연결’과 ‘같이 바꿀 런처 프로필’을 선택하세요. 잠금과 자동 전환은 두 위젯에 함께 적용됩니다.",11,"HabitMuted");
                    info.TextWrapping = TextWrapping.Wrap;
                    links.Children.Add(info);
                    if (routing is { } settings)
                    {
                        void Update(Func<GeuttunDeckState> save) => Apply(() =>
                        {
                            routing = GeuttunDeckStore.RoutingOnly(save());
                            return store.Read();
                        }, "그뚠뎃과 런처의 자동 전환 설정을 변경했습니다.", linkKey);
                        var actions = new WrapPanel();
                        links.Children.Add(actions);
                        actions.Children.Add(Option(settings.AutoProfilesLocked ? "프로필 잠금 풀기" : "지금 프로필 잠그기",
                            "QuickLauncherLockSwitch", "현재 그뚠뎃과 런처 프로필 유지", () =>
                                Update(() => deck.SetAutoProfilesLocked(!settings.AutoProfilesLocked))));
                        actions.Children.Add(Option(settings.AutoProfilesPaused == true ? "자동 전환 켜기" : "자동 전환 끄기",
                            "QuickLauncherPauseSwitch", "앱에 따른 그뚠뎃과 런처 전환", () =>
                                Update(() => deck.SetAutoProfilesPaused(settings.AutoProfilesPaused != true))));
                    }
                    if (active.Apps.Count != 0) links.Children.Add(Label("이전 런처 연결 · 그뚠뎃에 연결하지 않은 앱에만 적용",11,"HabitMuted"));
                    foreach(var app in active.Apps)
                    {
                        var row = new DockPanel();
                        var remove = Option("연결 해제","QuickLauncherUnlink-"+app,app+" 연결 해제",()=>
                            Apply(() => RememberEdit(at, () => store.LinkProfileApp(at.Revision, active.Id, app, false), "앱 연결 해제"),"앱 연결을 해제했습니다.",linkKey));
                        DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);
                        var label = Label(app,12);label.ToolTip=app;label.VerticalAlignment=VerticalAlignment.Center;
                        row.Children.Add(label);links.Children.Add(row);
                    }
                }
                var manage=Section("프로필 백업 · 가져오기","QuickLauncherConfigManagement",managingProfile,on=>{
                    managingProfile=on;if(on)creatingProfile=false;
                });
                if(managingProfile)
                {
                    var backup = new WrapPanel();
                    manage.Children.Add(backup);
                    backup.Children.Add(Option("내보내기…","QuickLauncherProfileExport","현재 런처 프로필을 파일로 저장",()=>_ = TransferProfile(at,true)));
                    var restore = Option("가져오기…","QuickLauncherProfileImport","새 프로필로 가져오기",()=>_ = TransferProfile(at,false));
                    restore.IsEnabled = state.Profiles.Count < QuickLauncherStore.MaxProfiles;
                    backup.Children.Add(restore);
                    backup.Children.Add(Option("공유 파일 만들기…","LauncherShareExport","경로와 화면 정보를 제외해 공유",()=>LauncherTools.Safe(()=>ExportSelection(at))));
                    backup.Children.Add(Option("공유 파일 열기…","LauncherShareImport","미리보기와 이 PC의 실행 대상 연결",()=>_ = ImportSelection(at)));
                    var named = Option("이름 지정 복제…", "QuickLauncherProfileCopyStart", "새 이름을 지정해 현재 프로필 복제", StartNamedCopy);
                    named.IsEnabled = start.IsEnabled;
                    backup.Children.Add(named);
                    AddBackupPicker(manage,at);
                    var note = Label("백업에 파일 경로와 링크가 포함됩니다. 앱 자동 전환 연결은 이 PC에만 남습니다.",11,"HabitMuted");
                    note.TextWrapping = TextWrapping.Wrap;
                    manage.Children.Add(note);
                }
            }
        }
        var target = focusId != null && ids.TryGetValue(focusId,out var control) && control.IsEnabled
            ? control : ids["QuickLauncherTab-" + launcherTab];
        // Expanding a section rebuilds the sheet. Return to its actual toggle,
        // not an inert focus stop above the newly revealed controls.
        if (target is Expander section)
        {
            section.ApplyTemplate();
            if (section.Template?.FindName("HeaderSite", section) is ToggleButton headerToggle) target = headerToggle;
        }
        target.Focus();
        if (selected != null && name != null) name.SelectAll();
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
