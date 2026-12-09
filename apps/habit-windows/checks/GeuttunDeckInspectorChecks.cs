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
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The inspector check requires a private desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-inspector-");
        var runs = 0;
        var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL) { SendHotkey = (_, _) => { runs++; return "✓"; } };
        var first = store.AddPage("작업 배치").ActivePageId;
        var second = store.AddPage("회의 자료").ActivePageId;
        var original = new GeuttunDeckKey("내 링크", "web", "https://example.test/kit", "#40586A", "globe");
        var onSecond = new GeuttunDeckKey("회의 메모", "widget", "memo", "#40586A", "note");
        store.SetKey(first, 7, original);
        store.SetKey(second, 7, onSecond);
        var firstProfile = store.ActiveProfile(store.Read());
        var profile = store.AddProfile("별도 배치");
        var secondProfile = store.ActiveProfile(profile);
        var onProfile = onSecond with { Title = "별도 메모" };
        store.SetKey(profile.ActivePageId, 7, onProfile);
        store.SelectProfile(firstProfile);
        store.SelectPage(first);

        var choices = new Queue<GeuttunDeckEditor.DraftChoice>();
        var promptCount = 0;
        var screenId = new string('1', 32);
        var monitor = new WindowsLaunchMonitor(() => [new(screenId, "fixture", "검사 화면", Primary: true)]);
        var view = new GeuttunDeckView(store, () => true, _ => runs++, new GeuttunDeckLauncher(monitor, start: _ => runs++))
        {
            InspectorDraftPrompt = () =>
            {
                promptCount++;
                Check(choices.Count > 0, "Unexpected draft prompt.");
                return choices.Dequeue();
            }
        };
        var host = new Window { Width = 1019, Height = 657, Content = view, ShowInTaskbar = false };
        var panel = (GroupBox)view.FindName("InspectorHost");
        var keys = (UniformGrid)view.FindName("Keys");
        var windowEscapes = 0;
        host.KeyDown += (_, e) => { if (e.Key == Key.Escape) windowEscapes++; };
        Button Slot(int index) => (Button)keys.Children[index];
        TextBox Title() => Named<TextBox>(panel, "키 이름");
        Button Command(string name) => Named<Button>(panel, name);
        bool Selected(int index) => GeuttunDeckView.GetInspectorSelected(Slot(index));
        GeuttunDeckKey? SavedKey(int index) => store.Read().Pages.Single(p => p.Id == first).Keys.GetValueOrDefault(index);
        try
        {
            host.Show();
            host.Activate();
            Pump();
            Check(!view.IsEditing && !panel.IsVisible && !view.HasUnsavedDraft && view.ResolveUnsavedDraft(),
                "A wide XL hides the inspector outside edit mode and resolving a clean form needs no prompt.");
            view.OpenEditor();
            Pump();
            Check(view.IsEditing && panel.IsVisible && AutomationProperties.GetName(panel) == "XL 키 편집 패널" &&
                keys.Rows == 4 && keys.Columns == 8 && Slot(0).ActualWidth >= 60, "The wide preset exposes a named panel beside usable 8×4 keys.");
            Press(Slot(7));
            Check(Selected(7) && Title().Text == original.Title && !host.OwnedWindows.OfType<ProPigWindow>().Any() && runs == 0,
                "A runnable key selects into the panel without executing or opening a modal.");
            Check(ById<Button>(panel, "XLActionResult-widget-action").IsVisible, "The inspector exposes browsable actions before typing a query.");

            var finder = Named<TextBox>(panel, "동작 또는 대상 검색");
            finder.Text = "회의 자료";
            Pump();
            Press(ById<Button>(panel, "XLActionResult-page-" + second));
            Check(ById<TextBlock>(panel, "XLKeyPreviewTarget").Text == "회의 자료" && SavedKey(7) == original,
                "Selecting a catalog result previews the target without persisting it.");
            Title().Text = "회의로 이동";
            Press(Command("저장"));
            var changed = original with { Title = "회의로 이동", Action = "page", Target = second };
            var persisted = store.Read().Pages.Single(p => p.Id == first).Keys;
            Check(persisted.Count == 1 && persisted[7] == changed && Selected(7) && promptCount == 0 && runs == 0,
                "Saving modifies exactly the selected name and action while preserving its appearance.");

            Title().Text = "보존할 초안";
            Check(view.HasUnsavedDraft, "The integration API sees an edited draft.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Press(Slot(8));
            Check(Selected(7) && Title().Text == "보존할 초안" && SavedKey(7) == changed && view.HasUnsavedDraft,
                "Cancel keeps the selection and draft.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(Slot(8));
            Check(Selected(8) && Title().Text == "" && SavedKey(7) == changed, "Discard changes only the selection.");
            Press(Slot(7));
            Title().Text = "저장하고 이동";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Press(Slot(8));
            var confirmed = changed with { Title = "저장하고 이동" };
            Check(Selected(8) && Title().Text == "" && SavedKey(7) == confirmed && promptCount == 3,
                "Save writes the prior draft once before selecting the new key.");

            Title().Text = "새 키";
            var color = Named<TextBox>(panel, "키 색상 코드");
            var nextColor = color.Text;
            color.Text = "오류";
            Press(Command("저장 후 다음 키"));
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Check(!view.ResolveUnsavedDraft() && view.HasUnsavedDraft && Selected(8) && Title().Text == "새 키" && SavedKey(8) == null,
                "Invalid Save-and-next and the integration API keep the draft without navigating.");
            color.Text = nextColor;
            Press(Command("저장 후 다음 키"));
            Pump();
            Check(Selected(9) && SavedKey(8)?.Title == "새 키" && SavedKey(9) == null && Title().IsKeyboardFocused,
                "Save-and-next advances once, focusing the new key name.");

            Check(SendKey(Title(), Key.Escape) && Slot(9).IsKeyboardFocused, "Escape returns focus to the selected key.");
            Check(SendKey(Slot(9), Key.Down) && Selected(17) && Slot(17).IsKeyboardFocused, "Down selects the same column in the next row.");
            Check(SendKey(Slot(17), Key.Right) && Selected(18) && Slot(18).IsKeyboardFocused, "Right selects the next column.");
            SendKey(Slot(18), Key.Enter);
            Pump();
            Check(Title().IsKeyboardFocused, "Enter places focus in the selected inspector's first field.");
            Check(SendKey(Title(), Key.PageDown) && store.Read().ActivePageId == first,
                "Page Down in the form leaves the deck page alone.");

            finder = Named<TextBox>(panel, "동작 또는 대상 검색");
            finder.Focus();
            finder.Text = "시계";
            var composition = new TextComposition(InputManager.Current, finder, "시");
            finder.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent });
            SendKey(finder, Key.Enter, imeProcessed: true);
            Check(SendKey(finder, Key.Escape, imeProcessed: true) && finder.IsKeyboardFocused && finder.Text == "시계" &&
                Selected(18) && SavedKey(18) == null && runs == 0, "IME-processed input stays with the field.");
            Check(SendKey(finder, Key.Escape) && Slot(18).IsKeyboardFocused && windowEscapes == 0,
                "Escape works after an IME cancellation without TextInput and cannot reach the window.");

            var action = Named<ComboBox>(panel, "키 동작");
            action.Focus();
            var reachedCombo = false;
            action.PreviewKeyDown += (_, e) => { if (e.Key == Key.PageDown) reachedCombo = true; };
            action.IsDropDownOpen = true;
            Pump();
            SendKey(action, Key.PageDown);
            Check(reachedCombo && store.Read().ActivePageId == first, "An open ComboBox receives Page Down before the inspector scrolls.");
            action.IsDropDownOpen = false;
            Press(Command("되돌리기"));
            action = Named<ComboBox>(panel, "키 동작");
            Choose(action, "hotkey");
            Pump();
            var recorder = Named<Button>(panel, "키보드로 단축키 입력");
            Press(recorder);
            Check(SendKey(recorder, Key.PageDown, ModifierKeys.Control) &&
                Visuals<GeuttunDeckShortcutField>(panel).Single().Value == "Ctrl+Page Down",
                "Ctrl+Page Down reaches the shortcut recorder.");
            Press(recorder);
            Check(SendKey(recorder, Key.PageUp, ModifierKeys.Shift) &&
                Visuals<GeuttunDeckShortcutField>(panel).Single().Value == "Shift+Page Up" && store.Read().ActivePageId == first,
                "Shift+Page Up reaches the shortcut recorder without changing pages.");
            Press(recorder);
            Check(SendKey(recorder, Key.Z, ModifierKeys.Control) &&
                Visuals<GeuttunDeckShortcutField>(panel).Single().Value == "Ctrl+Z" && SavedKey(8)?.Title == "새 키",
                "The shortcut recorder can capture Ctrl+Z without undoing the layout.");
            Press(Command("되돌리기"));

            Press(Slot(7));
            Title().Text = "페이지 전환 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Press(ById<Button>(view, "GeuttunXLPage-" + second));
            Check(store.Read().ActivePageId == first && Selected(7) && Title().Text == "페이지 전환 초안", "Cancel keeps the active page and draft.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(ById<Button>(view, "GeuttunXLPage-" + second));
            Check(store.Read().ActivePageId == second && Selected(7) && Title().Text == onSecond.Title && SavedKey(7) == confirmed,
                "Page navigation keeps the slot when the destination has a key at that index.");
            var profiles = (ComboBox)view.FindName("XlProfiles");
            Choose(profiles, secondProfile);
            Pump();
            Check(store.ActiveProfile(store.Read()) == secondProfile && Selected(7) && Title().Text == onProfile.Title,
                "Profile navigation rebinds the same available slot to the destination profile.");
            Press(Slot(18));
            Choose(profiles, firstProfile);
            Pump();
            Check(!keys.Children.OfType<Button>().Any(GeuttunDeckView.GetInspectorSelected) &&
                !Visuals<TextBox>(panel).Any(), "Profile navigation clears a slot missing from the destination.");

            Press(ById<Button>(view, "GeuttunXLPage-" + first));
            Press(Slot(7));
            Title().Text = "크기 변경 초안";
            host.Width = 720;
            Pump();
            Check(view.IsEditing && panel.IsVisible && view.HasUnsavedDraft && Command("저장").IsVisible,
                "Shrinking below the threshold keeps a dirty form and its actions visible.");
            host.Width = 380;
            Pump();
            Check(panel.IsVisible && panel.ActualWidth < view.ActualWidth && Title().Text == "크기 변경 초안",
                "A very narrow window fits the draft underneath the keys.");
            host.Height = 230;
            Pump();
            var viewport = (ScrollViewer)view.FindName("InspectorViewport");
            viewport.ScrollToTop();
            Pump();
            var field = Title();
            field.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = Mouse.MouseWheelEvent, Source = field });
            Pump();
            Check(viewport.VerticalOffset > 0, "At minimum height the wheel scrolls the entire inspector.");
            Command("저장").BringIntoView();
            Pump();
            Check(viewport.ViewportHeight > 0 && viewport.VerticalOffset > 0 && Title().Text == "크기 변경 초안",
                "At minimum height the whole draft can scroll to the save controls.");
            host.Height = 657;
            host.Width = 1019;
            Pump();
            Check(panel.IsVisible && Selected(7) && Title().Text == "크기 변경 초안", "Resizing restores the selected draft without a write.");
            Press(Command("되돌리기"));
            Check(Title().Text == confirmed.Title && SavedKey(7) == confirmed, "Revert reloads the stored key.");

            Title().Text = "내 충돌 초안";
            var external = confirmed with { Title = "다른 창의 편집" };
            store.SetKey(first, 7, external, confirmed);
            Press(Command("저장"));
            Check(Selected(7) && Title().Text == "내 충돌 초안" && SavedKey(7) == external, "A stale save keeps the draft and never overwrites another editor.");
            Press(Command("되돌리기"));
            Check(Title().Text == external.Title, "Revert reads the latest version after a conflict.");

            Title().Text = "외부 전환 초안";
            store.SelectPage(second);
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            view.ReloadProfiles();
            Pump();
            Check(!Selected(7) && Title().Text == "외부 전환 초안" && view.HasUnsavedDraft &&
                ((TextBlock)view.FindName("InspectorNotice")).IsVisible && !Command("저장").IsEnabled,
                "Cancel on an external reload keeps the detached draft visible and disables inline saving.");
            PromptModal(host, () => GeuttunDeckEditor.ConfirmDraft(host, "8번 키", (Style)view.FindResource("XlChip"), canSave: false),
                modal => Check(!Visuals<Button>(modal).Any(button => Equals(button.Content, "저장")),
                    "The detached prompt offers discard and cancel."));
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Check(!view.ResolveUnsavedDraft() && Title().Text == "외부 전환 초안" && SavedKey(7) == external,
                "A detached draft cannot save even if the injectable prompt returns Save.");
            Check(Title().Focus() && SendKey(Title(), Key.Escape) && view.IsKeyboardFocused && windowEscapes == 0,
                "Escape focuses the deck when the draft has no selected key on this page.");
            Press(ById<Button>(view, "GeuttunXLPage-" + first));
            Check(Selected(7) && Title().Text == "외부 전환 초안" && Command("저장").IsEnabled,
                "Returning to the draft's page restores saving without a second prompt.");

            store.SelectPage(second);
            store.SelectProfile(secondProfile);
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            view.ReloadProfiles();
            Choose(profiles, firstProfile);
            Pump();
            Check(store.Read().ActivePageId == second && view.HasUnsavedDraft && !Selected(7),
                "Returning to the draft's profile allows a second step to reach its page.");
            store.SelectPage(first);
            view.ReloadProfiles();
            Check(Selected(7) && view.HasUnsavedDraft, "An external reload into the draft's page preserves it without a prompt.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            var discarded = view.ResolveUnsavedDraft();
            Pump();
            Check(discarded && !view.HasUnsavedDraft && Title().Text == external.Title,
                "The integration API discards the draft without changing the saved key.");

            Title().Text = "프로필 전환 전 저장";
            var promptBeforeMonitor = promptCount;
            Press(ById<Button>(view, "GeuttunXLMonitor-" + screenId));
            Check(store.Read().SelectedMonitorId == screenId && promptCount == promptBeforeMonitor &&
                view.HasUnsavedDraft && SavedKey(7) == external, "Changing the run screen does not resolve a draft.");

            var profileMenu = (Button)view.FindName("ProfileMenu");
            var count = store.Profiles(store.Read()).Count;
            var add = MenuAction(profileMenu, "프로필 추가…");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Check(PromptModal(host, () => Press(add), _ => { }) == null &&
                store.Profiles(store.Read()).Count == count && view.HasUnsavedDraft,
                "Cancel prevents profile creation before a naming dialog opens.");
            var duplicate = MenuAction(profileMenu, "현재 프로필 복제…");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            var duplicated = PromptModal(host, () => Press(duplicate), modal => Press(Named<Button>(modal, "저장")));
            var copied = store.Read();
            Check(duplicated != null && store.ActiveProfile(copied) != firstProfile && store.Profiles(copied).Count == count + 1 &&
                copied.Pages.Single(p => p.Name == "작업 배치").Keys[7].Title == "프로필 전환 전 저장" && !view.HasUnsavedDraft,
                "Duplicating a profile includes a draft saved before the copy.");
            Choose(profiles, firstProfile);
            Pump();
            Press(Slot(7));

            var transfer = new GeuttunDeckTransferData("가져온 배치", [new("portable", "가져온 페이지", [])], "portable", 0);
            Title().Text = "가져오기 전 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Check(!GeuttunDeckTransfer.TryImport(view, store, transfer, () => true) &&
                store.Profiles(store.Read()).Count == count + 1 && view.HasUnsavedDraft, "Cancel prevents import from adding a profile.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Check(GeuttunDeckTransfer.TryImport(view, store, transfer, () => true) &&
                store.Read().Pages.Single().Name == "가져온 페이지" && !view.HasUnsavedDraft,
                "Import resolves a draft before activating the imported profile.");
            Choose(profiles, firstProfile);
            Pump();
            Press(Slot(7));

            var swapSource = SavedKey(7)!;
            var swapTarget = SavedKey(8)!;
            Title().Text = "자리 바꾸기 전 저장";
            Press(MenuAction(Slot(7), "자리 바꾸기"));
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Press(Slot(8));
            Check(SavedKey(7) == swapTarget && SavedKey(8) == (swapSource with { Title = "자리 바꾸기 전 저장" }),
                "Click-swap uses the source saved by the draft prompt.");
            Press(Slot(8));
            Title().Text = "드롭 전 저장";
            var beforeDrop = promptCount;
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            SendSwapDrop(view, Slot(7), Slot(8), firstProfile, first, swapTarget);
            Check(promptCount == beforeDrop && SavedKey(7) == swapTarget, "OLE Drop returns before resolving the draft or moving a key.");
            Pump();
            Check(promptCount == beforeDrop + 1 && SavedKey(8) == swapTarget &&
                SavedKey(7) == (swapSource with { Title = "드롭 전 저장" }), "Drag-swap uses the target saved after OLE Drop.");

            Press(Slot(7));
            var beforeEdit = SavedKey(7)!;
            Title().Text = "실행 취소할 변경";
            Press(Command("저장"));
            var afterEdit = SavedKey(7)!;
            var undo = ById<Button>(panel, "XLInspectorUndo");
            var redo = ById<Button>(panel, "XLInspectorRedo");
            var label = store.HistoryLabel(store.Read())!;
            Check(!Title().IsKeyboardFocused && undo.IsVisible && undo.IsEnabled && redo.IsVisible && !redo.IsEnabled &&
                AutomationProperties.GetHelpText(undo) == label && undo.ToolTip is string undoTip && undoTip.Contains(label),
                "Save leaves layout shortcuts available and the history controls expose the current label.");
            action = Named<ComboBox>(panel, "키 동작");
            Check(action.Focus() && SendKey(action, Key.Z, ModifierKeys.Control), "Ctrl+Z on a ComboBox targets layout.");
            Pump();
            Check(SavedKey(7) == beforeEdit && Title().Text == beforeEdit.Title && !view.HasUnsavedDraft,
                "Undo rebases the clean form.");
            var revert = Command("되돌리기");
            Check(revert.Focus() && SendKey(revert, Key.Y, ModifierKeys.Control), "Ctrl+Y on a panel button targets layout.");
            Pump();
            Check(SavedKey(7) == afterEdit && Title().Text == afterEdit.Title && AutomationProperties.GetHelpText(undo) == label,
                "Redo rebases the clean form.");

            var title = Title();
            Check(title.Focus(), "Focus the editable key name.");
            title.AppendText(" 초안");
            Check(ApplicationCommands.Undo.CanExecute(null, title), "The editable name keeps its text undo command.");
            ApplicationCommands.Undo.Execute(null, title);
            Check(title.Text == afterEdit.Title && SavedKey(7) == afterEdit && !view.HasUnsavedDraft,
                "Undo in the name field changes only draft text.");

            Title().Text = "실행 취소 전 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Press(undo);
            Check(view.HasUnsavedDraft && SavedKey(7) == afterEdit && AutomationProperties.GetHelpText(undo) == label,
                "Cancel leaves the draft and history alone.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(undo);
            Check(!view.HasUnsavedDraft && SavedKey(7) == beforeEdit && Title().Text == beforeEdit.Title &&
                redo.IsEnabled && AutomationProperties.GetHelpText(redo) == label,
                "Discard allows undo and the chosen slot has a fresh base.");
            Title().Text = "다시 실행 전 초안";
            var invalidColor = Named<TextBox>(panel, "키 색상 코드");
            invalidColor.Text = "오류";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Press(redo);
            Check(view.HasUnsavedDraft && SavedKey(7) == beforeEdit && redo.IsEnabled,
                "A validation failure keeps the draft and prevents redo.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(redo);
            Check(!view.HasUnsavedDraft && SavedKey(7) == afterEdit && Title().Text == afterEdit.Title,
                "Redo proceeds after discard and the selected form stays savable.");
            Title().Text = "기록 이후 저장";
            Press(Command("저장"));
            Check(SavedKey(7)?.Title == "기록 이후 저장", "The form can save again after undo and redo.");

            Press(Slot(31));
            Check(!Command("저장 후 다음 키").IsEnabled, "The last slot cannot advance to another page.");
            var edit = (Button)view.FindName("Edit");
            Title().Text = "완료 취소 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Press(edit);
            Check(view.IsEditing && panel.IsVisible && Title().Text == "완료 취소 초안", "Cancel keeps edit mode open.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(edit);
            Check(!view.IsEditing && !panel.IsVisible && SavedKey(31) == null, "Completing edit mode hides the inspector without saving a discarded draft.");

            host.Width = 720;
            Pump();
            view.OpenEditor();
            Pump();
            var narrowDialog = PromptModal(host, () => Press(Slot(7)), modal =>
            {
                Check(!panel.IsVisible, "The narrow modal keeps the inspector hidden.");
                host.Width = 1019;
                Pump();
                Check(!panel.IsVisible, "Widening the owner while the key modal is open leaves the panel hidden.");
            });
            Check(narrowDialog?.Title.Contains("8번 키") == true && panel.IsVisible && SavedKey(7)?.Title == "기록 이후 저장",
                "The inspector follows the width once the unchanged key's modal closes.");

            Press(Slot(7));
            Title().Text = "좁은 창에서 해결";
            host.Width = 720;
            Pump();
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            var nextDialog = PromptModal(host, () => Press(Slot(8)), modal =>
                Check(!panel.IsVisible, "Resolving the narrow draft opens only the requested editor."));
            Check(nextDialog?.Title.Contains("9번 키") == true && !panel.IsVisible && !view.HasUnsavedDraft &&
                choices.Count == 0 && runs == 0, "Clicking a different key after discard opens its narrow editor.");

            var registrationUndo = (Button)view.FindName("UndoRegistration");
            var drop = new DataObject(DataFormats.UnicodeText, "https://example.test/registered");
            RaiseDrop(Slot(14), drop, DragDropEffects.Copy);
            Until(() => SavedKey(14) != null, "Drop registers a key in the narrow view.");
            var dropLabel = store.HistoryLabel(store.Read(), registrationOnly: true);
            Check(dropLabel?.EndsWith(" 등록") == true && Equals(registrationUndo.Content, "등록 취소") &&
                registrationUndo.IsVisible && AutomationProperties.GetHelpText(registrationUndo) == dropLabel,
                "The narrow registration undo uses the drop history's label.");
            Press(registrationUndo);
            Check(SavedKey(14) == null && !registrationUndo.IsVisible, "The registration button undoes the last drop.");
            var paste = view.RegisterFrom(15, () => drop);
            Until(() => paste.IsCompleted, "Paste registers a key in the narrow view.");
            paste.GetAwaiter().GetResult();
            var pasteLabel = store.HistoryLabel(store.Read(), registrationOnly: true);
            Check(SavedKey(15) != null && pasteLabel?.EndsWith(" 붙여넣기") == true &&
                registrationUndo.IsVisible && AutomationProperties.GetHelpText(registrationUndo) == pasteLabel &&
                registrationUndo.ToolTip is string pasteTip && pasteTip.Contains(pasteLabel),
                "The same narrow affordance uses the paste history's label.");

            Console.WriteLine("PASS XL inspector: draft API, page/profile recovery, resize and modal, swaps, monitor selection, IME and shortcuts, undo/redo and registration labels.");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(true);
        }
    }

    internal static bool SendKey(UIElement source, Key key, ModifierKeys modifiers = ModifierKeys.None, bool imeProcessed = false)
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
        }
        finally { Check(SetKeyboardState(original), "Restore the fixture thread's keyboard state."); }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] keys);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] keys);

    private static ProPigWindow? PromptModal(Window host, Action open, Action<ProPigWindow> interact)
    {
        ProPigWindow? seen = null;
        var response = host.Dispatcher.InvokeAsync(() =>
        {
            seen = host.OwnedWindows.OfType<ProPigWindow>().SingleOrDefault(w => w.IsVisible);
            if (seen == null) return;
            try { interact(seen); }
            finally { if (seen.IsVisible) seen.Close(); }
        }, DispatcherPriority.ContextIdle);
        open();
        Pump();
        response.Task.GetAwaiter().GetResult();
        return seen;
    }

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

    private static void SendSwapDrop(GeuttunDeckView view, Button source, Button target, string profile, string page, GeuttunDeckKey key)
    {
        var dragging = typeof(GeuttunDeckView).GetField("dragging", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var move = Activator.CreateInstance(dragging.FieldType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [profile, page, (int)source.Tag, key], null);
        dragging.SetValue(view, move);
        try
        {
            var data = new DataObject("ProPig.GeuttunDeck.Move", "key");
            RaiseDrop(target, data, DragDropEffects.Move);
        }
        finally { dragging.SetValue(view, null); }
    }

    private static void RaiseDrop(Button target, IDataObject data, DragDropEffects effects)
    {
        var ctor = typeof(DragEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)], null)!;
        var drop = (DragEventArgs)ctor.Invoke([data, DragDropKeyStates.None, effects, target, new Point(4, 4)]);
        drop.RoutedEvent = DragDrop.PreviewDropEvent;
        target.RaiseEvent(drop);
        Check(drop.Handled && drop.Effects == effects, "The key accepted the OLE drop.");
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
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static void Press(MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        Pump();
    }

    private static void Until(Func<bool> ready, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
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
