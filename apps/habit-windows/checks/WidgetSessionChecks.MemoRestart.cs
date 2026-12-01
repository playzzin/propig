using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static async Task CheckMemoRestart(Application app, HabitApp controller, string phase, string directory)
    {
        var closed = new MemoWindowTarget("shopping", false);
        var kept = new MemoWindowTarget("meeting", true);
        var evidence = Path.Combine(directory, "memo-restart-bounds.json");
        var store = new WidgetLayoutStore(directory, null);
        ProPigWindow[] Notes() => app.Windows.OfType<ProPigWindow>().Where(window =>
            window.IsVisible && window.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal)).ToArray();
        ProPigWindow? Find(MemoWindowTarget target) => Notes().SingleOrDefault(window =>
            Visuals<WebView2>(window).Any(web => web.IsVisible && web.CoreWebView2?.Source ==
                FirebaseHabits.WebOrigin + "/propig/desktop/memo" + target.Query));
        static int[] Bounds(Window window)
        {
            Check(GetWindowRect(new WindowInteropHelper(window).Handle, out var rect), "The memo must have a physical window.");
            return [rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top];
        }
        static void Invoke(Button button) =>
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        void ExitFromMenu()
        {
            controller.ActivatePanel("main");
            app.MainWindow.UpdateLayout();
            var menu = Visuals<Menu>(app.MainWindow).Single(control => control.IsVisible);
            var exit = ((MenuItem)menu.Items[0]).Items.OfType<MenuItem>().Single(item => Equals(item.Header, "그뚠뎃 종료"));
            exit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, exit));
        }
        if (phase == "memo-prepare")
        {
            controller.OpenMemoWindow(closed);
            controller.OpenMemoWindow(kept);
            await WaitFor(() => Find(closed) != null && Find(kept) != null, "Both distinct note URLs must be connected.");
            var first = Find(closed)!;
            var second = Find(kept)!;
            var work = second.MonitorWorkArea();
            first.Left = work.Left + 30; first.Top = work.Top + 45; first.Width = 300; first.Height = 245;
            second.Left = work.Left + 155; second.Top = work.Top + 105; second.Width = 348; second.Height = 268;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var firstBounds = Bounds(first);
            var keptBounds = Bounds(second);
            Check(!firstBounds.SequenceEqual(keptBounds), "The two notes should have distinct screen rectangles.");
            var editor = Visuals<WebView2>(first).Single().CoreWebView2;
            await editor.ExecuteScriptAsync("document.querySelector('textarea').value = '장보기 목록'; window.blockSave = true");
            Invoke(NamedButton(first, "닫기"));
            await WaitFor(() => Visuals<Button>(first).Any(button => button.IsVisible && Equals(button.Content, "저장 후 닫기 다시 시도")),
                "A pending save must keep the first note open.");
            Check(MemoWindowTarget.ToRestore(store.ReadOrUpdate(), FixtureUid).ToHashSet().SetEquals([closed, kept]),
                "A blocked close must keep both notes in the restart set.");
            await editor.ExecuteScriptAsync("window.blockSave = false");
            var firstLabel = first.SurfaceName;
            Invoke(NamedButton(first, "닫기"));
            await WaitFor(() => !first.IsVisible, "The first note must close after saving.");
            controller.ActivatePanel("main");
            app.MainWindow.UpdateLayout();
            var undo = NamedButton(app.MainWindow, firstLabel + " 다시 열기");
            Invoke(undo);
            await WaitFor(() => Find(closed) != null, "Undo should reopen the same note ID.");
            var reopened = Find(closed)!;
            Check(Bounds(reopened).SequenceEqual(firstBounds) && Find(kept) == second && Notes().Length == 2,
                "Undo must preserve both windows and restore the closed one's rectangle.");
            var text = await Visuals<WebView2>(reopened).Single().CoreWebView2.ExecuteScriptAsync("document.querySelector('textarea').value");
            Check(JsonSerializer.Deserialize<string>(text) == "장보기 목록", "Undo should show the saved memo text.");
            Invoke(NamedButton(reopened, "닫기"));
            await WaitFor(() => !reopened.IsVisible, "The reopened note should close from its own caption.");
            Check(MemoWindowTarget.ToRestore(store.ReadOrUpdate(), FixtureUid).SequenceEqual([kept]),
                "Only the second note should be registered before exit.");
            File.WriteAllText(evidence, JsonSerializer.Serialize(keptBounds));
            Console.WriteLine($"PASS process {Environment.ProcessId}: undo {closed.Id} at [{string.Join(", ", firstBounds)}]; closed it again; leaving {kept.Id} at [{string.Join(", ", keptBounds)}].");
        }
        else
        {
            await WaitFor(() => Find(kept) != null, "App startup must open the correct account's remaining note, including its new-draft flag.");
            var expected = JsonSerializer.Deserialize<int[]>(File.ReadAllText(evidence))!;
            var actual = Bounds(Find(kept)!);
            Check(Notes().Length == 1 && actual.SequenceEqual(expected),
                $"Expected only {kept.Id} at [{string.Join(", ", expected)}], observed {Notes().Length} notes, bounds [{string.Join(", ", actual)}].");
            var layout = store.ReadOrUpdate();
            Check(!MemoWindowTarget.ToRestore(layout, "other-account").Any() &&
                MemoWindowTarget.ToRestore(layout, FixtureUid).SequenceEqual([kept]),
                "Restart state must be isolated by account.");
            Console.WriteLine($"PASS new process {Environment.ProcessId}: only {kept.Id} restored at [{string.Join(", ", actual)}].");
        }
        ExitFromMenu();
    }
}
