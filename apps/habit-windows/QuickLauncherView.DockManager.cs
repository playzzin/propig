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
        if (ManagerWindow is { } existing) { existing.Activate(); return; }
        if (Window.GetWindow(this) is not { } owner) return;
        var manager = new Window { Owner = owner, Title = "그뚠 런처 · 바로가기 관리", Content = managerRoot,
            Width = 410, Height = 470, MinWidth = 270, MinHeight = 250, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        manager.SetResourceReference(Window.BackgroundProperty, "GeuttunBrushSurface");
        manager.SetResourceReference(Window.ForegroundProperty, "HabitText");
        AutomationProperties.SetAutomationId(manager, "QuickLauncherManager");
        ManagerWindow = manager;
        manager.Closed += (_, _) =>
        {
            if (!ReferenceEquals(ManagerWindow, manager)) return;
            ManagerWindow = null;
            manager.Content = null;
            CloseForm();
            groupButtons.Clear();
            groups.Children.Clear();
        };
        RenderGroups();
        manager.Show();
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
        ShowManager();
        CloseForm();
        RenderGroups();
        if (groupButtons.TryGetValue(group.Id, out var run))
        {
            run.BringIntoView();
            run.Focus();
        }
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
        options.Items.Add(Entry("QuickLauncherManage", "바로가기 관리…", ShowManager));
        options.Items.Add(Entry("QuickLauncherImportWindows", "현재 열린 항목 가져오기…", () =>
        {
            if (Position() is { } at) _ = ImportWindows(at);
        }));
        options.Items.Add(new Separator());
        void Choices(string id, string title, string selected, (string Id, string Text)[] choices, Func<string, LauncherAppearance> next)
        {
            var menu = Identify(new MenuItem { Header = title }, id, title);
            foreach (var choice in choices)
            {
                var item = Entry(id + "-" + choice.Id, choice.Text, () => SetAppearance(next(choice.Id)));
                item.IsCheckable = true;
                item.IsChecked = choice.Id == selected;
                menu.Items.Add(item);
            }
            options.Items.Add(menu);
        }
        Choices("QuickLauncherTheme", "테마", appearance.Theme, [("midnight","차콜"),("light","밝게"),("system","위젯 테마")],
            id => appearance with { Theme = id });
        Choices("QuickLauncherMascotChoice", "캐릭터", appearance.Mascot, [("pig","그뚠 돼지"),("star","별"),("none","숨기기")],
            id => appearance with { Mascot = id });
        Choices("QuickLauncherTint", "포인트 색", appearance.Tint, [("mint","민트"),("sky","하늘"),("rose","분홍"),("amber","호박색"),("violet","보라")],
            id => appearance with { Tint = id });
        options.Items.Add(new Separator());
        options.Items.Add(Entry("QuickLauncherSettings", "위젯 설정…", () => settingsHost?.Invoke()));
        var packaged = DesktopShortcut.CurrentApplicationId() != null;
        var startup = WidgetStartup.CreateMenuItem(packaged);
        options.Items.Add(startup);
        _ = WidgetStartup.RefreshAsync(startup, packaged);
        options.Items.Add(Entry("QuickLauncherCenter", "화면 가운데로", () => centerHost?.Invoke()));
        options.Items.Add(Entry("QuickLauncherClose", "런처 닫기", () => closeHost?.Invoke()));
        options.Opened += (_, _) => menu = options;
        options.Closed += (_, _) => { if (ReferenceEquals(menu, options)) menu = null; };
        dockMenu.ContextMenu = options;
        options.IsOpen = true;
    }

    private void SetAppearance(LauncherAppearance value)
    {
        try
        {
            appearance = store.SaveAppearance(value);
            PaintDock();
            RenderDock();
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
        var actions = FormActions();
        async Task Submit()
        {
            if (!Valid(at) || busy || !ReferenceEquals(input, target)) return;
            var title = name.Text.Trim();
            if (!GeuttunDeckTargets.ValidLabel(title)) { Say("항목 이름을 1~48자로 입력하세요.", true); name.Focus(); return; }
            var address = target.Text.Trim();
            SetBusy(true);
            try
            {
                var next = original;
                if (address != original.Target)
                    next = await Task.Run(() => QuickLauncherStore.FromEntry(new GeuttunDeckDropData.Entry(false, address)));
                if (!Valid(at) || !ReferenceEquals(input, target)) return;
                state = store.EditItem(at.Revision, group.Id, index, next with { Title = title });
                CloseForm();
                RenderGroups();
                Say("항목을 변경했습니다.");
                FocusGroup(group.Id);
            }
            catch (Exception error) when (Expected(error)) { Report(at, error); }
            finally { if (at.Lifetime == lifetime) SetBusy(false); }
        }
        AddTo(actions, Command("저장", "QuickLauncherSubmit", "항목 편집 저장", () => _ = Submit(), true));
        AddCancel(actions);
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
            waiting.Text = "한 그룹으로 열 항목을 선택하세요.";
            var list = new StackPanel();
            var choices = new List<(LauncherItem Item, CheckBox Pick)>();
            var viewer = new ScrollViewer { Content = list, MaxHeight = 205, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            viewer.SetResourceReference(StyleProperty, "HabitScrollViewer");
            form.Children.Add(viewer);
            Button? submit = null;
            submit = Command("선택 항목 등록", "QuickLauncherImportSubmit", "선택한 열린 항목으로 그룹 만들기", () => _ = Confirm(), true);
            submit.IsEnabled = false;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                var pick = Identify(new CheckBox { Content = candidate.Title, ToolTip = candidate.Target, Margin = new Thickness(4, 3, 4, 3) },
                    "QuickLauncherWindowCandidate-" + i, candidate.Title);
                pick.SetResourceReference(StyleProperty, "HabitOption");
                pick.Checked += Changed; pick.Unchecked += Changed;
                choices.Add((candidate, pick));
                list.Children.Add(pick);
            }
            void Changed(object sender, RoutedEventArgs e)
            {
                var n = choices.Count(pair => pair.Pick.IsChecked == true);
                submit.IsEnabled = n is > 0 and <= QuickLauncherStore.MaxItems;
                if (n > QuickLauncherStore.MaxItems) Say($"한 그룹에는 {QuickLauncherStore.MaxItems}개까지 담을 수 있습니다.", true);
            }
            actions.Children.Clear();
            AddTo(actions, submit);
            AddCancel(actions);
            form.Children.Add(actions);
            async Task Confirm()
            {
                if (busy || !Here() || submit?.IsEnabled != true) return;
                var selected = choices.Where(pair => pair.Pick.IsChecked == true).Select(pair => pair.Item).ToArray();
                if (selected.Length is 0 or > QuickLauncherStore.MaxItems) return;
                submit.IsEnabled = false;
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
                    Save(at, () => store.Add(at.Revision, null, null, selected), "선택한 열린 항목으로 그룹을 만들었습니다.");
                }
                catch (OperationCanceledException) { }
                catch (Exception error) when (Expected(error)) { if (Here()) Report(at, error); }
                finally
                {
                    if (Here())
                    {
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
