using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    internal static void RunNativeGuestMemos()
    {
        var profile = Directory.CreateTempSubdirectory("propig-native-guest-memo-").FullName;
        foreach (var phase in new[] { "native-memo-prepare", "native-memo-restore" })
            DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live {phase} \"{profile}\"");
        var composition = Path.Combine(profile, "composition");
        Directory.CreateDirectory(composition);
        foreach (var phase in new[] { "native-memo-compose", "native-memo-compose-restore" })
            DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live {phase} \"{composition}\"");
        var recoveryList = Directory.CreateDirectory(Path.Combine(profile, "recovery-list"));
        foreach (var phase in new[] { "native-memo-orphans-seed", "native-memo-orphans-defer", "native-memo-orphans-list" })
            DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live {phase} \"{recoveryList.FullName}\"");
    }

    private sealed record GuestMemoEvidence(string Id, int[] Bounds);

    private sealed class FixtureTextComposition : TextComposition
    {
        internal FixtureTextComposition(TextBox editor, string interim)
            : base(InputManager.Current, editor, "", TextCompositionAutoComplete.Off) => CompositionText = interim;
    }

    private static void RaiseMemoComposition(TextBox editor, RoutedEvent inputEvent, string interim = "")
    {
        var input = new FixtureTextComposition(editor, interim);
        editor.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, input) { RoutedEvent = inputEvent });
    }

    private static async Task CheckNativeGuestMemos(Application app, HabitApp controller, string phase, string directory)
    {
        const string text = "회의 기록\n오프라인에서 수정한 내용";
        var store = new GuestMemoStore(directory);
        var layout = new WidgetLayoutStore(directory, null);
        var evidenceFile = Path.Combine(directory, "note.json");
        ProPigWindow[] Notes() => app.Windows.OfType<ProPigWindow>().Where(window =>
            window.IsVisible && window.Content is ContentControl { Content: NativeGuestMemo { NoteId: not null } }).ToArray();
        TextBox Editor(ProPigWindow window) => Visuals<TextBox>(window).Single(box => AutomationProperties.GetName(box) == "메모 내용");
        NativeGuestMemo Memo(ProPigWindow window) => Visuals<NativeGuestMemo>(window).Single();
        static int[] Bounds(Window window)
        {
            Check(GetWindowRect(new WindowInteropHelper(window).Handle, out var rect), "An actual HWND must be present.");
            return [rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top];
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        if (phase == "native-memo-restore")
        {
            var restored = Notes().Single();
            var evidence = JsonSerializer.Deserialize<GuestMemoEvidence>(File.ReadAllText(evidenceFile))!;
            Check(Memo(restored).NoteId == evidence.Id && Editor(restored).Text.Replace("\r\n", "\n") == text &&
                !restored.IsActive && Bounds(restored).SequenceEqual(evidence.Bounds) && !Visuals<WebView2>(restored).Any(),
                "Cold guest startup must restore the detached native editor and its physical bounds without activation.");
            Console.WriteLine($"PASS native guest note real process restart, PID {Environment.ProcessId}, [{string.Join(", ", evidence.Bounds)}].");
            return;
        }

        controller.ActivatePanel("memo");
        var list = app.Windows.OfType<ProPigWindow>().Single(window => window.SurfaceName == "빠른 메모");
        await WaitFor(() => Memo(list).IsReady, "The WPF memo launcher must open from the catalog.");
        Click(Visuals<Button>(list).Single(button => Equals(button.Content, "새 메모")));
        var original = Notes().Single();
        original.UpdateLayout();
        var noteId = Memo(original).NoteId!;
        var work = original.MonitorWorkArea();
        original.Left = work.Left + 47;
        original.Top = work.Top + 57;
        original.Width = 320;
        original.Height = 285;
        var editor = Editor(original);
        editor.Text = text;
        var bounds = Bounds(original);
        var blocker = new FileStream(Path.Combine(directory, "guest-memos.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            original.RequestClose();
            await WaitFor(() => Memo(original).MemoState.Status == MemoSaveStatus.Attention, "A write failure must open recovery.");
            Check(original.IsVisible && Editor(original).Text == text &&
                layout.ReadOrUpdate().MemosToRestore(null).Single().Id == noteId && !store.Read().ContainsKey(noteId),
                "A blocked close must retain the edit and the detached window.");
        }
        finally { blocker.Dispose(); }
        original.RequestClose();
        await WaitFor(() => !original.IsVisible, "A retried caption close must flush and retire the editor.");
        Check(store.Read()[noteId].Content == text && !layout.ReadOrUpdate().MemosToRestore(null).Any(),
            "Recovered edits must be durable before the close is accepted.");

        var search = Visuals<TextBox>(list).Single(box => AutomationProperties.GetName(box) == "메모 검색");
        search.Text = "오프라인";
        Click(NamedButton(list, "회의 기록 고정"));
        Check(store.Read()[noteId].IsPinned, "Search and pin must use the durable guest record.");
        Click(NamedButton(list, "회의 기록 열기"));
        var note = Notes().Single();
        var memo = Memo(note);
        var storedBounds = Bounds(note);
        Check(storedBounds.SequenceEqual(bounds), $"The same note must reopen at its saved geometry, observed [{string.Join(", ", storedBounds)}], expected [{string.Join(", ", bounds)}].");
        controller.ThemeResources.Apply(WidgetTheme.Paper);
        var expectedFont = ((FontFamily)app.FindResource("GeuttunFontSans")).Source;
        Check(Editor(note).FontFamily.Source == expectedFont && !Visuals<WebView2>(list).Any() && !Visuals<WebView2>(note).Any(),
            "The WPF editor follows the widget font and neither frame contains WebView2.");
        var view = new DesktopWidgetPlacement { ScalePercent = 120, HiddenParts = ["memo-editor-color", "memo-editor-status"] };
        memo.ApplyPresentation(view);
        Check(Visuals<ComboBox>(memo).Single().Visibility == Visibility.Collapsed, "Native display parts must be applied.");
        memo.ApplyPresentation(new());
        Check(Visuals<ComboBox>(memo).Single().Visibility == Visibility.Visible, "Native display parts must restore.");
        var clickThrough = new DesktopWidgetPlacement { Window = new(ClickThrough: true) };
        note.ApplyPresentation(clickThrough);
        Check(note.PassesPointerInput, "The detached native surface must use the standard click-through window.");
        controller.ToggleWidgetVisibility();
        Check(!note.IsVisible && !list.IsVisible, "Group hide must include the memo launcher and the detached note.");
        controller.EditWidgetsFromTray();
        Check(note.IsVisible && list.IsVisible && note.IsEditingLayout && !note.PassesPointerInput,
            "Tray layout editing must restore both memo windows and temporarily allow pointer input.");
        app.MainWindow.Close();
        Check(!note.IsEditingLayout && note.PassesPointerInput && Bounds(note).SequenceEqual(storedBounds),
            "Ending layout editing restores pass-through and the original memo geometry.");
        File.WriteAllText(evidenceFile, JsonSerializer.Serialize(new GuestMemoEvidence(noteId, storedBounds)));
        Console.WriteLine($"PASS native guest create, recovery, search, pin, reopen, click-through, group hide and layout editing in PID {Environment.ProcessId}.");
    }

    // WPF TextComposition routes and visible TextBox snapshots are synthetic. This runs in a
    // disposable Windows desktop and never changes the installed or active Windows IME.
    private static async Task CheckGuestMemoComposition(Application app, HabitApp controller, string phase, string directory)
    {
        const string id = "composition-fixture";
        const string committed = "회의 기록";
        const string continued = committed + " 업무";
        const string interrupted = continued + " ㄴ";
        var store = new GuestMemoStore(directory);
        var target = new MemoWindowTarget(id, true);
        if (phase == "native-memo-compose") controller.OpenMemoWindow(target);
        var note = app.Windows.OfType<ProPigWindow>().Single(window =>
            window.Content is ContentControl { Content: NativeGuestMemo { NoteId: id } });
        var memo = Visuals<NativeGuestMemo>(note).Single();
        note.UpdateLayout();
        var editor = Visuals<TextBox>(note).Single(input => AutomationProperties.GetName(input) == "메모 내용");
        void Click(string label) => Visuals<Button>(note).Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static bool HasState(GuestMemoStore.Journal journal, string noteId, string confirmed, string? provisional) =>
            journal.Notes.GetValueOrDefault(noteId)?.Content == confirmed &&
            (provisional == null ? !journal.CompositionDrafts.ContainsKey(noteId) :
                journal.CompositionDrafts.GetValueOrDefault(noteId) == new GuestMemoComposition(confirmed, provisional));
        bool Stored(string confirmed, string? provisional = null) => HasState(store.ReadJournal(), id, confirmed, provisional);
        void Start(string text)
        {
            RaiseMemoComposition(editor, TextCompositionManager.PreviewTextInputStartEvent, "ㅎ");
            editor.Text = text;
        }
        void Finish(string text)
        {
            RaiseMemoComposition(editor, TextCompositionManager.PreviewTextInputEvent);
            editor.Text = text;
        }
        if (phase == "native-memo-compose-restore")
        {
            Check(!memo.InputInProgress && editor.IsReadOnly && editor.Text == continued && Stored(continued, interrupted),
                "A new process must load the confirmed body and its separate, unaccepted composition recovery.");
            Click("조합 중 입력 복구");
            Check(!editor.IsReadOnly && editor.Text == interrupted && Stored(interrupted),
                "Explicit recovery must commit the saved draft and remove the separate recovery record.");
            Console.WriteLine("PASS cold process restores confirmed memo and unconfirmed composition separately; explicit recovery commits it.");
            return;
        }

        editor.Text = committed;
        var interim = committed + " ㅎ";
        Start(interim);
        await WaitFor(() => Stored(committed, interim), "The timer must save the pre-composition edit and checkpoint the interim text separately.");
        Check(memo.InputInProgress && editor.Text == interim, "Autosave must leave the active TextBox intact.");
        var revisedInterim = committed + " 하";
        using (var blocker = File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            editor.Text = revisedInterim;
            Check(!controller.SaveGuestMemoViews() && memo.MemoState.Status == MemoSaveStatus.Attention,
                "The login and exit guard must report a failed checkpoint and block the transition.");
            note.RequestClose();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(note.IsVisible && editor.Text == revisedInterim && Stored(committed, interim),
                "Caption close after a failed checkpoint must preserve the live editor and the last durable copy.");
        }
        Click("다시 저장");
        Check(editor.Text == revisedInterim && memo.InputInProgress && Stored(committed, revisedInterim) && !controller.SaveGuestMemoViews(),
            "Retry must checkpoint an active composition and leave closure blocked until the IME resolves it.");

        editor.Text = committed;
        RaiseMemoComposition(editor, TextCompositionManager.PreviewTextInputUpdateEvent);
        await WaitFor(() => !memo.InputInProgress && Stored(committed), "An empty update that restores the confirmed text must clear the canceled draft.");
        Start(interim);
        await WaitFor(() => Stored(committed, interim), "Checkpoint a composition before the normal cancellation route.");
        Finish(committed);
        await WaitFor(() => !memo.InputInProgress && Stored(committed), "Completion after the input service cancels must keep the confirmed body.");
        Start(committed + " ㅇ");
        Finish(committed + " 업");
        Start(committed + " 업무");
        Finish(continued);
        await WaitFor(() => Stored(continued), "An immediate next composition must preserve each resolved edit.");

        Start(interrupted);
        var lost = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, editor, note)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent };
        editor.RaiseEvent(lost);
        await WaitFor(() => editor.IsReadOnly && Stored(continued, interrupted),
            "Focus loss without a completion event must expose recovery without committing the interim text.");
        Click("조합 중 입력 버리기");
        Check(!editor.IsReadOnly && editor.Text == continued && Stored(continued),
            "Discard after focus loss must clear only the unconfirmed recovery and resume editing.");

        await CheckSelectedMemoCancellation(app, controller, store);
        Start(interrupted);
        await WaitFor(() => Stored(continued, interrupted), "Leave a separate checkpoint for the next real process.");
        Check(!controller.SaveGuestMemoViews() && editor.Text == interrupted && Stored(continued, interrupted),
            "Transitions during ongoing input keep both durable copies without forcing a commit.");
        Console.WriteLine("PASS synthetic WPF composition debounce, write failure and retry, cancel, successive completion, focus loss and transition guard.");
    }

    private static async Task CheckSelectedMemoCancellation(Application app, HabitApp controller, GuestMemoStore store)
    {
        const string id = "selection-cancel-fixture";
        const string prefix = "회의 기록 ";
        const string initial = prefix + "abc";
        const string interim = prefix + "ㅎ";
        const string ordinary = prefix + "xyz";
        controller.OpenMemoWindow(new(id, true));
        var note = FindGuestMemoWindow(app, id)!;
        var memo = (NativeGuestMemo)((ContentControl)note.Content).Content;
        var editor = GuestMemoEditor(note);
        // Leave the pre-composition edit pending when selection replacement starts.
        editor.Text = initial;
        editor.Select(prefix.Length, 3);
        RaiseMemoComposition(editor, TextCompositionManager.PreviewTextInputStartEvent, "ㅎ");
        editor.Text = interim;
        await WaitFor(() =>
        {
            var journal = store.ReadJournal();
            return journal.Notes.GetValueOrDefault(id)?.Content == initial &&
                journal.CompositionDrafts.GetValueOrDefault(id) == new GuestMemoComposition(initial, interim);
        }, "Selection replacement must checkpoint the existing edit separately from the in-progress input.");
        RaiseMemoComposition(editor, TextCompositionManager.PreviewTextInputUpdateEvent);
        // Apply the deletion after the preview route, the same ordering used by the TextBox.
        editor.Text = prefix;
        await WaitFor(() => !memo.InputInProgress && store.Read().GetValueOrDefault(id)?.Content == prefix &&
            !store.ReadJournal().CompositionDrafts.ContainsKey(id),
            "An empty update must resolve selection replacement without committing its provisional syllable.");
        editor.Text = ordinary;
        await WaitFor(() => store.Read()[id].Content == ordinary, "Ordinary input must autosave after cancellation.");
        note.RequestClose();
        await WaitFor(() => !note.IsVisible, "Normal caption close must work immediately after resumed typing.");
        Console.WriteLine("PASS empty IME update after replacing a selection resumes ordinary input, autosave and caption close.");
    }

    private static ProPigWindow? FindGuestMemoWindow(Application app, string id) =>
        app.Windows.OfType<ProPigWindow>().SingleOrDefault(window =>
            window.Content is ContentControl { Content: NativeGuestMemo memo } && memo.NoteId == id);

    private static TextBox GuestMemoEditor(ProPigWindow window)
    {
        window.UpdateLayout();
        return Visuals<TextBox>(window).Single(box => AutomationProperties.GetName(box) == "메모 내용");
    }

    private static async Task CheckGuestMemoRecoveryRows(Application app, HabitApp controller, string phase, string directory,
        Func<string?> copiedText)
    {
        const string recover = "recovery-only-restore";
        const string discard = "recovery-only-discard";
        const string existing = "recovery-of-existing";
        const string existingBody = "이미 저장된 메모";
        const string recoverText = "하";
        const string discardText = "ㄱ";
        const string existingInterim = existingBody + " ㄴ";
        var store = new GuestMemoStore(directory);
        var layout = new WidgetLayoutStore(directory, null);
        string[] ids = [recover, discard, existing];
        bool StoredAll()
        {
            var journal = store.ReadJournal();
            return journal.Notes.Count == 1 && journal.Notes.GetValueOrDefault(existing)?.Content == existingBody &&
                journal.CompositionDrafts.Count == 3 &&
                journal.CompositionDrafts.GetValueOrDefault(recover) == new GuestMemoComposition("", recoverText) &&
                journal.CompositionDrafts.GetValueOrDefault(discard) == new GuestMemoComposition("", discardText) &&
                journal.CompositionDrafts.GetValueOrDefault(existing) == new GuestMemoComposition(existingBody, existingInterim);
        }
        if (phase == "native-memo-orphans-defer")
        {
            Check(StoredAll(), "The second process must see both new checkpoints and the existing memo.");
            foreach (var id in ids)
            {
                var window = FindGuestMemoWindow(app, id);
                Check(window is { IsVisible: true }, "Saved window layout must restore the editor automatically.");
                var editor = GuestMemoEditor(window!);
                Check(editor.IsReadOnly && editor.Text == (id == existing ? existingBody : ""),
                    "Restored editors must keep provisional text out of the confirmed body.");
                window!.RequestClose();
                await WaitFor(() => !window.IsVisible, "Caption close must let the user defer the recovery decision.");
            }
            Check(StoredAll() && !layout.ReadOrUpdate().MemosToRestore(null).Any(),
                "Closing must retire the placements and keep all pending recovery records.");
            Console.WriteLine("PASS second process auto-restores the recovery editors and closes them without resolving the drafts.");
            return;
        }

        Check(ids.All(id => FindGuestMemoWindow(app, id) == null), "No detached memo should be active at startup in this phase.");
        controller.ActivatePanel("memo");
        var launcher = app.Windows.OfType<ProPigWindow>().Single(window => window.SurfaceName == "빠른 메모");
        Button[] Rows(string id)
        {
            launcher.UpdateLayout();
            return Visuals<Button>(launcher).Where(row => Equals(row.Tag, "open/" + id)).ToArray();
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button RecoveryButton(ProPigWindow window, string label) =>
            Visuals<Button>(window).Single(button => Equals(button.Content, label) && button.IsVisible);
        void CheckRows()
        {
            foreach (var id in ids)
            {
                var row = Rows(id).Single();
                var expected = id == existing ? existingBody + " 열기" : "확정하지 못한 새 메모 · 복구 열기";
                Check(AutomationProperties.GetName(row) == expected, "Unconfirmed new memos need a dedicated row and existing notes must not be duplicated.");
            }
            Check(!Visuals<TextBlock>(launcher).Any(label => label.Text is recoverText or discardText or existingInterim),
                "The launcher must not expose the provisional text as a note body.");
        }
        if (phase == "native-memo-orphans-seed")
        {
            foreach (var (id, text, interim) in new[] { (recover, "", recoverText), (discard, "", discardText), (existing, existingBody, existingInterim) })
            {
                controller.OpenMemoWindow(new(id, true));
                var editor = GuestMemoEditor(FindGuestMemoWindow(app, id)!);
                editor.Text = text;
                RaiseMemoComposition(editor, TextCompositionManager.PreviewTextInputStartEvent, interim);
                editor.Text = interim;
            }
            await WaitFor(StoredAll, "Checkpoints must persist with or without a confirmed body.");
            CheckRows();
            launcher.RequestClose();
            Console.WriteLine("PASS first process checkpoints new provisional-only notes and publishes recovery rows in the open list.");
            return;
        }

        Check(StoredAll(), "The third process must keep all deferred drafts without open placements.");
        CheckRows();
        var search = Visuals<TextBox>(launcher).Single(box => AutomationProperties.GetName(box) == "메모 검색");
        search.Text = discardText;
        Check(Rows(discard).Length == 0, "The provisional text must not be used for list search.");
        search.Clear();
        Click(Rows(recover).Single());
        var recovered = FindGuestMemoWindow(app, recover)!;
        var recoveredEditor = GuestMemoEditor(recovered);
        Check(recoveredEditor.IsReadOnly && recoveredEditor.Text == "", "The recovery-only row must open the original ID with an empty committed body.");
        Click(RecoveryButton(recovered, "조합 중 입력 복사"));
        Check(copiedText() == recoverText && StoredAll(), "The copy action must deliver the selected draft without committing it.");
        Click(RecoveryButton(recovered, "조합 중 입력 복구"));
        var restored = store.ReadJournal();
        Check(restored.Notes[recover].Content == recoverText && !restored.CompositionDrafts.ContainsKey(recover) &&
            AutomationProperties.GetName(Rows(recover).Single()) == recoverText + " 열기",
            "Explicit recovery must convert the same ID to a normal row without duplicating it.");

        Click(Rows(discard).Single());
        var discarded = FindGuestMemoWindow(app, discard)!;
        Check(GuestMemoEditor(discarded).IsReadOnly, "Discard must operate on the matching recovery editor.");
        Click(RecoveryButton(discarded, "조합 중 입력 버리기"));
        var remaining = store.ReadJournal();
        Check(!remaining.Notes.ContainsKey(discard) && !remaining.CompositionDrafts.ContainsKey(discard) &&
            Rows(discard).Length == 0 && Rows(existing).Length == 1 && remaining.CompositionDrafts.ContainsKey(existing),
            "Discard must remove the recovery row immediately and leave other memos intact.");
        Console.WriteLine("PASS third process opens deferred drafts by their original IDs from the list, copies via a fixture sink and refreshes on recover or discard.");
    }
}
