using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;
using ActionId = ProPig.Habits.GeuttunDeckCatalogDrag.ActionId;
using Ole = System.Runtime.InteropServices.ComTypes;

internal static class GeuttunDeckCatalogDragChecks
{
    private static readonly ActionId Launcher = new("widget", "quick-launcher");
    private static readonly ConstructorInfo DragArgs = typeof(DragEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
        [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)], null)!;

    internal static bool TryRun(string[] args)
    {
        if (args is not ["--xl-catalog-drag" or "--xl-catalog-drag-child"]) return false;
        try
        {
            if (args[0] == "--xl-catalog-drag") DesktopLayerChecks.RunOnFixtureDesktop("--xl-catalog-drag-child");
            else DesktopLayerChecks.RunSta(Run);
        }
        catch (Exception error)
        {
            // A Windows crash dialog would wait on the private desktop and keep the test binaries locked.
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The catalog drop check requires a private desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var origin = new Point(0, 0);
        var horizontal = SystemParameters.MinimumHorizontalDragDistance;
        var vertical = SystemParameters.MinimumVerticalDragDistance;
        Check(!GeuttunDeckCatalogDrag.PastThreshold(origin, new(horizontal / 2, vertical / 2)) &&
            GeuttunDeckCatalogDrag.PastThreshold(origin, new(-horizontal, 0)) &&
            GeuttunDeckCatalogDrag.PastThreshold(origin, new(0, vertical)), "Only movement reaching either system drag threshold starts a drag.");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-catalog-drag-");
        var executions = 0;
        var current = true;
        var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL)
        {
            SendHotkey = (_, _) => { executions++; return "✓"; },
            OpenSavedLayouts = () => executions++
        };
        var profile = store.ActiveProfile(store.Read());
        var otherProfile = store.ActiveProfile(store.AddProfile("다른 프로필"));
        store.SelectProfile(profile);
        var page = store.AddPage("동작 배치").ActivePageId;
        var other = store.AddPage("다른 페이지").ActivePageId;
        var removed = store.AddPage("삭제할 대상").ActivePageId;
        store.SelectPage(page);
        var original = new GeuttunDeckKey("내 연속 동작", "sequence", "", "#40586A", "globe",
            Hold: new("audio", "speaker"), Double: new("audio", "mic"),
            Steps: new([new("widget", "quick-launcher"), new("next-page", "", 300)]));
        store.SetKey(page, 15, original);
        store.SetKey(page, 7, original);
        var outside = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL);

        var view = new GeuttunDeckView(store, () => current, _ => executions++, new GeuttunDeckLauncher(start: _ => executions++));
        var host = new Window { Width = 600, Height = 657, Content = view, ShowInTaskbar = false };
        var grid = (UniformGrid)view.FindName("Keys");
        var panel = (GroupBox)view.FindName("InspectorHost");
        var notice = (TextBlock)view.FindName("LayoutNoticeText");
        var feedback = (TextBlock)view.FindName("Feedback");
        var undo = (Button)view.FindName("UndoNotice");
        var launcherTitle = GeuttunDeckStore.WidgetTargets["quick-launcher"];
        var launcherHistory = $"‘{launcherTitle}’ 등록";
        Button Slot(int index) => (Button)grid.Children[index];
        GeuttunDeckKey? KeyAt(int index) => store.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(index);
        string? History() => store.HistoryLabel(store.Read());
        void Drop(ActionId id, int slot, string hint = "add", Action? beforeOleReturns = null)
        {
            var attempted = false;
            view.DragCatalogAction(id, data =>
            {
                attempted = true;
                var before = KeyAt(slot);
                var wire = new DataObject(new OleProvider((Ole.IDataObject)data));
                Check(data.GetFormats(false) is [GeuttunDeckCatalogDrag.Format] &&
                    wire.TryGetData<MemoryStream>(GeuttunDeckCatalogDrag.Format, false, out var payload) && payload != null &&
                    Encoding.UTF8.GetString(payload.ToArray()) == id.DataId, "OLE에 동작 ID만 전달합니다.");
                var target = Slot(slot);
                Check(RaiseDrag(target, wire, DragDrop.PreviewDragOverEvent, DragDropEffects.Copy) == DragDropEffects.Copy &&
                    GeuttunDeckView.GetDropHint(target) == hint &&
                    AutomationProperties.GetItemStatus(target) == (hint == "occupied" ? "놓으면 키 변경" : "여기에 놓아 등록"),
                    "놓기 전에 대상 키와 변경 동작을 표시합니다.");
                Check(RaiseDrag(target, wire, DragDrop.PreviewDropEvent, DragDropEffects.Copy) == DragDropEffects.Copy &&
                    GeuttunDeckView.GetDropHint(target) == null && AutomationProperties.GetItemStatus(target) is var status &&
                    (status == "" || status.StartsWith("선택됨", StringComparison.Ordinal)),
                    "놓은 뒤 드래그 표시를 지우고 선택 표시만 유지합니다.");
                Pump();
                Check(KeyAt(slot) == before, "OLE가 끝나기 전에 키를 바꾸지 않습니다.");
                beforeOleReturns?.Invoke();
                return DragDropEffects.Copy;
            });
            Check(attempted, "편집 모드에서 카탈로그의 드래그를 시작합니다.");
            Pump();
        }

        try
        {
            host.Show();
            host.Activate();
            Pump();
            var forged = GeuttunDeckCatalogDrag.CreateData(Launcher);
            view.DragCatalogAction(Launcher, _ => throw new InvalidOperationException("실행 모드에서는 카탈로그를 끌 수 없습니다."));
            Check(RaiseDrag(Slot(5), forged, DragDrop.PreviewDropEvent, DragDropEffects.Copy) == DragDropEffects.None && KeyAt(5) == null,
                "카탈로그가 열린 드래그 세션 없이 보낸 ID는 등록되지 않습니다.");
            view.OpenEditor();
            Pump();
            Check(RaiseDrag(Slot(5), forged, DragDrop.PreviewDropEvent, DragDropEffects.Copy) == DragDropEffects.None,
                "편집 모드에서도 드래그 세션이 있어야 적용합니다.");

            Press(Slot(5));
            Press(ById<Button>(panel, "XLBrowseActions"));
            Press(ById<Button>(panel, "XLActionResult-widget-quick-launcher"));
            var editorDefaults = KeyAt(5);
            Check(editorDefaults is { Action: "widget", Target: "quick-launcher" } && editorDefaults.Title == launcherTitle && executions == 0,
                "카탈로그 검색 결과 클릭은 실행 없이 선택한 키에 적용됩니다.");
            Press(ById<Button>(panel, "XLInspectorUndo"));
            var previousLabel = History();
            Drop(Launcher, 5);
            Check(KeyAt(5) == editorDefaults && History() == launcherHistory && undo.IsVisible, "빈 키에 등록하고 실행 취소를 표시합니다.");
            Press(undo);
            Check(KeyAt(5) == null && History() == previousLabel, "등록 알림에서 한 번에 복원합니다.");

            Drop(new("layouts"), 7, "occupied");
            Check(KeyAt(7) is { Action: "layouts", Hold: null, Double: null, Steps: null } &&
                History() == "‘저장한 위젯 배치 열기’ 등록" && notice.Text == "8번 키를 바꿨어요 ·",
                "대상이 없는 완성 동작은 사용 중인 키를 바로 교체합니다.");
            Press(undo);
            Check(KeyAt(7) == original && History() == previousLabel, "한 번의 실행 취소로 기존에 설정된 동작 전체를 복원합니다.");

            foreach (var action in new[] { "web", "app", "file", "folder", "reveal", "hotkey", "page" })
            {
                Drop(new(action), 8);
                Check(Choice(Named<ComboBox>(panel, "키 동작")) == action && GeuttunDeckView.GetInspectorSelected(Slot(8)) &&
                    KeyAt(8) is null or { Action: "none", Target: "" } &&
                    !Named<Button>(panel, "▶ 실행해 보기").IsEnabled && !host.OwnedWindows.OfType<Window>().Any(w => w.IsVisible),
                    $"대상이 필요한 {action} 항목은 오른쪽 패널에서 고른 동작을 보여 주고, 파일에는 '동작 없음'으로 둡니다.");
                Press(undo);
                Check(KeyAt(8) == null, "대상 미지정 키도 실행 취소할 수 있습니다.");
            }
            Press(Slot(9));
            var web = ById<Button>(panel, "XLActionResult-web-action");
            Check(web.Focus() && GeuttunDeckInspectorChecks.SendKey(web, Key.Enter, ModifierKeys.Control), "Ctrl+Enter로 동작을 적용합니다.");
            Pump();
            Check(KeyAt(9) is { Action: "none", Target: "" } && Choice(Named<ComboBox>(panel, "키 동작")) == "web",
                "Ctrl+Enter가 선택한 키에 동작을 적용합니다(주소 전에는 파일에 '동작 없음').");

            Press(Slot(10));
            var search = Named<TextBox>(panel, "동작 또는 대상 검색");
            search.Text = "다른 페이지";
            Pump();
            var pageAction = ById<Button>(panel, "XLActionResult-page-" + other);
            Check(pageAction.Focus() && GeuttunDeckInspectorChecks.SendKey(pageAction, Key.Enter, ModifierKeys.Control),
                "대상 페이지를 Ctrl+Enter로 적용합니다.");
            Pump();
            Check(KeyAt(10) is { Action: "page", Target: var destination } && destination == other && store.Read().ActivePageId == page,
                "페이지 키를 등록할 때 현재 페이지는 유지합니다.");
            Drop(new("hotkey", "Ctrl+C"), 11);
            Check(KeyAt(11) is { Action: "hotkey", Target: "Ctrl+C" }, "대상이 지정된 단축키는 조합을 그대로 등록합니다.");

            Press(Slot(9));
            search = Named<TextBox>(panel, "동작 또는 대상 검색");
            search.Text = "삭제할 대상";
            Pump();
            var missingResultId = "XLActionResult-page-" + removed;
            Check(ById<Button>(panel, missingResultId).IsVisible, "삭제 전 페이지는 검색 결과에 표시됩니다.");
            byte[]? afterDeletion = null;
            Drop(new("page", removed), 9, "occupied", beforeOleReturns: () =>
            {
                outside.RemovePage(removed);
                afterDeletion = File.ReadAllBytes(store.FilePath);
            });
            Check(feedback.Text == "이 동작의 대상이 없습니다. 목록을 새로 고쳤습니다." &&
                afterDeletion != null && File.ReadAllBytes(store.FilePath).SequenceEqual(afterDeletion) &&
                KeyAt(9)?.Action == "none" && Visuals<Button>(panel).All(button => AutomationProperties.GetAutomationId(button) != missingResultId),
                "삭제된 대상은 목록에서 제거하고 놓으려던 키는 그대로 둡니다.");

            Drop(Launcher, 12, beforeOleReturns: () => outside.SelectPage(other));
            Check(KeyAt(12) == null && store.Read().Pages.Single(p => p.Id == other).Keys.Count == 0, "외부 페이지 전환 뒤 들어온 드롭은 적용하지 않습니다.");
            outside.SelectPage(page);
            view.ReloadProfiles();
            Pump();
            Drop(Launcher, 13, beforeOleReturns: () => outside.SelectProfile(otherProfile));
            Check(store.ActiveProfile(store.Read()) == otherProfile && store.Read().Pages.All(p => p.Keys.Count == 0),
                "이전 프로필에서 가져온 드롭은 새 프로필에 쓰지 않습니다.");
            outside.SelectProfile(profile);
            view.ReloadProfiles();
            Pump();
            Check(KeyAt(13) == null, "프로필이 바뀌면 옛 프로필에도 적용하지 않습니다.");
            Drop(Launcher, 14, beforeOleReturns: () => current = false);
            Check(KeyAt(14) == null, "세션이 바뀌면 진행 중이던 드롭을 적용하지 않습니다.");
            current = true;

            host.Width = 500;
            Pump();
            Drop(new("sequence"), 15, "occupied");
            Check(KeyAt(15) is { Action: "none", Hold: null, Double: null, Steps: null } && Choice(Named<ComboBox>(panel, "키 동작")) == "sequence" &&
                Named<ListBox>(panel, "연속 동작 실행 순서").Items.Count == 1 &&
                GeuttunDeckView.GetInspectorSelected(Slot(15)) && !host.OwnedWindows.OfType<Window>().Any(w => w.IsVisible),
                "좁은 창에서 사용 중인 키에 연속 동작을 놓으면 오른쪽 패널에서 미지정 단계로 시작합니다.");
            Press(undo);
            Check(KeyAt(15) == original && executions == 0, "이미 등록된 누르는 방법과 단계를 복원하며 어느 동작도 실행하지 않습니다.");
            Console.WriteLine("PASS XL 카탈로그 드래그와 Ctrl+Enter, 즉시 교체와 실행 취소, 대상 미지정 입력 및 세션 보호");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }

    internal static DragDropEffects RaiseDrag(Button target, IDataObject data, RoutedEvent route, DragDropEffects allowed)
    {
        var args = (DragEventArgs)DragArgs.Invoke([data, DragDropKeyStates.LeftMouseButton, allowed, target, new Point(4, 4)]);
        args.RoutedEvent = route;
        target.RaiseEvent(args);
        Check(args.Handled, "The key handled the routed drag event.");
        return args.Effects;
    }

    private static string Choice(ComboBox combo) => (string)((ComboBoxItem)combo.SelectedItem).Tag;
    private static T Named<T>(DependencyObject root, string name) where T : DependencyObject =>
        Visuals<T>(root).Single(element => AutomationProperties.GetName(element) == name);
    private static T ById<T>(DependencyObject root, string id) where T : DependencyObject =>
        Visuals<T>(root).Single(element => AutomationProperties.GetAutomationId(element) == id);
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T element) yield return element;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void Press(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // Wrap the provider to force WPF through the COM/HGLOBAL path used by OLE.
    private sealed class OleProvider(Ole.IDataObject inner) : Ole.IDataObject
    {
        public void GetData(ref Ole.FORMATETC format, out Ole.STGMEDIUM medium) => inner.GetData(ref format, out medium);
        public void GetDataHere(ref Ole.FORMATETC format, ref Ole.STGMEDIUM medium) => inner.GetDataHere(ref format, ref medium);
        public int QueryGetData(ref Ole.FORMATETC format) => inner.QueryGetData(ref format);
        public int GetCanonicalFormatEtc(ref Ole.FORMATETC input, out Ole.FORMATETC output) => inner.GetCanonicalFormatEtc(ref input, out output);
        public void SetData(ref Ole.FORMATETC format, ref Ole.STGMEDIUM medium, bool release) => throw new NotSupportedException();
        public Ole.IEnumFORMATETC EnumFormatEtc(Ole.DATADIR direction) => inner.EnumFormatEtc(direction);
        public int DAdvise(ref Ole.FORMATETC format, Ole.ADVF flags, Ole.IAdviseSink sink, out int connection) => inner.DAdvise(ref format, flags, sink, out connection);
        public void DUnadvise(int connection) => inner.DUnadvise(connection);
        public int EnumDAdvise(out Ole.IEnumSTATDATA? data) => inner.EnumDAdvise(out data);
    }

}
