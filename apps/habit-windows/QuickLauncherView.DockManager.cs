using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    internal Window? ManagerWindow { get; private set; }
    internal Func<Task<IReadOnlyList<LauncherItem>>>? ReadOpenWindows { get; set; }
    private CancellationTokenSource? importing;

    private void ShowManager()
    {
        if (!compact || dockFolded || !Live) return;
        sheetGroup = null; standaloneForm = false;
        EnsureSheet();
        CloseForm(false); LayoutSheet(); RenderGroups();
    }

    private void CloseDockWindows()
    {
        StopNotice();
        StopImport();
        ManagerWindow?.Close();
    }

    private void EditGroup(At at, LauncherGroup group)
    {
        if (busy || !Valid(at)) return;
        expanded.Add(group.Id);
        sheetGroup = group.Id; standaloneForm = false;
        EnsureSheet();
        CloseForm(false); LayoutSheet(); RenderGroups();
        if (groupButtons.TryGetValue(group.Id, out var run)) { run.BringIntoView(); run.Focus(); }
    }

    private void ShowDockMenu()
    {
        if (!Live || busy || dockFolded || dockMenu == null) return;
        var options = new ContextMenu { PlacementTarget = dockMenu, Placement = PlacementMode.Right };
        MenuItem Entry(string id, string name, Action action)
        {
            var item = Identify(new MenuItem { Header = name }, id, name);
            item.Click += (_, _) => { if (Live && !busy && !dockFolded) action(); };
            return item;
        }
        var add=Entry("QuickLauncherMenuAdd", "+ 바로가기 추가…", () => { if(Position() is {} at) OpenFirstEmpty(at); });
        add.IsEnabled=FirstFreeInView()!=null;
        options.Items.Add(add);
        var arrange=Entry("QuickLauncherLayoutEdit",editingLayout?"배치 편집 완료":"배치 편집",()=>SetLayoutEditing(!editingLayout));
        arrange.IsCheckable=true;arrange.IsChecked=editingLayout;
        arrange.ToolTip="이동할 칸을 선택하고 바로가기를 편집하거나 삭제합니다.";
        options.Items.Add(arrange);
        options.Items.Add(Entry("QuickLauncherConfigure", "배치 · 프로필…", ShowLauncherConfiguration));
        if (state is { Profiles.Count: > 1 } visible && Position() is { } profilePosition)
        {
            var chooser = new MenuItem { Header = "프로필 전환" };
            foreach (var profile in visible.Profiles)
            {
                string label = $"{profile.Name}  ·  {Arrangements.First(x => x.Id == profile.Layout).Label}  ·  {profile.GroupCount}개";
                var choice = Entry("QuickLauncherChoose-" + profile.Id, label, () =>
                    ChangeConfiguration(profilePosition, () => store.SelectProfile(profilePosition.Revision, profile.Id),
                        $"‘{profile.Name}’ 프로필을 열었습니다.", false));
                choice.IsChecked = profile.Id == visible.ActiveProfileId;
                chooser.Items.Add(choice);
            }
            options.Items.Add(chooser);
        }
        AddLauncherSizeMenu(options);
        if (Window.GetWindow(this) is ProPigWindow host)
        {
            options.Items.Add(host.BuildWidgetTransparencyMenu());
            host.AddDockPlacementActions(options);
        }
        if(QuickLauncherArrangement.IsStrip(arrangement.Layout) && PageCount()>1)
        {
            var pages=new MenuItem { Header=$"버튼 페이지 {dockPage+1} / {PageCount()}" };
            var back=Entry("QuickLauncherMenuPagePrevious","이전 버튼 페이지",()=>ChangePage(-1,false));
            var next=Entry("QuickLauncherMenuPageNext","다음 버튼 페이지",()=>ChangePage(1,false));
            back.IsEnabled=dockPage>0;next.IsEnabled=dockPage+1<PageCount();
            pages.Items.Add(back);pages.Items.Add(next);options.Items.Add(pages);
        }
        options.Items.Add(Entry("QuickLauncherManage", "바로가기 관리…", ShowManager));
        options.Items.Add(Entry("QuickLauncherImportWindows", "현재 열린 항목 가져오기…", () =>
        {
            if (Position() is { } at) _ = ImportWindows(at);
        }));
        options.Items.Add(new Separator());
        AddSkinMenu(options, "QuickLauncherTheme", "테마", appearance.Theme, QuickLauncherSkins.Themes,
            id => appearance with { Theme = id });
        AddSkinMenu(options, "QuickLauncherTint", "색", QuickLauncherSkins.TintId(appearance.Tint), QuickLauncherSkins.Tints,
            id => appearance with { Tint = id });
        AddSkinMenu(options, "QuickLauncherMascotChoice", "캐릭터", appearance.Mascot, QuickLauncherSkins.Mascots,
            id => appearance with { Mascot = id });
        options.Items.Add(new Separator());
        options.Items.Add(Entry("QuickLauncherSettings", "위젯 설정…", () => settingsHost?.Invoke()));
        var packaged = DesktopShortcut.CurrentApplicationId() != null;
        var startup = WidgetStartup.CreateMenuItem(packaged);
        if (!packaged) startup.Header = "로그인 시 시작 · 설치본 전용";
        startup.SetResourceReference(ForegroundProperty, "QrDim");
        startup.SetResourceReference(MenuItem.HeaderTemplateProperty, "QuickStartupHeader");
        options.Items.Add(startup);
        _ = WidgetStartup.RefreshAsync(startup, packaged);
        options.Items.Add(Entry("QuickLauncherMenuFold", "런처 접기", () => RequestFold(true)));
        options.Items.Add(Entry("QuickLauncherCenter", "화면 가운데로", () => centerHost?.Invoke()));
        options.Items.Add(Entry("QuickLauncherClose", "런처 닫기", () => closeHost?.Invoke()));
        options.Opened += (_, _) => menu = options;
        options.Closed += (_, _) => { if (ReferenceEquals(menu, options)) menu = null; };
        DecorateLauncherMenu(options);
        dockMenu.ContextMenu = options;
        options.IsOpen = true;
    }

    private void SetAppearance(LauncherAppearance value, string? returnTo = null)
    {
        try
        {
            if (state == null || Position() is not {} at) return;
            bool localPose = state.ActiveProfileId != QuickLauncherStore.DefaultProfileId;
            if (localPose && value.Mascot != appearance.Mascot)
                state = store.SetProfileMascot(at.Revision,value.Mascot);
            else
                accountAppearance = store.SaveAppearance(localPose ? value with { Mascot = accountAppearance.Mascot } : value);
            SetDockAppearance(accountAppearance);
            RenderDock();
            if (ManagerWindow != null) ApplySheetPalette();
            if (showingConfiguration) DrawConfiguration(profileDraftField?.Text ?? "",null,returnTo ?? "QuickLauncherConfigMascot-"+appearance.Mascot);
        }
        catch (Exception error) when (Expected(error)) { Say(error.Message, true); }
    }

    private void ConfirmUngroup(At at, LauncherGroup group)
    {
        if (!Valid(at) || group.Items.Count < 2) return;
        BeginForm($"‘{group.Name}’을 바로가기 {group.Items.Count}개로 나눌까요?", group.Id);
        var actions = FormActions();
        AddTo(actions, Command("그룹 풀기", "QuickLauncherConfirm", "그룹을 개별 바로가기로 나누기", () =>
            Save(at, () => store.Ungroup(at.Revision, group.Id), "개별 바로가기로 나눴습니다.", group.Id), true));
        AddCancel(actions);
    }

    private void EditMember(At at, LauncherGroup group, int index)
    {
        if (!Valid(at) || busy) return;
        var original = group.Items[index];
        BeginForm("항목 편집", group.Id);
        form.Children.Add(Label("이름", 11, "HabitMuted"));
        var name = Field("항목 이름", original.Title);
        Identify(name, "QuickLauncherItemName", "항목 이름");
        form.Children.Add(Label("파일 경로 또는 웹 주소", 11, "HabitMuted"));
        var target = Field("항목 대상", original.Target);
        target.MaxLength = 4096;
        Identify(target, "QuickLauncherItemTarget", "항목 대상");
        string? iconId = original.Icon;
        if (original.Action == "web")
        {
            var row = new DockPanel { Margin = new(0,5,0,4) };
            var preview = new ContentControl { Content = ItemPicture(original, 24), Margin = new(3) };
            DockPanel.SetDock(preview, Dock.Left);
            row.Children.Add(preview);
            void Preview(string? id)
            {
                if (!Valid(at) || !form.IsAncestorOf(row)) return;
                iconId = id;
                preview.Content = ItemPicture(original with { Icon = id, Title = name.Text }, 24);
            }
            row.Children.Add(Command("첫 글자로 표시", "LauncherWebInitial", "기본 글자 타일 사용", () => Preview(null)));
            form.Children.Add(row);
            var gallery = GeuttunDeckEditor.IconGallery((Style)FindResource("WidgetManagerButton"), id => Preview(id));
            gallery.Header = "XL 아이콘 선택";
            form.Children.Add(gallery);
        }
        var actions = FormActions();
        async Task Submit()
        {
            if (!Valid(at) || busy || !form.IsAncestorOf(target)) return;
            var title = name.Text.Trim();
            if (!GeuttunDeckTargets.ValidLabel(title)) { Say("항목 이름을 1~48자로 입력하세요.", true); name.Focus(); return; }
            var address = target.Text.Trim();
            SetBusy(true);
            try
            {
                var next = original;
                if (address != original.Target)
                    next = await Task.Run(() => QuickLauncherStore.FromEntry(new GeuttunDeckDropData.Entry(false, address)));
                if (!Valid(at) || !form.IsAncestorOf(target)) return;
                state = store.EditItem(at.Revision, group.Id, index, next with { Title = title, Icon = next.Action == "web" ? iconId : null });
                CloseForm();
                RenderGroups();
                Say("항목을 변경했습니다.");
                FocusGroup(group.Id);
            }
            catch (Exception error) when (Expected(error)) { Report(at, error); }
            finally { if (at.Lifetime == lifetime) SetBusy(false); }
        }
        AddCancel(actions);
        AddTo(actions, Command("저장", "QuickLauncherSubmit", "항목 편집 저장", () => _ = Submit(), true));
        target.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Submit(); } };
        name.Focus(); name.SelectAll();
    }

    private void StopImport()
    {
        importing?.Cancel();
        importing = null;
    }

    private async Task ImportWindows(At at)
    {
        if (busy || !Valid(at)) return;
        BeginForm("현재 열린 항목 가져오기", null);
        var waiting = Label("열려 있는 창을 확인하고 있습니다.", 12, "HabitMuted");
        waiting.TextWrapping = TextWrapping.Wrap;
        waiting.TextTrimming = TextTrimming.None;
        form.Children.Add(waiting);
        var actions = FormActions();
        AddCancel(actions);
        var source = new CancellationTokenSource();
        importing = source;
        bool Here() => ReferenceEquals(importing, source) && !source.IsCancellationRequested && Valid(at);
        var provider = ReadOpenWindows;
        try
        {
            var candidates = provider == null ? await QuickLauncherOpenWindows.ReadAsync(source.Token) : await provider();
            if (!Here()) return;
            form.Children.Remove(actions);
            if (candidates.Count == 0)
            {
                waiting.Text = "가져올 수 있는 열린 항목이 없습니다.";
                form.Children.Add(actions);
                return;
            }
            waiting.Text = "추가할 항목을 선택하세요. 선택한 창만 다시 확인합니다.";
            var list = new StackPanel();
            var choices = new List<(LauncherItem Item, CheckBox Pick)>();
            var viewer = new ScrollViewer { Content = list, MaxHeight = 205, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            viewer.SetResourceReference(StyleProperty, "HabitScrollViewer");
            form.Children.Add(viewer);
            var modes = new UniformGrid { Columns = 2, Margin = new Thickness(0, 7, 0, 3) };
            var together = Identify(new RadioButton { Content = "실행 그룹 하나", IsChecked = true, GroupName = "LauncherImportMode", ToolTip = "한 번에 여는 그룹 한 개로 추가" },
                "QuickLauncherImportGroup", "실행 그룹 하나로 추가");
            var separate = Identify(new RadioButton { Content = "각각 추가", GroupName = "LauncherImportMode", ToolTip = "선택마다 도크에 바로가기 한 개를 추가" },
                "QuickLauncherImportSeparate", "각각 바로가기로 추가");
            foreach (var mode in new[] { separate, together })
            {
                mode.MinHeight = 27; mode.VerticalContentAlignment = VerticalAlignment.Center;
                mode.SetResourceReference(ForegroundProperty, "HabitText");
                modes.Children.Add(mode);
            }
            form.Children.Add(modes);
            var tally = Label("선택한 항목 없음", 10.5, "HabitMuted");
            tally.Margin = new Thickness(2, 3, 0, 0);
            form.Children.Add(tally);
            Button? submit = null;
            submit = Command("선택 항목 등록", "QuickLauncherImportSubmit", "선택한 열린 항목으로 실행 그룹 만들기", () => _ = Confirm(), true);
            submit.IsEnabled = false;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                var pick = Identify(new CheckBox { Content = PickerFace(candidate), ToolTip = candidate.Target, MinHeight = 32, Margin = new Thickness(1, 1, 1, 1), VerticalContentAlignment = VerticalAlignment.Center },
                    "QuickLauncherWindowCandidate-" + i, candidate.Title);
                pick.SetResourceReference(StyleProperty, "HabitOption");
                pick.Checked += Changed; pick.Unchecked += Changed;
                choices.Add((candidate, pick));
                list.Children.Add(pick);
            }
            void Changed(object sender, RoutedEventArgs e)
            {
                var n = choices.Count(pair => pair.Pick.IsChecked == true);
                tally.Text = n == 0 ? "선택한 항목 없음" : $"{n}개 선택";
                submit.IsEnabled = n is > 0 and <= QuickLauncherStore.MaxItems;
                if (n > QuickLauncherStore.MaxItems) Say($"실행 그룹 하나에는 {QuickLauncherStore.MaxItems}개까지 담을 수 있습니다.", true);
            }
            actions.Children.Clear();
            AddCancel(actions);
            AddTo(actions, submit);
            form.Children.Add(actions);
            async Task Confirm()
            {
                if (busy || !Here() || submit?.IsEnabled != true) return;
                var selected = choices.Where(pair => pair.Pick.IsChecked == true).Select(pair => pair.Item).ToArray();
                if (selected.Length is 0 or > QuickLauncherStore.MaxItems) return;
                var asSeparate = separate.IsChecked == true;
                submit.IsEnabled = modes.IsEnabled = false;
                foreach (var pair in choices) pair.Pick.IsEnabled = false;
                try
                {
                    bool stillOpen;
                    if (provider == null) stillOpen = await QuickLauncherOpenWindows.StillOpenAsync(selected, source.Token);
                    else
                    {
                        var fresh = await provider();
                        stillOpen = QuickLauncherOpenWindows.SameSelection(selected, fresh);
                    }
                    if (!Here()) return;
                    if (!stillOpen) { Say("선택한 창이 바뀌었습니다. 현재 열린 항목을 다시 가져오세요.", true); return; }
                    Save(at, () => asSeparate ? store.AddSeparately(at.Revision, selected) : store.Add(at.Revision, null, null, selected),
                        asSeparate ? "선택한 항목을 각각 추가했습니다." : "선택한 열린 항목으로 그룹을 만들었습니다.",showCreated:true);
                }
                catch (OperationCanceledException) { }
                catch (Exception error) when (Expected(error)) { if (Here()) Report(at, error); }
                finally
                {
                    if (Here())
                    {
                        modes.IsEnabled = true;
                        foreach (var pair in choices) pair.Pick.IsEnabled = true;
                        Changed(submit, new RoutedEventArgs());
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (Expected(error)) { if (Here()) Say(error.Message, true); }
    }
}
