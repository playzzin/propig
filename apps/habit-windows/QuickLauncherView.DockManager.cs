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
    internal Action? PreviewDeck { get; init; }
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

    private void QuickEditShortcut(At at, LauncherGroup group)
    {
        if (busy || !Valid(at) || group is not { Workspace:null, Items.Count:1 } ||
            (ManagerWindow ?? Window.GetWindow(this)) is not { } owner) return;
        var old = group.Items[0];
        var original = ProgramTransfer.ItemKey(group.Name,old);
        SetBusy(true);
        try
        {
            var result = DuoShortcutEditor.Show(owner,original,$"그뚠런처  ·  {group.Slot+1}번",false,
                () => Valid(at) && owner.IsVisible,PreviewExternal == null ? new GeuttunDeckLauncher(start:start) : null);
            if (result == null || !Valid(at) || result.Key == original) return;
            var edited = ProgramTransfer.AsButton(result.Key) with
            {
                Title = result.Key.Title == original.Title ? old.Title : result.Key.Title,
                Extra = old.Extra,
                Icon = original.Icon == result.Key.Icon && original.Image == result.Key.Image ? old.Icon :
                    result.Key.Action == "web" ? result.Key.Icon : null,
                DeckImage = original.Image == result.Key.Image ? old.DeckImage : result.Key.StoredImage
            };
            state = RememberEdit(at, () => store.EditItem(at.Revision,group.Id,0,edited,
                renameButton:result.Key.Title!=original.Title),"빠른 편집");
            if (edited is { Action:"web", Icon:"globe", DeckImage:null } && WebLogos != null)
                _ = WebLogos.Get(edited.Target,register:true);
            RenderGroups();
            Say("버튼을 저장했어요.",offerUndo:state.Revision!=at.Revision);
            FocusGroup(group.Id);
        }
        catch(Exception e) when (Expected(e)) { Report(at,e); }
        finally { if (at.Lifetime == lifetime) SetBusy(false); }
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

    private void ShowDockMenu(bool atPointer = false, Button? opener = null)
    {
        if (!Live || busy || dockFolded || (opener ?? CharacterButton) is not { IsVisible: true } anchor) return;
        if (menu != null) menu.IsOpen = false;
        var options = new ContextMenu
        {
            PlacementTarget = anchor, Placement = atPointer ? PlacementMode.MousePoint :
                opener == null ? PlacementMode.Right : PlacementMode.Bottom
        };
        var ticket = Position();
        MenuItem Entry(string id, string name, Action action, string? icon = null)
        {
            var item = Identify(new MenuItem { Header = name }, id, name);
            if (icon != null)
            {
                var glyph = GlyphLabel(icon, 13);
                glyph.Foreground = Colors.SheetInk;
                item.Icon = glyph;
            }
            item.Click += (_, _) =>
            {
                if (!busy && Live && !dockFolded && anchor.IsVisible && ReferenceEquals(anchor.ContextMenu, options) && Position() == ticket)
                    action();
            };
            return item;
        }

        var settings = Entry("QuickLauncherConfigure", "런처 설정…", () => ShowLauncherConfiguration(), "\uE713");
        settings.ToolTip = "버튼 수와 모양, 그뚠이, 프로필";
        settings.InputGestureText = "Ctrl+,";
        options.Items.Add(settings);
        options.Items.Add(Entry("QuickLauncherLayoutEdit", editingLayout ? "배치 편집 완료" : "배치 편집",
            () => SetLayoutEditing(!editingLayout), editingLayout ? "\uE73E" : "\uE70F"));
        options.Items.Add(Entry("QuickLauncherManage", "바로가기 관리…", ShowManager, "\uE8FD"));
        if (ticket is {} location) WorkspaceActions(options,location);
        if (PreviewDeck is { } deck)
            options.Items.Add(Entry("QuickLauncherPreviewDeck", "그뚠뎃 열기", deck, "\uE80F"));
        else options.Items.Add(Entry("QuickLauncherImportWindows", "열린 창 가져오기…", () =>
        {
            if (Position() is { } at) _ = ImportWindows(at);
        }, "\uE8B5"));
        options.Items.Add(new Separator());
        var screen = GlyphLabel("\uE7F4", 13);
        screen.Foreground = Colors.SheetInk;
        var window = Identify(new MenuItem { Header = "창 관리", Icon = screen }, "QuickLauncherWindow", "창 관리");
        if (Window.GetWindow(this) is ProPigWindow host)
        {
            window.Items.Add(host.BuildWidgetTransparencyMenu());
            host.AddDockPlacementActions(window);
            window.Items.Add(Entry("QuickLauncherCenter", "화면 가운데로", () => centerHost?.Invoke()));
            window.Items.Add(new Separator());
            window.Items.Add(Entry("QuickLauncherSettings", "창 동작 설정…", () => settingsHost?.Invoke()));
            if (PreviewDeck == null)
                window.Items.Add(new MenuItem { Header = "위젯 관리…", Command = ProPigWindow.ManageWidgetsCommand, CommandTarget = host });
        }
        var packaged = DesktopShortcut.CurrentApplicationId() != null;
        if (packaged)
        {
            var startup = WidgetStartup.CreateMenuItem(true);
            startup.SetResourceReference(ForegroundProperty, "QrDim");
            startup.SetResourceReference(MenuItem.HeaderTemplateProperty, "QuickStartupHeader");
            window.Items.Add(startup);
            _ = WidgetStartup.RefreshAsync(startup, true);
        }
        window.Items.Add(Entry("QuickLauncherClose", "런처 닫기", () => closeHost?.Invoke(), "\uE711"));
        options.Items.Add(window);
        options.Items.Add(Entry("QuickLauncherMenuFold", "런처 접기", () => RequestFold(true), "\uE70E"));
        options.Opened += (_, _) => menu = options;
        options.Closed += (_, _) => { if (ReferenceEquals(menu, options)) menu = null; };
        DecorateLauncherMenu(options);
        anchor.ContextMenu = options;
        options.IsOpen = true;
    }

    private void SetAppearance(LauncherAppearance value, string? returnTo = null)
    {
        if (state == null || Position() is not {} at) return;
        try
        {
            bool localPose = state.ActiveProfileId != QuickLauncherStore.DefaultProfileId;
            if (localPose && value.Mascot != appearance.Mascot)
                state = RememberEdit(at, () => store.SetProfileMascot(at.Revision, value.Mascot), "프로필 캐릭터를 바꿨어요.");
            else
                accountAppearance = store.SaveAppearance(localPose ? value with { Mascot = accountAppearance.Mascot } : value);
            SetDockAppearance(accountAppearance);
            RenderDock();
            if (ManagerWindow != null) ApplySheetPalette();
            if (showingConfiguration) DrawConfiguration(profileDraftField?.Text ?? "",null,returnTo ?? "QuickLauncherConfigMascot-"+appearance.Mascot);
        }
        catch (QuickLauncherStore.HistoryConflict error) { Report(at, error); }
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

    private void EditMember(At at, LauncherGroup group, int index, bool repair = false)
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
        CheckBox? repairOthers = null;
        if (original.Action is "app" or "file" or "folder")
        {
            void Browse()
            {
                if (!Valid(at) || !form.IsAncestorOf(target) || (ManagerWindow ?? Window.GetWindow(this)) is not { } owner) return;
                try
                {
                    var path = GeuttunQuickAdd.BrowseReplacement(owner, original.Action);
                    if (path == null || !Valid(at) || !form.IsAncestorOf(target)) return;
                    target.Text = path;
                    target.Focus();
                }
                catch (Exception error) when (Expected(error)) { Report(at, error); }
            }
            form.Children.Add(Command("새 경로 선택…", "QuickLauncherReconnect", "선택한 뒤 저장하면 경로를 바꿉니다.", Browse));
            int otherCount = state?.Groups.Count(g => g.Id != group.Id && g.Workspace == null &&
                g.Items.Any(i => QuickLauncherStore.SameTarget(i, original))) ?? 0;
            if (otherCount > 0 && group.Workspace == null)
            {
                repairOthers = Identify(new CheckBox { Content = $"같은 경로 {otherCount}개도 함께 변경", MinHeight = 38,
                    VerticalContentAlignment = VerticalAlignment.Center, Foreground = Colors.SheetInk,
                    ToolTip = "이 프로필의 같은 종류만 변경합니다. 이름과 그림은 유지합니다." },
                    "LauncherRepairMatching", "같은 경로 함께 변경");
                form.Children.Add(repairOthers);
            }
            if (repair) Dispatcher.InvokeAsync(Browse, DispatcherPriority.ContextIdle);
        }
        string? iconId = original.Icon;
        bool choseIcon = false;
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
                choseIcon = true;
                preview.Content = ItemPicture(original with { Icon = id, DeckImage = null, Title = name.Text }, 24);
            }
            row.Children.Add(Command("사이트 로고", "LauncherWebLogo", "저장하면 사이트 로고를 가져옵니다.", () => Preview("globe")));
            row.Children.Add(Command("첫 글자로 표시", "LauncherWebInitial", "기본 글자 타일 사용", () => Preview(null)));
            form.Children.Add(row);
            var gallery = GeuttunDeckEditor.IconGallery((Style)FindResource("WidgetManagerButton"), id => Preview(id));
            gallery.Header = "그뚠뎃 아이콘 선택";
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
                var edited = next with
                {
                    Title = title, Icon = next.Action == "web" ? (original.Action == "web" ? iconId : "globe") : null,
                    DeckImage = choseIcon ? null : next.Action == original.Action && original.DeckImage != null ? original.DeckImage : next.DeckImage
                };
                state = RememberEdit(at, () => store.EditItem(at.Revision, group.Id, index, edited,
                    repairMatches: repairOthers?.IsChecked == true,
                    renameButton: group.Name == original.Title), "항목을 변경했어요.");
                if (edited is { Action: "web", Icon: "globe", DeckImage: null } && WebLogos != null &&
                    (choseIcon || original.Target != edited.Target))
                    _ = WebLogos.Get(edited.Target, register: true);
                CloseForm();
                RenderGroups();
                Say("항목을 변경했어요.", offerUndo: state.Revision != at.Revision);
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
