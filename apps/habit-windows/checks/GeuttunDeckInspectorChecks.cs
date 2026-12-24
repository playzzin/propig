using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckInspectorChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-inspector"])
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-inspector-child");
        else if (args is ["--xl-inspector-child"])
            DesktopLayerChecks.RunSta(Run);
        else return false;
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "격리된 Windows 데스크톱에서 검사합니다.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-inspector-");
        var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL);
        var page = store.AddPage("작업 배치").ActivePageId;
        var original = new GeuttunDeckKey("기존 메모", "widget", "quick-launcher", "#40586A", "note", Hold: new("folder", root.FullName))
            { Look = new DeckLook(2, 3, 1, 14) };
        var noAction = new GeuttunDeckKey("라벨", "none", "", "#42566A", "star");
        store.SetKey(page, 7, original);
        store.SetKey(page, 10, noAction);
        var before = File.ReadAllBytes(store.FilePath);
        var runs = new List<string>();
        var view = new GeuttunDeckView(store, () => true, runs.Add);
        var work = SystemParameters.WorkArea;
        var width = Math.Min(560, work.Width * .65);
        var host = new Window
        {
            Title = "XL 패널 검사", Content = view, Width = width, Height = 460, ShowInTaskbar = false,
            Left = work.Right - width - 12, Top = work.Top + 24, WindowStartupLocation = WindowStartupLocation.Manual
        };
        var panel = (GroupBox)view.FindName("InspectorHost");
        var edit = (Button)view.FindName("Edit");
        var grid = (UniformGrid)view.FindName("Keys");
        var viewport = (ScrollViewer)view.FindName("KeyViewport");
        var chip = (TextBlock)view.FindName("InspectorChip");
        var notice = (DockPanel)view.FindName("LayoutNotice");
        var noticeText = (TextBlock)view.FindName("LayoutNoticeText");
        var undoNotice = (Button)view.FindName("UndoNotice");
        var undo = (Button)view.FindName("InspectorUndo");
        var feedback = (TextBlock)view.FindName("Feedback");
        Button Slot(int index) => (Button)grid.Children[index];
        Button Command(string name) => Named<Button>(panel, name);
        TextBox Title() => Named<TextBox>(panel, "키 이름");
        Expander Advanced() => ById<Expander>(panel, "XLAdvancedOptions");
        GeuttunDeckKey? SavedKey(int index) => store.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(index);
        void CheckPanel(int index)
        {
            Check(view.IsEditing && panel.IsVisible && GeuttunDeckView.GetInspectorSelected(Slot(index)) &&
                !host.OwnedWindows.OfType<Window>().Any(w => w.IsVisible) &&
                app.Windows.OfType<Window>().Count(w => w.IsVisible) == 1,
                $"선택한 키를 기존 창의 패널에서 편집합니다. index={index} editing={view.IsEditing} panel={panel.IsVisible} " +
                $"selected={GeuttunDeckView.GetInspectorSelected(Slot(index))} label={chip.Text} modifiers={Keyboard.Modifiers} " +
                $"visible={app.Windows.OfType<Window>().Count(w => w.IsVisible)}");
            Check(chip.IsVisible && chip.Text == $"{index + 1}번 키", "편집 패널 상단에서 선택한 키 번호를 확인합니다.");
            var gridRight = viewport.TransformToAncestor(view).Transform(new Point(viewport.ActualWidth, 0)).X;
            var panelLeft = panel.TransformToAncestor(view).Transform(new Point(0, 0)).X;
            Check(viewport.ActualWidth > 0 && grid.ActualWidth >= grid.Columns * 36 - 1 && gridRight <= panelLeft,
                "키의 너비를 확보하고 격자 표시 영역이 편집 패널과 겹치지 않습니다.");
        }

        try
        {
            host.Show();
            host.Activate();
            Pump();
            var bounds = host.RestoreBounds;
            Check(bounds.Width < 900 && !panel.IsVisible && before.SequenceEqual(File.ReadAllBytes(store.FilePath)),
                "기존 배치를 열어도 저장 파일이 바뀌지 않습니다.");
            Press(Slot(8));
            Check(view.QuickAdd?.IsOpen == true && host.RestoreBounds == bounds && SavedKey(8) == null,
                "빈칸을 누르면 기존 크기에서 바로 추가 메뉴를 엽니다.");
            Press(ById<Button>(view.QuickAdd!.Child, "DeckQuickEditor"));
            CheckPanel(8);
            Check(host.ActualWidth > bounds.Width && host.Left < bounds.Left && host.Left + host.ActualWidth <= work.Right + 1 &&
                view.InspectorHome?.Bounds == bounds && SavedKey(8) == null,
                "좁은 창에서 더 많은 기능을 선택하면 편집 공간을 확보합니다.");
            Check(!Visuals<Button>(panel).Any(b => AutomationProperties.GetName(b) is "저장" or "저장 후 다음 키" or "되돌리기"),
                "편집 패널은 자동 저장으로 동작합니다.");
            Press(edit);
            Check(!view.IsEditing && !panel.IsVisible && host.RestoreBounds == bounds && view.InspectorHome == null && host.Title == "XL 패널 검사",
                "편집 완료 후 창의 크기, 위치와 제목이 복원됩니다.");

            Press(Slot(10));
            CheckPanel(10);
            Check(Title().Text == noAction.Title && !Command("▶ 실행해 보기").IsEnabled &&
                AutomationProperties.GetName(Slot(10)).Contains("동작 없음"), "동작 없는 키도 오른쪽 편집 패널로 열립니다.");
            Press(edit);
            Check(Slot(7).Focus() && SendKey(Slot(7), Key.F2), "실행 모드에서 F2를 처리합니다.");
            Pump();
            CheckPanel(7);
            Check(Title().IsKeyboardFocused && Title().Text == original.Title && SavedKey(7) == original &&
                !Advanced().IsExpanded && AutomationProperties.GetHelpText(Advanced()) == "길게: 폴더 열기 · 두 번: 동작 없음" &&
                Visuals<TextBlock>(Advanced()).Any(t => t.IsVisible && t.Text == "길게: 폴더 열기 · 두 번: 동작 없음"),
                "F2는 이름에 초점을 맞추며 고급 옵션은 설정 요약과 함께 접혀 있습니다.");
            GeuttunDeckEditorFlowChecks.Capture(view, "xl-edit-target.png");

            var title = Title();
            title.Text = "집";
            title.Text = "집중";
            Check(SavedKey(7) == original, "텍스트 입력마다 파일을 쓰지 않습니다.");
            Until(() => SavedKey(7)?.Title == "집중", "400ms 입력 지연 후 저장합니다.");
            Check(SavedKey(7)?.Look == original.Look, "F2로 이름을 바꿔도 버튼 꾸미기를 유지합니다.");
            title.Text = "집중 메모";
            Until(() => SavedKey(7)?.Title == "집중 메모", "같은 칸에서 다시 멈추면 최신 이름을 저장합니다.");
            Check(SavedKey(7) == original with { Title = "집중 메모" } && SendKey(title, Key.Z, ModifierKeys.Control),
                "이름 입력란에서 배치 실행 취소를 처리합니다.");
            Pump();
            Check(SavedKey(7) == original && Title().Text == original.Title,
                "입력 중간에 여러 번 저장되어도 이름 편집 전체를 Ctrl+Z 한 번으로 되돌립니다.");
            Press((Button)view.FindName("InspectorRedo"));
            Check(SavedKey(7)?.Title == "집중 메모", "다시 실행하면 같은 편집 묶음의 마지막 값이 복원됩니다.");
            Press(undo);

            Check(Title().Focus(), "이름 칸에 초점을 맞춥니다.");
            Title().Text = "포커스 저장";
            Check(Slot(7).Focus() && SavedKey(7)?.Title == "포커스 저장", "포커스가 나가면 400ms를 기다리지 않고 저장합니다.");
            Press(undo);
            var focusedTitle = Title();
            Check(focusedTitle.Focus(), "이름 칸에서 키 비우기 단축키가 적용되지 않는지 검사합니다.");
            focusedTitle.Select(focusedTitle.Text.Length, 0);
            _ = SendKey(focusedTitle, Key.Delete);
            Check(SavedKey(7) == original, "텍스트 입력에 초점이 있으면 Delete로 슬롯을 비우지 않습니다.");

            Press(Command("▶ 실행해 보기"));
            CheckPanel(7);
            Check(runs.SequenceEqual(["quick-launcher"]) && SavedKey(7) != null, "시험 실행은 기본 동작을 한 번 실행하고 편집 모드를 유지합니다.");
            using (BackupHistoryChecks.Block(store.FilePath))
            {
                Check(Slot(7).Focus() && SendKey(Slot(7), Key.Delete), "직전 백업을 만들 수 없을 때도 Delete를 받습니다.");
                Pump();
                Check(SavedKey(7) == original && !notice.IsVisible && feedback.Text.Contains("삭제 직전 백업을 만들지 못해"),
                    "직전 백업을 만들지 못하면 키를 지우지 않고 이유를 계속 표시합니다. 표시=" + feedback.Text);
                GeuttunDeckEditorFlowChecks.Capture(view, "xl-clear-blocked.png");
            }
            Check(Slot(7).Focus() && SendKey(Slot(7), Key.Delete) && SavedKey(7) == null &&
                notice.IsVisible && noticeText.Text == "비웠어요 ·" && Equals(undoNotice.Content, "실행 취소"),
                "선택한 키 하나도 Delete로 바로 비우고 실행 취소를 표시합니다.");
            Check(SendKey(Slot(7), Key.Z, ModifierKeys.Control) && SavedKey(7) == original, "Ctrl+Z 한 번으로 비운 키를 복원합니다.");
            Press((Button)view.FindName("InspectorClear"));
            Check(SavedKey(7) == null && notice.IsVisible, "패널의 키 비우기도 즉시 적용합니다.");
            Press(undoNotice);
            Check(SavedKey(7) == original && !notice.IsVisible, "알림의 실행 취소가 해당 변경을 되돌립니다.");
            Press(MenuAction(Slot(7), "비우기 (Delete)"));
            Check(SavedKey(7) == null && notice.IsVisible, "우클릭 비우기도 같은 알림을 사용합니다.");
            Press(undo);
            Check(SavedKey(7) == original, "우클릭으로 비운 키도 실행 취소됩니다.");

            Advanced().IsExpanded = true;
            Press(Command("다음 키 ›"));
            CheckPanel(8);
            Check(Advanced().IsExpanded, "키를 이동해도 고급 옵션 펼침 상태를 기억합니다.");
            var actions = Named<ComboBox>(panel, "키 동작");
            Choose(actions, "web");
            Pump();
            Check(SavedKey(8) is { Action: "none", Target: "" } && Equals((actions.SelectedItem as ComboBoxItem)?.Tag, "web") &&
                !Command("▶ 실행해 보기").IsEnabled &&
                Equals(Command("▶ 실행해 보기").ToolTip, "주소를 입력하면 실행할 수 있어요.") &&
                Visuals<TextBlock>(panel).Any(t => t.IsVisible && t.Text == "주소를 입력하면 실행할 수 있어요."),
                "웹 주소가 없으면 패널은 웹 열기와 입력 안내를 유지하고, 파일에는 이전 버전도 여는 '동작 없음'으로 저장합니다.");
            var address = Named<TextBox>(panel, "동작 대상");
            address.Text = "https://example.test/loaded";
            Press(Command("이전 키 ‹"));
            CheckPanel(7);
            Check(SavedKey(8) is { Action: "web", Icon: "globe", Target: "https://example.test/loaded" } &&
                !Visuals<TextBlock>(Slot(8)).Any(t => AutomationProperties.GetAutomationId(t) == "XLKeyNeedsTarget"),
                "다른 키로 이동하기 전에 주소를 저장하고 느낌표를 지웁니다.");
            Press(Command("다음 키 ›"));
            Named<TextBox>(panel, "동작 대상").Text = "";
            Press(Command("이전 키 ‹"));
            Check(SavedKey(8) is { Action: "web", Target: "https://example.test/loaded" },
                "대상 입력을 취소했을 때 마지막으로 저장된 웹 주소를 보존합니다.");
            Press(edit);

            host.MaxWidth = 310;
            host.Width = 310;
            host.Height = 315;
            Pump();
            Press(MenuAction(Slot(31), "32번 키 편집…"));
            CheckPanel(31);
            var keyCenter = Slot(31).TranslatePoint(new Point(Slot(31).ActualWidth / 2, Slot(31).ActualHeight / 2), viewport);
            Check(viewport.ScrollableWidth > 0 && keyCenter.X > 0 && keyCenter.X < viewport.ActualWidth,
                "좁은 창에서는 선택한 마지막 키까지 자동으로 가로 스크롤합니다.");
            Check(!Command("다음 키 ›").IsEnabled && Command("이전 키 ‹").IsEnabled && Advanced().IsExpanded,
                "창을 더 넓힐 수 없어도 오른쪽 패널과 이동 버튼을 유지합니다.");
            for (int i = 0; i < 3; i++) Press(Command("이전 키 ‹"));
            CheckPanel(28);
            var movedCenter = Slot(28).TranslatePoint(new Point(Slot(28).ActualWidth / 2, 0), viewport);
            Check(movedCenter.X > 0 && movedCenter.X < viewport.ActualWidth, "패널에서 키를 바꿀 때도 격자가 따라옵니다.");
            for (int i = 0; i < 3; i++) Press(Command("다음 키 ›"));
            var search = Named<TextBox>(panel, "동작 또는 대상 검색");
            search.Focus();
            Check(SendKey(search, Key.Escape, imeProcessed: true) && search.IsKeyboardFocused,
                "IME 조합 중 Esc는 입력란을 유지합니다.");
            Check(SendKey(search, Key.Escape) && Slot(31).IsKeyboardFocused && view.IsEditing,
                "패널에서 Esc를 누르면 키 격자로 초점을 돌립니다.");
            Check(SendKey(Slot(31), Key.Escape) && !view.IsEditing, "격자에서 Esc를 누르면 편집을 끝냅니다.");
            Press(MenuAction(Slot(8), "비우기 (Delete)"));
            Check(SavedKey(8) == null && notice.IsVisible, "실행 모드에서도 우클릭으로 키를 비울 수 있습니다.");
            Check(!((DockPanel)view.FindName("Footer")).IsVisible, "실행 취소가 보이는 동안 기본 안내를 중복 표시하지 않습니다.");
            GeuttunDeckEditorFlowChecks.Capture(view, "xl-cleared.png");
            Until(() => !notice.IsVisible, "약 5초 뒤 알림이 사라집니다.", seconds: 8);
            Check(Slot(8).Focus() && SendKey(Slot(8), Key.Z, ModifierKeys.Control) && SavedKey(8)?.Action == "web",
                "알림이 사라진 뒤에도 변경은 실행 취소 기록에 남습니다.");

            const string pending = "자리를 바꿀 키를 선택";
            Press(MenuAction(Slot(7), "자리 바꾸기"));
            CheckPanel(7);
            Check(feedback.Text.Contains(pending), "이동할 원본을 선택하고 대상 선택을 안내합니다.");
            Press(MenuAction(Slot(8), "비우기 (Delete)"));
            Check(SavedKey(8) == null && SavedKey(7) == original && !feedback.Text.Contains(pending),
                "자리 바꾸기 대기 중 우클릭 비우기는 우클릭한 키만 비우고 대기를 끝냅니다.");
            Press(Slot(10));
            CheckPanel(10);
            Check(SavedKey(10) == noAction && SavedKey(7) == original, "다음 클릭에 이전 자리 바꾸기를 실행하지 않습니다.");
            Press(undoNotice);
            Check(SavedKey(8)?.Action == "web", "대기 중 비우기도 한 번에 복원합니다.");
            Press(MenuAction(Slot(7), "자리 바꾸기"));
            Press(Slot(9));
            CheckPanel(9);
            Check(((ScrollViewer)view.FindName("InspectorViewport")).VerticalOffset == 0,
                "새 키로 옮긴 뒤 이전 편집 위치 대신 미리보기부터 보여 줍니다.");
            var clear = (Button)view.FindName("InspectorClear");
            var transfer = (Button)view.FindName("InspectorTransfer");
            Check(transfer.IsVisible && transfer.ContentTemplate != null &&
                AutomationProperties.GetName(transfer).Contains("10번 키") &&
                Math.Abs(transfer.TranslatePoint(new Point(), panel).Y - undo.TranslatePoint(new Point(), panel).Y) <= 1,
                "좁은 패널의 복사 아이콘은 옮긴 키를 가리키며 실행 취소와 같은 줄에 있어야 합니다.");
            Check(Math.Abs(clear.TranslatePoint(new Point(), panel).Y - undo.TranslatePoint(new Point(), panel).Y) <= 1 &&
                chip.ActualWidth >= 35, "좁은 패널에서도 키 번호와 비우기, 실행 취소가 한 줄에 들어갑니다.");
            Check(AutomationProperties.GetHelpText((Button)view.FindName("InspectorClear")).Contains("10번 키"),
                "이동 직후 비우기 대상도 새 위치를 따라갑니다.");
            GeuttunDeckEditorFlowChecks.Capture(view, "xl-selected-narrow.png");
            Check(Slot(9).IsKeyboardFocused && !feedback.Text.Contains(pending) && SavedKey(7) == null && SavedKey(9) == original,
                "이동한 키에 선택과 초점이 따라가고 이전 안내가 남지 않습니다.");
            Check(SendKey(Slot(9), Key.Delete) && SavedKey(9) == null && SavedKey(8)?.Action == "web",
                "이동 직후 Delete는 도착한 키만 비웁니다.");
            Press(undoNotice);
            Check(SavedKey(9) == original && SavedKey(7) == null, "비우기만 취소하면 도착한 키가 복원됩니다.");
            Check(Slot(7).Focus() && SendKey(Slot(7), Key.Delete) && SavedKey(9) == original,
                "빈 키에서 Delete를 눌러도 이전에 선택한 키를 비우지 않습니다.");
            var stale = MenuAction(Slot(9), "비우기 (Delete)");
            Press(undo);
            Press(stale);
            Check(SavedKey(7) == original && SavedKey(9) == null && feedback.Text.Contains("다시 선택"),
                "배치가 바뀐 뒤 이전 메뉴에서 온 요청은 무시하고 다시 선택하도록 안내합니다.");
            var menu = Slot(8).ContextMenu!;
            menu.PlacementTarget = Slot(8);
            menu.IsOpen = true;
            Pump();
            Check(SendKey(menu, Key.Delete) && !menu.IsOpen && SavedKey(8) == null && SavedKey(7) == original,
                "우클릭 메뉴를 열어 둔 채 Delete를 누르면 메뉴를 연 키만 비웁니다.");
            Press(MenuAction(Slot(7), "자리 바꾸기"));
            Check(feedback.IsVisible && feedback.Text.Contains(pending), "비우기 알림이 다음 이동 안내를 가리지 않습니다.");
            Console.WriteLine("PASS XL 자리 바꾸기 대기 취소, 도착 키 선택과 비우기, 복원, 빈 키와 오래된 메뉴 보호");
            Console.WriteLine("PASS XL 오른쪽 패널, 창 복원, 입력 묶음 자동 저장, 실행 취소, 시험 실행, 비우기, 고급 옵션 및 미지정 대상");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }

    internal static bool WithModifiers(ModifierKeys modifiers, Func<bool> action)
    {
        var original = new byte[256];
        Check(GetKeyboardState(original), "Read the private fixture thread's keyboard state.");
        var keys = (byte[])original.Clone();
        foreach (var code in new[] { 0x10, 0x11, 0x12, 0xa0, 0xa1, 0xa2, 0xa3, 0xa4, 0xa5, 0x5b, 0x5c }) keys[code] = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) keys[0x11] = keys[0xa2] = 128;
        if (modifiers.HasFlag(ModifierKeys.Shift)) keys[0x10] = keys[0xa0] = 128;
        try
        {
            Check(SetKeyboardState(keys) && Keyboard.Modifiers == modifiers, "Set modifiers on the fixture thread.");
            return action();
        }
        finally { Check(SetKeyboardState(original), "Restore the fixture thread's keyboard state."); }
    }

    internal static bool SendKey(UIElement source, Key key, ModifierKeys modifiers = ModifierKeys.None, bool imeProcessed = false) =>
        WithModifiers(modifiers, () =>
        {
            var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = source };
            if (imeProcessed)
                typeof(KeyEventArgs).GetMethod("MarkImeProcessed", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(input, null);
            source.RaiseEvent(input);
            if (!input.Handled)
            {
                input.RoutedEvent = Keyboard.KeyDownEvent;
                source.RaiseEvent(input);
            }
            return input.Handled;
        });

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] keys);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] keys);

    private static MenuItem MenuAction(Button button, string header)
    {
        if (button.ContextMenu is { } context)
        {
            context.PlacementTarget = button;
            context.IsOpen = true;
            Pump();
        }
        else Press(button);
        var menu = PresentationSource.CurrentSources.OfType<PresentationSource>()
            .Where(source => source.RootVisual != null)
            .SelectMany(source => Visuals<ContextMenu>(source.RootVisual))
            .Single(item => item.IsOpen && ReferenceEquals(item.PlacementTarget, button));
        var action = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));
        menu.IsOpen = false;
        return action;
    }

    private static void Choose(ComboBox box, string id) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, id));
    private static T Named<T>(DependencyObject root, string name) where T : DependencyObject =>
        Visuals<T>(root).Single(item => AutomationProperties.GetName(item) == name);
    private static T ById<T>(DependencyObject root, string id) where T : DependencyObject =>
        Visuals<T>(root).Single(item => AutomationProperties.GetAutomationId(item) == id);
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T element) yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void Press(Button button)
    {
        // The inspector scenario specifies plain clicks. Never inherit a modifier key
        // sampled when the worker thread entered its private desktop.
        WithModifiers(ModifierKeys.None, () =>
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            return true;
        });
        Pump();
    }

    private static void Press(MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        Pump();
    }

    private static void Until(Func<bool> ready, string message, int seconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            Pump();
            Thread.Sleep(10);
        }
        Check(ready(), message);
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
