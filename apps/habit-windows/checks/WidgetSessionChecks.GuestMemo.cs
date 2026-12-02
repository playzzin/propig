using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    internal static void RunNativeGuestMemos()
    {
        var profile = Directory.CreateTempSubdirectory("propig-native-guest-memo-").FullName;
        foreach (var phase in new[] { "native-memo-prepare", "native-memo-restore" })
            DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live {phase} \"{profile}\"");
    }

    private sealed record GuestMemoEvidence(string Id, int[] Bounds);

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
}
