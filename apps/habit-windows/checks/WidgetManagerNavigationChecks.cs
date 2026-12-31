using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class WidgetManagerNavigationChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-manager-navigation"])
            Run();
        else if (args is ["--widget-manager-navigation-child"])
            DesktopLayerChecks.RunSta(CheckOnDesktop);
        else return false;
        return true;
    }

    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--widget-manager-navigation-child");

    private static void CheckOnDesktop()
    {
        Need(DesktopLayerChecks.OnFixtureDesktop(), "Manager UI checks require an unswitched fixture desktop.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        var themeResources = new WidgetThemeResources(app);
        var catalog = LegacyWidgetFixtures.Catalog.Listed.ToArray();
        var expectedIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "todo-planner", "memo-workspace", "sticky-notes", "habit-daily", "quick-launcher",
            "system", "clock", "usage", "geuttun-xl", "calculator", "bookmarks"
        };
        Need(catalog.Length == expectedIds.Count && expectedIds.SetEquals(catalog.Select(entry => entry.Id)) &&
            catalog.All(entry => !entry.OpensInMainWindow), "Exercise all current catalog tools without duplicates or retired entries.");
        var note = new WidgetEntry("memo/fixture", "개별 메모", DesktopSurface.Memo);
        const string noteTitle = "회의 준비";
        var entries = new List<WidgetEntry>(catalog) { note };
        var states = catalog.Select((entry, i) => (entry, status: i % 4)).ToDictionary(pair => pair.entry, pair => pair.status);
        states[note] = 1;
        string? account = "fixture";
        var opens = new List<string>();
        var settings = new List<string>();
        var recoveries = new List<string>();
        var closes = new List<string>();
        var expanded = new List<string>();
        var appearanceText = new TextBox();
        var manager = new WidgetManager(() => entries, entry => states[entry] != 0, entry => states[entry] == 2,
            entry => entry.CanOpen(account), entry => opens.Add(entry.Id), entry => closes.Add(entry.Id), _ => false, _ => { },
            entry => settings.Add(entry.Id), entry => states[entry] == 3, entry => expanded.Add(entry.Id), () => { }, _ => { },
            entry => entry == note ? noteTitle : entry.Label, _ => null, entry => entry == note ? "이 PC에만 저장됨" : null,
            entry => recoveries.Add(entry.Id), () => ("모두 접기", true), () => { }, () => ("모두 숨기기", true, "테스트"),
            () => { }, () => { }, _ => { }, appearanceText);
        var window = new Window { Width = 382, Height = 530, Content = manager, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.Activate();
            Pump(window);
            var list = Element<ListBox>(manager, "WidgetManagerResults");
            var query = Element<TextBox>(manager, "WidgetManagerSearch");
            var scope = Element<Button>(manager, "WidgetManagerSearchScope");
            var count = Element<TextBlock>(manager, "WidgetManagerCount");
            var filters = Visuals<RadioButton>(manager).Where(button => button.GroupName == "WidgetView").ToArray();
            var openOnly = Visuals<CheckBox>(manager).Single(box => Equals(box.Content, "열린 위젯만"));
            ListBoxItem? Selected() => list.SelectedItem as ListBoxItem;
            WidgetEntry? SelectedEntry() => Selected()?.Tag as WidgetEntry;
            WidgetEntry[] Visible() => list.Items.OfType<ListBoxItem>().Where(row => row.Visibility == Visibility.Visible)
                .Select(row => row.Tag).OfType<WidgetEntry>().ToArray();
            void FocusSearch() { query.Focus(); Need(query.IsKeyboardFocused, "Search has keyboard focus."); }

            // Normal typing preserves the selected catalog. Widening is an explicit, reversible operation.
            filters.Single(r => Equals(r.Content, "앱 창")).IsChecked = true;
            query.Text = "RAM";
            Need(Visible().Length == 0 && scope.IsVisible && count.Text == "검색 결과 0개", "A web-tab search still respects its tab.");
            Press(scope);
            Need(Visible().Single().Id == "system" && query.Text == "RAM", "A single click widens without rewriting the search.");
            Press(scope);
            Need(Visible().Length == 0, "Return to the previous category and preserve the query.");
            foreach (var entry in catalog)
            {
                Need(Send(query, Key.F, ModifierKeys.Control) && query.IsKeyboardFocused &&
                    query.SelectionLength == query.Text.Length, "Ctrl+F focuses and selects the current query.");
                query.Text = entry.Label;
                Need(SelectedEntry() == entry, "An exact name wins across categories: " + entry.Id);
                Need(Send(query, Key.Down) && Selected()!.IsKeyboardFocused, "Down focuses a real visible result: " + entry.Id);
                var row = Selected()!;
                Pump(window);
                var action = Element<Button>(row, "WidgetManagerOpen-" + entry.Id);
                var gear = Element<Button>(row, "WidgetManagerSettings-" + entry.Id);
                string expected = states[entry] switch { 0 => "열기", 2 => "다시 표시", _ => "창 찾기" };
                Need(Equals(action.Content, expected) && AutomationProperties.GetName(gear) == entry.Label + " 설정" &&
                    AutomationProperties.GetAcceleratorKey(gear) == "Alt+Enter", "Open/find/restore and accessible settings: " + entry.Id);
                var openBefore = opens.Count;
                Need(Send(row, Key.Enter) && opens.Count == openBefore + 1 && opens[^1] == entry.Id, "Enter activates exactly one row.");
                var before = settings.Count;
                Need(Send(row, Key.Enter, ModifierKeys.Alt) && settings.Count == before + 1 && settings[^1] == entry.Id,
                    "Alt+Enter uses the row's settings action: " + entry.Id);
                var point = gear.TranslatePoint(new Point(gear.ActualWidth / 2, gear.ActualHeight / 2), window);
                var hit = window.InputHitTest(point) as DependencyObject;
                Need(gear.ActualWidth >= 28 && gear.ActualHeight >= 24 && hit != null && (hit == gear || gear.IsAncestorOf(hit)),
                    "The gear remains clickable at a narrow manager width: " + entry.Id);
                Press(gear);
                var more = Visuals<Button>(row).Single(button => Equals(button.Content, "⋯"));
                var settingItem = more.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "설정"));
                settingItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, settingItem));
                Need(settings.Count == before + 3 && settings.TakeLast(3).All(id => id == entry.Id) && opens.Count == openBefore + 1,
                    "Shortcut, direct gear and More must share one settings rule.");
                Need(!Send(row, Key.Enter, ModifierKeys.Alt | ModifierKeys.Control) && settings.Count == before + 3 &&
                    opens.Count == openBefore + 1, "AltGr/extra modifiers cannot execute a manager action.");
            }

            var ordinary = opens.Count;
            FocusSearch();
            query.Text = "그뚠 런처";
            Need(!Send(query, Key.Enter, ModifierKeys.Alt) && query.IsKeyboardFocused, "Settings do not intercept an editing textbox.");
            Compose(query, TextCompositionManager.PreviewTextInputStartEvent);
            Send(query, Key.Down);
            Send(query, Key.Escape);
            Send(query, Key.Enter);
            Need(query.IsKeyboardFocused && query.Text == "그뚠 런처" && opens.Count == ordinary, "An active composition stays in search.");
            Compose(query, TextCompositionManager.PreviewTextInputEvent);
            query.Text = "그뚠 런처";
            Need(Send(query, Key.Enter) && Selected()!.IsKeyboardFocused && opens.Count == ordinary,
                "Committing/navigating a query must not open an application.");
            Need(Send(Selected()!, Key.Enter) && opens.Count == ordinary + 1 && opens[^1] == WidgetEntry.QuickLauncher.Id,
                "Only Enter in the result list activates the widget.");

            Send(Selected()!, Key.F, ModifierKeys.Control);
            query.Text = "no-match-in-catalog";
            Need(Selected() == null && Send(query, Key.Down) && query.IsKeyboardFocused && opens.Count == ordinary + 1,
                "An empty search result keeps focus and cannot fall through to an earlier action.");
            query.Text = "회의 준비";
            Need(SelectedEntry() == note && count.Text == "검색 결과 1개", "Detached memos remain searchable by their current title.");
            var noteRow = Selected()!;
            Send(query, Key.Down);
            Pump(window);
            var noteGear = Element<Button>(noteRow, "WidgetManagerSettings-" + note.Id);
            var noteAction = Element<Button>(noteRow, "WidgetManagerOpen-" + note.Id);
            Press(Visuals<Button>(noteRow).Single(b => Equals(b.Content, "이 PC에만 저장됨")));
            Press(noteGear);
            Need(recoveries.SequenceEqual([note.Id]) && settings[^1] == note.Id, "Memo settings and pending-save recovery target that instance.");
            var saved = settings.Count;
            var previousOpens = opens.Count;
            entries.Remove(note);
            // A queued click can race the normal manager refresh after a session transition.
            Press(noteGear); Press(noteAction);
            manager.Refresh(); Pump(window);
            Press(noteGear); Press(noteAction);
            Need(settings.Count == saved && opens.Count == previousOpens && Selected() == null,
                "A removed memo cannot dispatch before or after the refreshed visual tree.");

            states[WidgetEntry.ById("usage")!] = 0; // Signing out closes private windows.
            account = null;
            Send(query, Key.F, ModifierKeys.Control);
            query.Text = "AI 사용량";
            var restricted = Selected()!;
            list.ScrollIntoView(restricted); Pump(window);
            var restrictedGear = Element<Button>(restricted, "WidgetManagerSettings-usage");
            var login = Element<Button>(restricted, "WidgetManagerOpen-usage");
            Need(!restrictedGear.IsEnabled && Equals(login.Content, "로그인 후 열기"), "Unauthenticated private tools retain their entry point.");
            Send(restricted, Key.Enter, ModifierKeys.Alt); Press(restrictedGear);
            Need(settings.Count == saved, "Unavailable settings cannot run, even from an old click or a shortcut.");
            Send(restricted, Key.Enter);
            Need(opens.Count == previousOpens + 1 && opens[^1] == "usage", "The primary action still requests the normal login flow.");

            account = "fixture";
            var closed = catalog.First(tool => states[tool] == 0);
            query.Text = closed.Label;
            openOnly.IsChecked = true;
            manager.Refresh();
            Need(Visible().Length == 0 && Selected() == null, "Explicitly widening a search keeps the user's open-only filter.");
            openOnly.IsChecked = false;
            manager.Refresh();
            Need(SelectedEntry() == closed, "Removing the open-only filter restores the exact same match.");
            query.Clear();
            Need(Visible().All(entry => entry.IsFullScreenTool), "An empty broad query restores the original tab.");

            var foldedEntry = catalog.First(entry => states[entry] == 3);
            query.Text = foldedEntry.Label;
            var folded = Selected()!;
            Send(query, Key.Down);
            Pump(window);
            var expand = Visuals<Button>(folded).Single(b => Equals(b.Content, "펼치기"));
            var close = Visuals<Button>(folded).Single(b => Equals(b.Content, "닫기"));
            var beforeRowButtons = opens.Count;
            Send(expand, Key.Enter); Send(close, Key.Enter);
            Need(opens.Count == beforeRowButtons, "Enter on a row button cannot also dispatch the row's primary action.");
            // Include every button in the tab route. The independent theme suite also checks the
            // real main-window chrome, dynamic font and focus colors across offline restarts.
            window.Width = 360; window.Height = 300;
            var find = Element<Button>(folded, "WidgetManagerOpen-" + foldedEntry.Id);
            var gearInFolded = Element<Button>(folded, "WidgetManagerSettings-" + foldedEntry.Id);
            var moreInFolded = Visuals<Button>(folded).Single(b => Equals(b.Content, "⋯"));
            var route = new[] { find, close, expand, gearInFolded, moreInFolded };
            var viewport = Visuals<ScrollContentPresenter>(list).First();
            foreach (var palette in new[]
            {
                new WidgetSystemColors(Colors.Black, Colors.White, Colors.Black, Colors.Yellow, Colors.Black),
                new WidgetSystemColors(Colors.White, Colors.Black, Colors.White, Colors.Navy, Colors.White)
            })
            {
                themeResources.UpdateSystemColors(palette);
                list.ScrollIntoView(folded); Pump(window); find.Focus();
                for (int i = 0; i < route.Length; i++)
                {
                    if (i > 0) Need(route[i - 1].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)), "Tab moves to the next action.");
                    CheckFocus(route[i]);
                }
                Need(Send(moreInFolded, Key.Enter) && moreInFolded.ContextMenu is { IsOpen: true },
                    "More opens from the narrow high-contrast row by keyboard.");
                moreInFolded.ContextMenu!.IsOpen = false;
                moreInFolded.Focus();
                for (int i = route.Length - 1; i > 0; i--)
                {
                    Need(route[i].MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)), "Shift+Tab moves to the preceding action.");
                    CheckFocus(route[i - 1]);
                }
                void CheckFocus(Button button)
                {
                    window.UpdateLayout();
                    var bounds = button.TransformToAncestor(viewport).TransformBounds(new Rect(button.RenderSize));
                    var ring = (Border?)button.Template.FindName("FocusRing", button);
                    Need(button.IsKeyboardFocused && ring is { IsVisible: true } && ring.BorderThickness == new Thickness(2) &&
                        bounds.X >= -1 && bounds.Y >= -1 && bounds.Right <= viewport.ActualWidth + 1 && bounds.Bottom <= viewport.ActualHeight + 1,
                        $"The focused {AutomationProperties.GetName(button)} and its 2 DIP ring must fit inside the minimum-size viewport ({bounds}; {viewport.RenderSize}).");
                }
            }
            window.Width = 780; window.Height = 530;
            Pump(window);
            var line = Visuals<Button>(folded).Where(b => b.IsVisible && b.Content is "창 찾기" or "닫기" or "펼치기" or "⋯" ||
                b.IsVisible && AutomationProperties.GetAutomationId(b).StartsWith("WidgetManagerSettings-", StringComparison.Ordinal)).ToArray();
            Need(line.Length == 5 && line.Select(button => Math.Round(button.TranslatePoint(new Point(), folded).Y)).Distinct().Count() == 1,
                "All five actions fit on a single line in a wide folded row.");
            Need(expanded.SequenceEqual([foldedEntry.Id]) && closes.SequenceEqual([foldedEntry.Id]),
                "The expanded row and Close buttons remain separate from the default action.");
            var managerMenu = Visuals<Button>(manager).Single(b => Equals(b.Content, "더 보기 ▾"));
            var appearanceItem = managerMenu.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "테마·글꼴 설정…"));
            appearanceItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, appearanceItem)); Pump(window);
            appearanceText.Focus();
            Send(appearanceText, Key.F, ModifierKeys.Control); Send(appearanceText, Key.Enter, ModifierKeys.Alt);
            Need(appearanceText.IsKeyboardFocused && !query.IsVisible && settings.Count == saved,
                "Manager shortcuts do not steal keys from appearance options or their text editors.");
            Console.WriteLine($"PASS widget manager navigation: {catalog.Length} catalog types, closed/open/hidden/folded rows, scoped and global search, narrow hit targets, IME, guest, individual memo recovery and stale rows.");
        }
        finally { window.Close(); app.Shutdown(); }
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var descendant in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return descendant;
    }

    private static T Element<T>(DependencyObject root, string id) where T : DependencyObject =>
        Visuals<T>(root).Single(node => AutomationProperties.GetAutomationId(node) == id);
    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    private static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void Compose(TextBox query, RoutedEvent routed) =>
        query.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, query, ""))
            { RoutedEvent = routed });

    // WPF reads modifiers via GetKeyState. Only set the unswitched fixture thread's keyboard
    // state during this one routed event. No system input is generated or sent to another HWND.
    private static bool Send(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var previous = new byte[256];
        Need(GetKeyboardState(previous), "Read the fixture thread keyboard state.");
        var local = (byte[])previous.Clone();
        foreach (var (modifier, generic, left, right) in new[]
        {
            (ModifierKeys.Alt, 0x12, 0xA4, 0xA5), (ModifierKeys.Control, 0x11, 0xA2, 0xA3),
            (ModifierKeys.Shift, 0x10, 0xA0, 0xA1)
        })
        {
            local[generic] = local[left] = (byte)(modifiers.HasFlag(modifier) ? 0x80 : 0);
            local[right] = 0;
        }
        try
        {
            Need(SetKeyboardState(local) && Keyboard.Modifiers == modifiers, "Set only synthetic thread modifiers.");
            var ev = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(ev);
            if (!ev.Handled) { ev.RoutedEvent = Keyboard.KeyDownEvent; target.RaiseEvent(ev); }
            return ev.Handled;
        }
        finally { SetKeyboardState(previous); }
    }

    [DllImport("user32.dll")] private static extern bool GetKeyboardState([Out] byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);
    private static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
