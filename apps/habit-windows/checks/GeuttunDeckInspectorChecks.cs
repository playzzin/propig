using System.IO;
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
        var view = new GeuttunDeckView(store, () => true, _ => runs++, new GeuttunDeckLauncher(start: _ => runs++))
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
            Check(!view.IsEditing && !panel.IsVisible, "A wide XL hides the inspector outside edit mode.");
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
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Press(Slot(8));
            Check(Selected(7) && Title().Text == "보존할 초안" && SavedKey(7) == changed, "Cancel keeps the selection and draft.");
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
            Check(Selected(8) && Title().Text == "새 키" && SavedKey(8) == null, "Save-and-next keeps an invalid draft in place.");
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
            SendKey(finder, Key.Enter);
            SendKey(finder, Key.Escape);
            Check(finder.IsKeyboardFocused && finder.Text == "시계" && Selected(18) && SavedKey(18) == null && runs == 0,
                "Enter and Escape during Korean composition leave search, draft and selection alone.");
            finder.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.TextInputEvent });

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
            Check(view.IsEditing && !panel.IsVisible, "Shrinking below the threshold hides the panel.");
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
            view.ReloadProfiles();
            Pump();
            Check(!Selected(7) && Title().Text == "외부 전환 초안" && ((TextBlock)view.FindName("InspectorNotice")).IsVisible,
                "An external page change detaches the draft and keeps it visible for recovery.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Press(Slot(7));
            Check(!Selected(7) && Title().Text == "외부 전환 초안" && SavedKey(7) == external,
                "A draft from the previous page cannot save into either page after the active page changes.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            Press(Slot(7));
            Check(Selected(7) && Title().Text == onSecond.Title, "Discard releases the stale draft and selects the current page's key.");
            Press(ById<Button>(view, "GeuttunXLPage-" + first));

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
            ProPigWindow? narrowDialog = null;
            var operation = Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                narrowDialog = host.OwnedWindows.OfType<ProPigWindow>().SingleOrDefault(w => w.IsVisible);
                narrowDialog?.Close();
            }, DispatcherPriority.ContextIdle);
            Press(Slot(7));
            Pump();
            Check(!panel.IsVisible && operation.Status == DispatcherOperationStatus.Completed && narrowDialog?.Title.Contains("8번 키") == true &&
                SavedKey(7) == external && choices.Count == 0 && runs == 0, "A narrow XL opens the existing modal and never executes the key while editing.");

            Console.WriteLine("PASS XL inspector: wide panel, narrow modal, exact saves, draft choices, keyboard and Korean IME, page/profile selection, resize and no action execution.");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(true);
        }
    }

    private static bool SendKey(UIElement source, Key key)
    {
        var presentation = PresentationSource.FromVisual(source);
        KeyEventArgs Event(RoutedEvent route) =>
            new(Keyboard.PrimaryDevice, presentation, Environment.TickCount, key) { RoutedEvent = route, Source = source };
        var preview = Event(Keyboard.PreviewKeyDownEvent);
        source.RaiseEvent(preview);
        if (preview.Handled) return true;
        var bubble = Event(Keyboard.KeyDownEvent);
        source.RaiseEvent(bubble);
        return bubble.Handled;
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

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
