using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckGroupChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is not ["--xl-key-groups" or "--xl-key-groups-child"]) return false;
        try
        {
            if (args[0] == "--xl-key-groups") DesktopLayerChecks.RunOnFixtureDesktop("--xl-key-groups-child");
            else DesktopLayerChecks.RunSta(Run);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "묶음 검사는 격리한 데스크톱에서 실행합니다.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        using var scratch = new Temp();
        try
        {
            CheckStorage(scratch.Path);
            CheckView(scratch.Path);
        }
        finally { app.Shutdown(); }
    }

    private static GeuttunDeckKey Audio(string title, string icon = "music") => new(title, "audio", "speaker", "#355267", icon);
    private static GeuttunDeckPage Group(GeuttunDeckState state) => state.Pages.Single(page => page.IsGroup);

    private static void CheckStorage(string path)
    {
        var store = new GeuttunDeckStore(path, "storage", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        const string home = "home";
        var state = store.SetKey(home, 16, Audio("스피커"));
        var profile = store.ActiveProfile(state);
        CheckFormat(2);
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgr24, null, new byte[6], 6)));
        encoder.Save(png);
        png.Position = 0;
        var background = new GeuttunDeckBackground(GeuttunDeckArtwork.ImportBackground(png), 0);
        store.SetPageBackground(home, null, background);
        CheckFormat(3);
        state = store.SetKey(home, 16, Audio("스피커") with { Hold = new("hotkey", "F5") });
        CheckFormat(4);
        void CheckFormat(int version)
        {
            var before = File.ReadAllBytes(store.FilePath);
            using var json = JsonDocument.Parse(before);
            Check(json.RootElement.GetProperty("Version").GetInt32() == version &&
                json.RootElement.GetProperty("Pages").EnumerateArray().All(page => !page.TryGetProperty("Group", out _)),
                $"묶음 필드가 없으면 배치 버전 {version}을 유지합니다.");
            store.CreateGroup(profile, home, new Dictionary<int, GeuttunDeckKey?> { [30] = null });
            Check(store.Read().Version == 5, "빈 묶음도 버전 5로 보호합니다.");
            store.SetKey(home, 30, null);
            Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), $"마지막 묶음을 지우면 버전 {version}의 기존 바이트와 일치합니다.");
        }

        var tools = store.AddPage("검사 링크 대상").ActivePageId;
        store.SelectPage(home);
        var link = new GeuttunDeckKey("도구로", "page", tools, "#355267", "arrow");
        store.SetKey(home, 17, link);
        var grouped = store.CreateGroup(profile, home, new Dictionary<int, GeuttunDeckKey?>
        {
            [16] = state.Pages.Single(page => page.Id == home).Keys[16], [17] = link
        });
        var group = Group(grouped);
        var owner = grouped.Pages.Single(p => p.Id == home).Keys[16];
        Check(grouped.Version == 5 && group.Keys.Count == 2 && !group.Keys.ContainsKey(0) && owner.Title == "스피커 외 1개",
            "숨은 페이지에 슬롯 2부터 키를 저장하고 이름을 자동으로 표시합니다.");
        var opened = store.OpenGroup(profile, home, 16, owner);
        Check(opened.ActivePageId == group.Id, "묶음 진입 위치를 기억합니다.");
        ExpectInvalid(() => store.CreateGroup(profile, group.Id, new Dictionary<int, GeuttunDeckKey?> { [1] = group.Keys[1] }));
        ExpectInvalid(() => store.SetKey(group.Id, 0, Audio("뒤로 덮기")));
        ExpectInvalid(() => store.SwapKeys(group.Id, 0, 1));
        var duplicate = store.DuplicateProfile(profile, "복제 묶음");
        VerifyRemap(duplicate);
        store.SelectProfile(profile);
        var exportPath = System.IO.Path.Combine(path, "fixture.geuttun-xl.json");
        GeuttunDeckTransfer.Write(exportPath, store, () => true);
        var portable = GeuttunDeckTransfer.Read(exportPath);
        VerifyRemap(store.AddImportedProfile(portable.Name + " 복사", portable.Pages, portable.ActivePageId));
        store.SelectProfile(profile);
        GeuttunDeckSnapshots.Forget(store.FilePath);
        store.LeaveGroup(profile, group.Id);
        var snapshot = store.ListSnapshots().First();
        VerifyRemap(store.RestoreSnapshot(snapshot));
        store.SelectProfile(profile);
        var pruned = store.RemovePage(tools);
        Check(Group(pruned).Keys[2] is { Action: "none", Target: "" }, "페이지 삭제가 묶음 안 링크까지 정리합니다.");
        store.RemovePage(home);
        Check(store.Read().Pages.All(page => !page.IsGroup), "부모 페이지 삭제와 함께 묶음을 정리합니다.");
        Console.WriteLine("PASS 그뚠뎃 키 묶음 저장, 버전 2·3·4 바이트 복원과 5, 깊이 및 뒤로 칸 제한, 복제·내보내기·가져오기·스냅샷과 페이지 정리");

        void VerifyRemap(GeuttunDeckState copy)
        {
            var child = Group(copy);
            var parent = copy.Pages.Single(p => p.Keys.Values.Any(k => k.Action == "group"));
            Check(child.Id != group.Id && child.Keys[2].Target == copy.Pages.Single(page => page.Name == "검사 링크 대상").Id &&
                parent.Keys[16].Target == child.Id && copy.ActivePageId == child.Id &&
                child.Keys[1] == group.Keys[1], "복사할 때 모든 링크와 활성 묶음을 새 ID로 유지합니다.");
        }
    }

    private static void CheckView(string path)
    {
        var clipboard = (IDataObject?)null;
        var executions = 0;
        var store = new GeuttunDeckStore(path, "view", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog) { ToggleAudio = (_, _) => { executions++; return "✓"; } };
        var page = store.AddPage("묶음 실험").ActivePageId;
        for (int i = 0; i < 5; i++) store.SetKey(page, i, Audio(i switch { 0 => "크롬", 1 => "편집기", _ => $"도구 {i}" }));
        var clock = new GeuttunDeckPressLogicChecks.ManualClock();
        var deck = new GeuttunDeckView(store, () => true, _ => executions++, readClipboard: () => clipboard,
            writeClipboard: data => clipboard = data) { KeyClock = clock };
        var host = new Window { Width = 880, Height = 560, Content = deck, ShowInTaskbar = false };
        var keys = (UniformGrid)deck.FindName("Keys");
        var panel = (GroupBox)deck.FindName("InspectorHost");
        var chips = (UniformGrid)deck.FindName("PageChips");
        var pages = (ComboBox)deck.FindName("Pages");
        var notice = (TextBlock)deck.FindName("LayoutNoticeText");
        var undo = (Button)deck.FindName("UndoNotice");
        var edit = (Button)deck.FindName("Edit");
        Button Slot(int index) => (Button)keys.Children[index];
        GeuttunDeckKey? At(int slot) => store.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(slot);
        bool InGroup() { var state = store.Read(); return state.Pages.Any(p => p.IsGroup && p.Id == state.ActivePageId); }
        T Named<T>(string name) where T : FrameworkElement => Visuals<T>(panel).Single(element => AutomationProperties.GetName(element) == name);
        Button SearchResult(string id) => Visuals<Button>(panel).Single(button => AutomationProperties.GetAutomationId(button) == id);
        UniformGrid Mosaic(int slot) => Visuals<UniformGrid>(Slot(slot)).Single(element => AutomationProperties.GetAutomationId(element) == "XLGroupPreview");
        DragDropEffects DragEvent(int slot, IDataObject data, RoutedEvent route) =>
            GeuttunDeckCatalogDragChecks.RaiseDrag(Slot(slot), data, route, DragDropEffects.Move);
        void Drag(int from, int to, int hover, string hint, int? inside = null)
        {
            deck.DragKey(from, data =>
            {
                Check(DragEvent(to, data, DragDrop.PreviewDragOverEvent) == DragDropEffects.Move, "끌어 놓을 수 있는 키입니다.");
                clock.Advance(hover);
                Pump();
                if (inside == null)
                {
                    Check(GeuttunDeckView.GetDropHint(Slot(to)) == hint, "머문 시간에 맞는 놓기 안내를 표시합니다.");
                    return DragEvent(to, data, DragDrop.PreviewDropEvent);
                }

                Check(InGroup() && DragEvent(0, data, DragDrop.PreviewDragOverEvent) == DragDropEffects.None, "머물러 열고 뒤로 키는 보호합니다.");
                Check(DragEvent(inside.Value, data, DragDrop.PreviewDragOverEvent) == DragDropEffects.Move, "열린 묶음 안에 놓을 수 있습니다.");
                return DragEvent(inside.Value, data, DragDrop.PreviewDropEvent);
            });
            Pump();
        }

        try
        {
            host.Show();
            host.Activate();
            Pump();
            deck.OpenEditor();
            Drag(0, 1, 599, "swap");
            Check(At(0)?.Title == "편집기" && At(1)?.Title == "크롬" && undo.IsVisible, "빠른 놓기는 자리를 바꿉니다.");
            Press(undo);
            Drag(1, 0, 600, "group");
            Check(At(0) is { Action: "group", Title: "크롬 외 1개" } && At(1) == null && Mosaic(0).Children.Count == 2,
                "0.6초 후 두 키를 묶고 아이콘을 두 칸에 그립니다.");
            Drag(2, 0, 600, "group", inside: 3);
            Check(InGroup() && Group(store.Read()).Keys[3].Title == "도구 2" && At(2) == null, "끌던 키를 묶음 안으로 옮깁니다.");
            Check(pages.Items.OfType<ComboBoxItem>().All(item => !Equals(item.Tag, Group(store.Read()).Id)) &&
                chips.Children.OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "GeuttunXLPage-" + Group(store.Read()).Id) &&
                AutomationProperties.GetName(Slot(0)).EndsWith("‹ 뒤로", StringComparison.Ordinal),
                "페이지 목록에는 묶음을 숨기고 첫 칸에 뒤로를 표시합니다.");
            Press(Slot(4));
            Check(Named<TextBox>("동작 또는 대상 검색").IsKeyboardFocused, "빈 묶음 칸을 누르면 바로 검색합니다.");
            Press(SearchResult("XLBrowseActions"));
            Press(SearchResult("XLActionResult-audio-speaker"));
            Check(Group(store.Read()).Keys[4].Action == "audio", "묶음 안의 빈 키를 같은 패널에서 편집합니다.");
            Press((Button)deck.FindName("GroupParent"));
            Check(!InGroup() && At(0)?.Title == "크롬 외 3개" && Mosaic(0).Children.Count == 4, "부모 이름으로 돌아오고 2×2 미리보기가 채워집니다.");
            Press(Slot(0));
            Named<TextBox>("키 이름").Text = "내 묶음";
            var symbols = Named<ComboBox>("기본 아이콘");
            symbols.SelectedItem = symbols.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, "star"));
            Check(deck.FlushInspectorEdit() && At(0) is { Title: "내 묶음", Icon: "star" } &&
                Group(store.Read()).Group is { CustomName: true, CustomIcon: true } &&
                Visuals<UniformGrid>(Slot(0)).All(element => AutomationProperties.GetAutomationId(element) != "XLGroupPreview"),
                "사용자가 고른 이름과 아이콘을 고정합니다.");
            Press(Named<Button>("키 폴더 열어 편집"));
            Press(Slot(5));
            Press(SearchResult("XLBrowseActions"));
            Press(SearchResult("XLActionResult-audio-mic"));
            Press((Button)deck.FindName("GroupExit"));
            Check(At(0) is { Title: "내 묶음", Icon: "star" }, "멤버 추가 뒤에도 사용자가 고른 모양을 유지합니다.");

            Press(Slot(0));
            var originalGroup = At(0);
            var actions = Named<ComboBox>("키 동작");
            actions.SelectedItem = actions.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, "web"));
            Pump();
            Check(deck.FlushInspectorEdit() && At(0) == originalGroup && Group(store.Read()).Keys.Count == 5,
                "주소를 작성하기 전에는 폴더와 자식 키를 그대로 보존합니다.");
            Press(Slot(5));
            Check(At(0) == originalGroup && Group(store.Read()).Keys.Count == 5, "작성 중인 링크를 떠나도 폴더와 하위 키는 남습니다.");
            Press(Slot(0));
            Slot(0).Focus();
            ApplicationCommands.Copy.Execute(null, Slot(0));
            var paste = deck.RegisterFrom(6, () => clipboard);
            Pump();
            paste.GetAwaiter().GetResult();
            Check(At(6) is { Action: "group" } copied && copied.Target != At(0)!.Target &&
                store.Read().Pages.Count(p => p.IsGroup) == 2, "클립보드로 묶음 내용까지 독립적으로 복제합니다.");
            Press(undo);
            Press(Slot(0));
            Slot(0).Focus();
            GeuttunDeckInspectorChecks.SendKey(Slot(0), Key.Delete);
            Check(At(0) == null && undo.IsVisible && notice.Text.Contains("키 폴더 안 키 5개", StringComparison.Ordinal),
                "묶음 키를 지우면서 내용과 실행 취소를 알립니다.");
            Check(GeuttunDeckInspectorChecks.SendKey(Slot(0), Key.Z, ModifierKeys.Control) && At(0)?.Title == "내 묶음",
                "Ctrl+Z 한 번으로 묶음이 돌아옵니다.");
            Press(Slot(3));
            Slot(3).Focus();
            Check(GeuttunDeckInspectorChecks.SendKey(Slot(3), Key.Right, ModifierKeys.Shift), "범위를 선택합니다.");
            Press((Button)deck.FindName("MultiGroup"));
            Check(At(3)?.Action == "group" && At(4) == null, "선택한 키를 한 번에 묶습니다.");
            Slot(3).Focus();
            GeuttunDeckInspectorChecks.SendKey(Slot(3), Key.Z, ModifierKeys.Control);
            Check(At(3)?.Title == "도구 3" && At(4)?.Title == "도구 4", "Ctrl+Z 한 번으로 선택 묶음 만들기를 되돌립니다.");

            Press(Slot(7));
            Check(Named<TextBox>("동작 또는 대상 검색").IsKeyboardFocused, "빈 키 +에서 바로 검색합니다.");
            Press(SearchResult("XLBrowseActions"));
            Press(SearchResult("XLActionResult-group-action"));
            Check(At(7) is { Action: "group", Title: "새 키 폴더" }, "카탈로그에서 새 빈 묶음을 만듭니다.");
            Press(undo);
            Slot(3).Focus();
            Check(GeuttunDeckInspectorChecks.SendKey(Slot(3), Key.Right) && Slot(4).IsKeyboardFocused &&
                GeuttunDeckInspectorChecks.SendKey(Slot(4), Key.Enter), "방향키와 Enter로 키를 골라 검색합니다.");
            Pump();
            Check(Named<TextBox>("동작 또는 대상 검색").IsKeyboardFocused, "Enter가 검색칸으로 이동합니다.");
            Slot(4).Focus();
            var text = new TextComposition(InputManager.Current, Slot(4), "페");
            Slot(4).RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, text) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
            Pump();
            Check(Named<TextBox>("동작 또는 대상 검색") is { IsKeyboardFocused: true, Text: "페" }, "입력 첫 글자로 찾기 시작합니다.");

            Press(edit);
            Press(Slot(0));
            Check(InGroup(), "실행 모드에서 묶음 키를 엽니다.");
            Press(Slot(1));
            Check(!InGroup() && executions == 1, "기본값은 실행 뒤 자동으로 닫습니다.");
            deck.OpenEditor();
            Press(Slot(0));
            Named<Expander>("고급").IsExpanded = true;
            Pump();
            var keep = Visuals<CheckBox>(panel).Single(box => Equals(box.Content, "실행 후 닫기"));
            keep.IsChecked = false;
            keep.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Press(edit);
            Check(deck.TurnPageRemotely("group/1") == "✓" && InGroup(), "장치 명령으로 첫 칸의 묶음을 엽니다.");
            Press(Slot(1));
            Check(InGroup() && executions == 2, "실행 후 닫기를 끄면 열어 둡니다.");
            Slot(1).Focus();
            Check(GeuttunDeckInspectorChecks.SendKey(Slot(1), Key.Escape) && !InGroup(), "Esc로 부모 페이지로 나갑니다.");
            Press(Slot(0));
            Press(Slot(0));
            Check(!InGroup(), "고정된 첫 칸을 눌러 돌아옵니다.");
            Check(deck.TurnPageRemotely("group/1") == "✓" && deck.TurnPageRemotely("group/1") == "✓" && !InGroup() &&
                deck.TurnPageRemotely("group/1") == "✓" && deck.TurnPageRemotely("group/back") == "✓" && !InGroup(),
                "장치에서도 첫 칸과 전용 뒤로 명령으로 돌아옵니다.");
            Check(PcWidgetWindows.ParseTarget(["propig-widgets:geuttun-xl/group/1"]) == "geuttun-xl/group/1" &&
                PcWidgetWindows.ParseTarget(["propig-widgets:geuttun-xl/group/back"]) == "geuttun-xl/group/back" &&
                PcWidgetWindows.ParseTarget(["propig-widgets:geuttun-xl/group/50"]) != null &&
                PcWidgetWindows.ParseTarget(["propig-widgets:geuttun-xl/group/51"]) == null, "장치 명령을 검증합니다.");
            Console.WriteLine("PASS 그뚠뎃 키 묶음 600ms 드래그·빠른 교환·들어가 놓기, 자동 이름과 미리보기, 선택·복사·삭제·실행 취소, 검색 초점 및 실행·장치 돌아오기");
        }
        finally { host.Close(); }
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    private static void Press(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Check(bool valid, string reason) { if (!valid) throw new InvalidOperationException(reason); }
    private static void ExpectInvalid(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("허용되지 않는 묶음 편집을 거부해야 합니다.");
    }

    private sealed class Temp : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("xl-group-");
        internal string Path => directory.FullName;
        public void Dispose() => directory.Delete(recursive: true);
    }
}
