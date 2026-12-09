using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;
using ActionId = ProPig.Habits.GeuttunDeckCatalogDrag.ActionId;
using ModalEditor = ProPig.Habits.GeuttunDeckCatalogDrag.ModalEditor;
using Ole = System.Runtime.InteropServices.ComTypes;

internal static class GeuttunDeckCatalogDragChecks
{
    private static readonly ActionId Clock = new("widget", "clock");
    private const int WindowPosChanging = 0x0046;
    private const uint HideWindow = 0x0080;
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
            Steps: new([new("widget", "clock"), new("widget", "memo-workspace", 300)]));
        store.SetKey(page, 15, original);
        store.SetKey(page, 7, original);
        var outside = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL);

        var choices = new Queue<GeuttunDeckEditor.DraftChoice>();
        var prompts = 0;
        var view = new GeuttunDeckView(store, () => current, _ => executions++, new GeuttunDeckLauncher(start: _ => executions++))
        {
            InspectorDraftPrompt = () =>
            {
                prompts++;
                Check(choices.Count > 0, "Unexpected inspector draft prompt.");
                return choices.Dequeue();
            }
        };
        var host = new Window { Width = 1019, Height = 657, Content = view, ShowInTaskbar = false };
        var grid = (UniformGrid)view.FindName("Keys");
        var panel = (GroupBox)view.FindName("InspectorHost");
        var replacement = (TextBlock)view.FindName("ReplacementText");
        var feedback = (TextBlock)view.FindName("Feedback");
        var clockTitle = GeuttunDeckStore.WidgetTargets["clock"];
        var clockHistory = $"‘{clockTitle}’ 등록";
        var confirmation = (Border)view.FindName("RegistrationPrompt");
        var replace = (Button)view.FindName("ReplaceKey");
        var keep = (Button)view.FindName("KeepKey");
        Button Slot(int index) => (Button)grid.Children[index];
        TextBox Title() => Named<TextBox>(panel, "키 이름");
        GeuttunDeckKey? KeyAt(int index) => store.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(index);
        string? History() => store.HistoryLabel(store.Read());
        void Drop(ActionId id, int slot, string hint = "add", Action? beforeOleReturns = null, ModalEditor? modal = null)
        {
            bool attempted = false;
            int before = prompts;
            view.DragCatalogAction(id, modal, data =>
            {
                attempted = true;
                var wire = new DataObject(new OleProvider((Ole.IDataObject)data));
                Check(data.GetFormats(false) is [GeuttunDeckCatalogDrag.Format] &&
                    wire.TryGetData<MemoryStream>(GeuttunDeckCatalogDrag.Format, false, out var payload) && payload != null &&
                    Encoding.UTF8.GetString(payload.ToArray()) == id.DataId, "Only the private action id travels through OLE.");
                var target = Slot(slot);
                Check(RaiseDrag(target, wire, DragDrop.PreviewDragOverEvent, DragDropEffects.Copy) == DragDropEffects.Copy &&
                    GeuttunDeckView.GetDropHint(target) == hint &&
                    AutomationProperties.GetItemStatus(target) == (hint == "occupied" ? "놓으면 교체 확인" : "여기에 놓아 등록"),
                    "The catalog exposes the exact drop hint and item status.");
                Check(RaiseDrag(target, wire, DragDrop.PreviewDropEvent, DragDropEffects.Copy) == DragDropEffects.Copy &&
                    GeuttunDeckView.GetDropHint(target) == null && AutomationProperties.GetItemStatus(target) is var status &&
                    (status == "" || status.StartsWith("선택됨", StringComparison.Ordinal)),
                    "A handled drop clears its hint and leaves only the key's selection status.");
                Pump();
                Check(prompts == before && !confirmation.IsVisible, "Drafts and replacement UI wait for OLE to return.");
                beforeOleReturns?.Invoke();
                return DragDropEffects.Copy;
            });
            Check(attempted, "The view started the catalog drag in edit mode.");
            if (modal == null) Pump();
        }

        try
        {
            host.Show();
            host.Activate();
            Pump();
            var forged = GeuttunDeckCatalogDrag.CreateData(Clock);
            view.DragCatalogAction(Clock, null, _ => throw new InvalidOperationException("Non-editing XL started a catalog drag."));
            Check(RaiseDrag(Slot(5), forged, DragDrop.PreviewDropEvent, DragDropEffects.Copy) == DragDropEffects.None && KeyAt(5) == null,
                "A closed catalog session cannot apply a private token outside edit mode.");
            view.OpenEditor();
            Pump();
            Check(RaiseDrag(Slot(5), forged, DragDrop.PreviewDropEvent, DragDropEffects.Copy) == DragDropEffects.None,
                "A token with no source drag is ignored even in edit mode.");

            Press(Slot(5));
            var clock = ById<Button>(panel, "XLActionResult-widget-clock");
            Press(clock);
            var editorDefaults = new GeuttunDeckKey(Title().Text, Choice(Named<ComboBox>(panel, "키 동작")),
                Choice(Named<ComboBox>(panel, "열 위젯")), Named<TextBox>(panel, "키 색상 코드").Text,
                Choice(Named<ComboBox>(panel, "기본 아이콘")));
            Check(editorDefaults is { Action: "widget", Target: "clock" } && editorDefaults.Title == clockTitle && KeyAt(5) == null,
                "Click still chooses the action and target in the editor without saving.");
            Press(Named<Button>(panel, "되돌리기"));
            var previousLabel = History();
            Drop(Clock, 5);
            Check(KeyAt(5) == editorDefaults && History() == clockHistory, "An empty key gets the editor defaults in one localized registration.");
            Press(ById<Button>(panel, "XLInspectorUndo"));
            Check(KeyAt(5) == null && History() == previousLabel, "One undo restores the empty key and the prior history head.");

            Drop(Clock, 7, "occupied");
            Check(confirmation.IsVisible && replacement.Text.Contains($"‘{original.Title}’") && replacement.Text.Contains($"‘{clockTitle}’") && KeyAt(7) == original,
                "The occupied confirmation displays both names and keeps the original until a choice.");
            Press(keep);
            Check(KeyAt(7) == original && !confirmation.IsVisible && History() == previousLabel, "Cancel leaves the key and history alone.");
            Drop(new("layouts"), 7, "occupied");
            Press(replace);
            Check(KeyAt(7) is { Action: "layouts", Hold: null, Double: null, Steps: null } &&
                History() == "‘저장한 위젯 배치 열기’ 등록", "A catalog action that needs no target replaces the entire key.");
            Press(ById<Button>(panel, "XLInspectorUndo"));
            Check(KeyAt(7) == original && History() == previousLabel, "One undo restores the previous key.");

            foreach (var action in new[] { "web", "app", "file", "folder", "reveal", "hotkey", "page" })
            {
                Drop(new(action), 8);
                Check(Choice(Named<ComboBox>(panel, "키 동작")) == action && GeuttunDeckView.GetInspectorSelected(Slot(8)) &&
                    KeyAt(8) == null && History() == previousLabel, $"A targetless {action} opens the correct inspector draft without writing.");
                Press(Named<Button>(panel, "되돌리기"));
            }
            Press(Slot(9));
            void ApplyWeb()
            {
                var web = ById<Button>(panel, "XLActionResult-web-action");
                Check(web.Focus() && GeuttunDeckInspectorChecks.SendKey(web, Key.Enter, ModifierKeys.Control),
                    "A targetless result handles Ctrl+Enter.");
                Pump();
            }
            ApplyWeb();
            var draftName = Title();
            var address = Named<TextBox>(panel, "동작 대상");
            address.Text = "https://example.test/draft";
            Check(view.HasUnsavedDraft && Choice(Named<ComboBox>(panel, "키 동작")) == "web",
                "The first shortcut preselects the action.");
            ApplyWeb();
            Check(prompts == 0 && !confirmation.IsVisible && ReferenceEquals(Title(), draftName) && draftName.IsKeyboardFocused &&
                address.Text == "https://example.test/draft" && KeyAt(9) == null && History() == previousLabel,
                "The repeated shortcut refocuses the existing draft without prompting, rebinding or writing.");
            Press(Named<Button>(panel, "되돌리기"));
            Console.WriteLine("PASS XL repeated Ctrl+Enter refocuses the same unsaved catalog draft.");

            Drop(new("web"), 7, "occupied");
            Check(confirmation.IsVisible && replacement.Text.Contains($"‘{original.Title}’") && replacement.Text.Contains("‘웹 주소 열기’"),
                "An action that needs a target still requires occupied-key confirmation.");
            Press(replace);
            Check(GeuttunDeckView.GetInspectorSelected(Slot(7)) && Choice(Named<ComboBox>(panel, "키 동작")) == "web" &&
                KeyAt(7) == original && History() == previousLabel, "Confirming a replacement opens the editor without storing an incomplete key.");
            const string webTarget = "https://example.test/replacement";
            Named<TextBox>(panel, "동작 대상").Text = webTarget;
            Title().Text = "새 링크";
            Press(Named<Button>(panel, "저장"));
            Check(KeyAt(7) is { Title: "새 링크", Action: "web", Target: webTarget, Hold: null, Double: null, Steps: null },
                "Saving a catalog replacement creates a fresh key without the old press actions or steps.");
            Press(ById<Button>(panel, "XLInspectorUndo"));
            Check(KeyAt(7) == original && History() == previousLabel, "Undo restores the original key with its press actions and steps.");

            Press(Slot(7));
            Title().Text = "유지할 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Drop(new("sequence"), 7, "occupied");
            Check(prompts == 1 && view.HasUnsavedDraft && Title().Text == "유지할 초안" && KeyAt(7) == original &&
                !confirmation.IsVisible, "A catalog drop matching the main action still resolves a regular edit before replacement.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Drop(Clock, 7, "occupied");
            var savedDraft = original with { Title = "유지할 초안" };
            Check(prompts == 2 && KeyAt(7) == savedDraft && replacement.Text.Contains("‘유지할 초안’"),
                "Saving the regular edit preserves press actions and steps and refreshes the expected key and replacement title.");
            Title().Text = "확인 뒤 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(replace);
            Check(prompts == 3 && KeyAt(7) == editorDefaults && !view.HasUnsavedDraft,
                "A new draft made while the replacement is visible is resolved before the write.");
            Press(ById<Button>(panel, "XLInspectorUndo"));
            Check(KeyAt(7) == savedDraft, "Undo of placement preserves the user-requested draft save.");

            Press(Slot(10));
            var search = Named<TextBox>(panel, "동작 또는 대상 검색");
            search.Text = "다른 페이지";
            Pump();
            var pageAction = ById<Button>(panel, "XLActionResult-page-" + other);
            Check(pageAction.Focus() && GeuttunDeckInspectorChecks.SendKey(pageAction, Key.Enter, ModifierKeys.Control),
                "A focused catalog result consumes Ctrl+Enter.");
            Pump();
            Check(KeyAt(10) is { Action: "page", Target: var destination } && destination == other && store.Read().ActivePageId == page,
                "Ctrl+Enter on a concrete page action writes to the selected key without navigating.");
            Drop(new("hotkey", "Ctrl+C"), 11);
            Check(KeyAt(11) is { Action: "hotkey", Target: "Ctrl+C" }, "A concrete catalog chord already has a complete target.");

            Press(Slot(9));
            search = Named<TextBox>(panel, "동작 또는 대상 검색");
            search.Text = "삭제할 대상";
            Title().Text = "보관할 인스펙터 초안";
            Pump();
            var missing = new ActionId("page", removed);
            var missingResultId = "XLActionResult-page-" + removed;
            Check(ById<Button>(panel, missingResultId).IsVisible, "The page was available in the catalog before the drop.");
            byte[]? afterDeletion = null;
            Drop(missing, 9, beforeOleReturns: () =>
            {
                outside.RemovePage(removed);
                afterDeletion = File.ReadAllBytes(store.FilePath);
            });
            Check(feedback.Text == "이 동작의 대상이 없습니다. 목록을 새로 고쳤습니다." && !confirmation.IsVisible &&
                afterDeletion != null && File.ReadAllBytes(store.FilePath).SequenceEqual(afterDeletion) && KeyAt(9) == null &&
                Visuals<Button>(panel).All(button => AutomationProperties.GetAutomationId(button) != missingResultId) &&
                ReferenceEquals(search, Named<TextBox>(panel, "동작 또는 대상 검색")) && search.Text == "삭제할 대상" &&
                view.HasUnsavedDraft && Title().Text == "보관할 인스펙터 초안" && prompts == 3,
                "A deleted page gets an announcement and leaves the refreshed results, draft and saved layout intact.");
            Press(Named<Button>(panel, "되돌리기"));
            Console.WriteLine("PASS XL missing catalog target is announced and removed while preserving the draft.");

            Drop(Clock, 12, beforeOleReturns: () => outside.SelectPage(other));
            Check(KeyAt(12) == null && store.Read().Pages.Single(p => p.Id == other).Keys.Count == 0, "Another window's page change invalidates the queued drop.");
            outside.SelectPage(page);
            view.ReloadProfiles();
            Pump();
            Drop(Clock, 13, beforeOleReturns: () => outside.SelectProfile(otherProfile));
            Check(store.ActiveProfile(store.Read()) == otherProfile && store.Read().Pages.All(p => p.Keys.Count == 0),
                "A stale profile cannot receive the queued action.");
            outside.SelectProfile(profile);
            view.ReloadProfiles();
            Pump();
            Check(KeyAt(13) == null, "A stale profile cannot write into the previous profile either.");
            Drop(Clock, 14, beforeOleReturns: () => current = false);
            Check(KeyAt(14) == null, "A stale session does not apply a captured catalog action.");
            current = true;

            host.Width = 600;
            Pump();
            Drop(new("sequence"), 15, "occupied");
            Check(confirmation.IsVisible && KeyAt(15) == original, "The narrow layout confirms a replacement before opening the editor.");
            var inspectModal = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
            {
                var modal = host.OwnedWindows.OfType<ProPigWindow>().Single(window => window.IsVisible);
                try
                {
                    Check(Choice(Named<ComboBox>(modal, "키 동작")) == "sequence" &&
                        Choice(Named<ComboBox>(modal, "길게 누르면")) == "none" &&
                        Choice(Named<ComboBox>(modal, "두 번 누르면")) == "none" &&
                        Named<ListBox>(modal, "연속 동작 실행 순서").Items.Count == 1 &&
                        Choice(Named<ComboBox>(modal, "단계 동작")) == "none" && KeyAt(15) == original,
                        "The modal replacement starts with a blank step and empty press variants while the old key stays saved.");
                }
                finally { modal.Close(); }
            }, DispatcherPriority.ContextIdle);
            Press(replace);
            inspectModal.Task.GetAwaiter().GetResult();

            WithModal(host, view, store, 16, (modal, form, result) =>
            {
                var editor = GeuttunDeckCatalogDrag.EditorFor(result) ?? throw new InvalidOperationException("The modal hook connects the catalog.");
                var hostHandle = new WindowInteropHelper(host).Handle;
                var modalHandle = new WindowInteropHelper(modal).Handle;
                Check(!IsWindowEnabled(hostHandle) && IsWindowVisible(modalHandle), "WPF initially disables the modal owner.");
                form.NameField.Text = "보관할 모달 초안";
                var source = HwndSource.FromHwnd(modalHandle)!;
                bool? enabledAtHide = null;
                nint ObserveHide(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
                {
                    if (message == WindowPosChanging && (Marshal.PtrToStructure<WindowPosition>(lParam).Flags & HideWindow) != 0)
                        enabledAtHide = IsWindowEnabled(hostHandle);
                    return 0;
                }
                source.AddHook(ObserveHide);
                try
                {
                    view.DragCatalogAction(Clock, editor, _ =>
                    {
                        Check(IsWindowEnabled(hostHandle) && !IsWindowVisible(modalHandle), "The modal source reveals the real owner during OLE.");
                        return DragDropEffects.None;
                    });
                }
                finally { source.RemoveHook(ObserveHide); }

                Check(enabledAtHide == true, "The owner is already enabled when the native hide begins.");
                Check(!IsWindowEnabled(hostHandle) && IsWindowVisible(modalHandle) && modal.IsActive &&
                    form.NameField.Text == "보관할 모달 초안", "Cancel reactivates the visible modal and preserves its draft.");
                Console.WriteLine("PASS XL modal drag enables the owner before hiding and restores the active dialog.");
                form.NameField.Clear();
                Drop(Clock, 17, modal: editor);
            });
            Check(KeyAt(16) == null && KeyAt(17) == editorDefaults, "The modal catalog can drop onto a different grid key.");
            WithModal(host, view, store, 18, (_, _, result) =>
            {
                Check(result.Focus() && GeuttunDeckInspectorChecks.SendKey(result, Key.Enter, ModifierKeys.Control),
                    "The hooked modal catalog accepts Ctrl+Enter.");
            });
            Check(KeyAt(18) == editorDefaults, "Modal Ctrl+Enter uses the slot of this form.");
            WithModal(host, view, store, 20, (modal, _, result) =>
            {
                Check(result.Focus() && GeuttunDeckInspectorChecks.SendKey(result, Key.Enter, ModifierKeys.Control),
                    "Queue placement from a modal about to close.");
                modal.Close();
            });
            Check(KeyAt(20) == null, "Closing the catalog editor invalidates its queued placement.");
            WithModal(host, view, store, 22, (modal, _, result) =>
            {
                var editor = GeuttunDeckCatalogDrag.EditorFor(result) ?? throw new InvalidOperationException("The modal hook connects the catalog.");
                view.DragCatalogAction(Clock, editor, _ =>
                {
                    modal.Close();
                    return DragDropEffects.None;
                });
                Check(IsWindowEnabled(new WindowInteropHelper(host).Handle), "Closing during OLE leaves the owner enabled.");
            });

            Press((Button)view.FindName("Edit"));
            Check(!view.IsEditing, "Exercise the external drop outside edit mode.");
            var path = Path.Combine(root.FullName, "외부 문서.txt");
            File.WriteAllText(path, "keep");
            var files = new DataObject(DataFormats.FileDrop, new[] { path });
            Check(RaiseDrag(Slot(19), files, DragDrop.PreviewDropEvent, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link)
                == DragDropEffects.Link, "External files still prefer link over copy, never move.");
            Until(() => KeyAt(19) is { Action: "file", Target: var file } && file == path);
            Check(File.ReadAllText(path) == "keep" && executions == 0, "Registration, editing and undo leave source files alone and execute zero actions.");
            Console.WriteLine("PASS XL catalog drag: system threshold, click and Ctrl+Enter, defaults, replacement and drafts, modal preselection, stale guards, undo, external drops, zero executions.");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(true);
        }
    }

    private static void WithModal(Window host, GeuttunDeckView view, GeuttunDeckStore store, int index,
        Action<Window, GeuttunDeckEditor.KeyForm, Button> act)
    {
        var modal = new ProPigWindow("카탈로그 검사", 450, 640) { Owner = host, ShowInTaskbar = false };
        var slot = new GeuttunDeckEditor.EditorSlot($"{index + 1}번 키", null,
            _ => throw new InvalidOperationException("Catalog placement must not save through the modal form."), null);
        var form = GeuttunDeckEditor.BuildForm(modal, slot, store.Read().Pages, null, () => { }, null, modal.Close);
        GeuttunDeckView.ConnectCatalogEditor(modal, slot, form);
        modal.Content = form.Content;
        Exception? failure = null;
        var operation = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            try { act(modal, form, ById<Button>(modal, "XLActionResult-widget-clock")); }
            catch (Exception error) { failure = error; modal.Close(); }
        }, DispatcherPriority.ContextIdle);
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        watchdog.Tick += (_, _) =>
        {
            watchdog.Stop();
            failure = new TimeoutException("Catalog placement did not close the modal editor.");
            modal.Close();
        };
        watchdog.Start();
        var show = typeof(GeuttunDeckView).GetMethod("ShowEditorDialog", BindingFlags.Instance | BindingFlags.NonPublic)!;
        try { show.Invoke(view, [(Func<bool>)(() => modal.ShowDialog() == true)]); }
        finally { watchdog.Stop(); }
        operation.Task.GetAwaiter().GetResult();
        if (failure != null) throw new InvalidOperationException("Catalog modal check failed.", failure);
        Pump();
    }

    private static DragDropEffects RaiseDrag(Button target, IDataObject data, RoutedEvent route, DragDropEffects allowed)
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

    private static void Until(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(10); }
        Check(ready(), "External file registration completes.");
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

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        internal nint Window;
        internal nint After;
        internal int X;
        internal int Y;
        internal int Width;
        internal int Height;
        internal uint Flags;
    }

    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
}
