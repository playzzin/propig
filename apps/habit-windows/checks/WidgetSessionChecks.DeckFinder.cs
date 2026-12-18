using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static async Task ExerciseDeckFinder(ProPigWindow window, GeuttunDeckStore store, WidgetLayoutStore layout,
        string shopping, string tools)
    {
        var deck = window.CurrentDeck!;
        var keys = (UniformGrid)deck.FindName("Keys");
        var popup = (Popup)deck.FindName("FinderPopup");
        Button Find(string name) => (Button)deck.FindName(name);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        static T Field<T>(DeckFinder finder, string id) => (T)finder.FindName(id);
        static bool Send(UIElement control, Key key, ModifierKeys modifiers = ModifierKeys.None) =>
            GeuttunDeckInspectorChecks.SendKey(control, key, modifiers);
        async Task<DeckFinder> Open(bool keyboard = false)
        {
            if (keyboard)
            {
                var key = keys.Children.OfType<Button>().First(b => b.IsVisible);
                key.Focus();
                Check(Send(key, Key.K, ModifierKeys.Control), "Ctrl+K is scoped to the deck.");
            }
            else Click(Find("FindKey"));
            await Idle();
            Check(popup.IsOpen && popup.Child is DeckFinder && deck.IsXLDropDownOpen, "Finder must open.");
            return (DeckFinder)popup.Child;
        }
        async Task Style(string code)
        {
            Click(Find("DeckTools"));
            await Idle();
            var menu = window.XlCharacterPicker!;
            Click(Visuals<Button>(menu.Child).Single(b => AutomationProperties.GetAutomationId(b) == "DeckStyle-" + code));
            menu.IsOpen = false;
            await Idle();
        }
        var profile = store.ActiveProfile(store.Read());
        store.SelectPage(tools);
        var memo = new GeuttunDeckKey("회의 준비", "next-page", "", "#334A72", "note");
        store.SetKey(tools, 4, memo);
        store.SetKey(tools, 7, new("자료 보관", "next-page", "", "#2D727E", "folder"));
        var folder = store.CreateGroup(profile, tools, new Dictionary<int, GeuttunDeckKey?> { [4] = memo })
            .Pages.Single(p => p.IsGroup);
        store.SetKey(tools, 10, new("다시 연결할 키", "none", "", "#386A82", "grid"));
        var launcher = store.LinkedLauncher;
        var connected = launcher.Add(0, null, "업무 시작", [new LauncherItem("샘플", "web", "https://example.invalid/")]);
        store.SetKey(tools, 12, new("업무 시작", "launcher-group", launcher.GroupChoices().Single().Target, "#68518C", "app"));
        launcher.Remove(connected.Revision, connected.Groups.Single().Id);
        store.SelectPage(shopping);
        deck.ReloadProfiles();
        await Idle();
        var before = File.ReadAllBytes(store.FilePath);
        await Style("gather");
        var shown = keys.Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
        Check(layout.ReadOrUpdate().Placement("geuttun-xl").Window.Deck is { Gather: true, MuteClicks: true } &&
            shown.Length == 10 && shown[0] == keys.Children[2] && shown[^1] == keys.Children[19] &&
            before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Gather changes the view, not the slots or account.");
        Check(Visuals<Viewbox>(keys).Count(v => v.IsVisible && AutomationProperties.GetAutomationId(v) == "DeckAddHere") == 1,
            "One add target after the last key.");
        var wide = keys.Columns;
        var original = window.Width;
        GeuttunDeckEditorFlowChecks.Capture(window, "deck-gather.png");
        window.Width = 374;
        await Idle();
        Check(Find("FindKey").IsVisible && Find("Edit").IsVisible && keys.Columns < wide && keys.Columns >= 2 &&
            keys.Rows * keys.Columns >= shown.Length && keys.ActualWidth <= window.ActualWidth,
            $"Gather reflows inside a narrow window. Columns {wide} -> {keys.Columns}.");
        GeuttunDeckEditorFlowChecks.Capture(window, "deck-gather-narrow.png");
        var finder = await Open(true);
        var query = Field<TextBox>(finder, "Query");
        var results = Field<ListBox>(finder, "Results");
        Check(Send(query, Key.Down) && results.SelectedIndex == 1 && Send(query, Key.Up) && results.SelectedIndex == 0,
            "Navigate results without leaving the search field.");
        _ = GeuttunDeckInspectorChecks.SendKey(query, Key.Enter, imeProcessed: true);
        Check(popup.IsOpen, "IME composition cannot activate a match.");
        query.Text = "ㅈㄱ";
        await Idle();
        Check(results.Items.OfType<DeckMatch>().Any(r => r.Title == "중고 거래"), "Korean initials across spaces.");
        query.Text = "쇼핑 #17";
        Check(results.Items.Count == 1 && results.SelectedItem is DeckMatch { Slot: 16, Title: "중고 거래" },
            "Page term plus real key number, regardless of packed position.");
        query.Text = "검색 결과 없음";
        Check(results.Items.Count == 0 && !Field<Button>(finder, "Locate").IsEnabled, "Empty results cannot reuse a prior match.");
        Click(Field<Button>(finder, "ResetFilter"));
        Click(Field<Button>(finder, "Review"));
        await Idle();
        Check(results.Items.OfType<DeckMatch>().Any(m => m.Title == "다시 연결할 키" && m.CanEdit) &&
            results.Items.OfType<DeckMatch>().Any(m => m.Title == "업무 시작" && m.Warning == "실행 그룹 연결 끊김" && m.CanEdit) &&
            results.Items.OfType<DeckMatch>().All(m => m.NeedsReview), "Review filter isolates keys with issues.");
        GeuttunDeckEditorFlowChecks.Capture(finder, "deck-review.png");
        Check(Send(query, Key.Escape), "Escape dismisses the finder.");
        await Idle();
        Check(!popup.IsOpen && before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Preview and Esc are read-only.");
        window.Width = original;
        await Idle();
        Click(shown[^1]);
        await Idle();
        Check(deck.QuickAdd?.IsOpen == true && before.SequenceEqual(File.ReadAllBytes(store.FilePath)),
            "The plus tile opens quick add without creating an empty key.");
        Click(Visuals<Button>(deck.QuickAdd!.Child).Single(b => AutomationProperties.GetAutomationId(b) == "DeckQuickEditor"));
        await Idle();
        Check(deck.IsEditing && keys.Columns == 8 && keys.Rows == 4 && keys.Children.OfType<Button>().All(b => b.IsVisible) &&
            GeuttunDeckView.GetInspectorSelected(keys.Children[19]) && before.SequenceEqual(File.ReadAllBytes(store.FilePath)),
            "Add opens the real free slot on the device grid without committing a placeholder.");
        Click(Find("Edit"));
        await Idle();
        Check(!deck.IsEditing && keys.Children.OfType<Button>().Count(b => b.IsVisible) == shown.Length, "Return to gather.");
        finder = await Open();
        query = Field<TextBox>(finder, "Query");
        results = Field<ListBox>(finder, "Results");
        await Idle();
        GeuttunDeckEditorFlowChecks.Capture(finder, "deck-finder.png");
        query.Text = "홈";
        await Idle();
        GeuttunDeckEditorFlowChecks.Capture(finder, "deck-finder-home.png");
        query.Clear();
        Click(Field<Button>(finder, "PageFilter"));
        Check(results.Items.Count == GeuttunDeckStore.VisiblePages(store.Read()).Count &&
            results.Items.OfType<DeckMatch>().All(m => m.Key == null && m.PageId != folder.Id),
            "Page filter excludes internal group pages.");
        Click(Field<Button>(finder, "Everything"));
        query.Text = "ㅎㅇㅈㅂ";
        Check(results.SelectedItem is DeckMatch match && match.PageId == folder.Id &&
            results.Items.OfType<DeckMatch>().Any(r => r.Key?.Action == "group"),
            "Initials find both the key and its auto-named folder, with the key first.");
        Check(Send(query, Key.Enter), "Enter locates the selected key.");
        await Idle();
        Check(!popup.IsOpen && store.Read().ActivePageId == folder.Id && keys.Children[1].IsKeyboardFocused && !deck.IsEditing,
            "Enter never executes the matched next-page action.");
        var stale = Field<Button>(finder, "Change");
        finder = await Open();
        Click(stale);
        Check(popup.IsOpen && !deck.IsEditing, "Dismissed results cannot change the current search.");
        query = Field<TextBox>(finder, "Query");
        query.Text = "중고거래";
        Check(Send(query, Key.F2), "F2 opens the original slot in the editor.");
        await Idle();
        Check(deck.IsEditing && store.Read().ActivePageId == shopping && keys.Columns == 8 &&
            GeuttunDeckView.GetInspectorSelected(keys.Children[16]), "Editing uses original slot 17.");
        Click(Find("Edit"));
        await Idle();
        finder = await Open();
        Field<TextBox>(finder, "Query").Text = "자료 보관";
        store.SetKey(tools, 7, new("변경된 자료", "next-page", "", "#2D727E", "folder"));
        Click(Field<Button>(finder, "Change"));
        await Idle();
        Check(!deck.IsEditing && store.Read().ActivePageId == shopping &&
            store.Read().Pages.Single(p => p.Id == tools).Keys[7].Title == "변경된 자료",
            "A stale search cannot switch page, dispatch or edit a replacement key.");
        await Style("icons");
        Check(layout.ReadOrUpdate().Placement("geuttun-xl").Window.Deck is { Gather: false, MuteClicks: true } &&
            keys.Children.OfType<Button>().All(b => b.IsVisible), "Leaving gather retains the selected edge.");
        var picker = (Popup)deck.FindName("GridPicker");
        Click(Find("ModelPitch"));
        await Idle();
        Check(picker.IsOpen, "The run toolbar opens the grid menu.");
        GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)picker.Child, "deck-display.png");
        var gather = Visuals<Button>(picker.Child).Single(b => AutomationProperties.GetAutomationId(b) == "DeckStyle-gather");
        before = File.ReadAllBytes(store.FilePath);
        Click(gather);
        await Idle();
        Check(!picker.IsOpen && layout.ReadOrUpdate().Placement("geuttun-xl").Window.Deck is { Gather: true, MuteClicks: true } &&
            before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Toolbar and character use the same presentation preference.");
        await Style("icons");
        Click(gather);
        Check(layout.ReadOrUpdate().Placement("geuttun-xl").Window.Deck is { Gather: false }, "Closed picker cannot change the view.");

        store.SetGrid(profile, new GeuttunDeckGrid(10, 5), false);
        store.SetKey(tools, 49, memo with { Title = "보관한 키" });
        store.SetGrid(profile, GeuttunDeckGrid.Default);
        deck.ReloadProfiles();
        await Idle();
        before = File.ReadAllBytes(store.FilePath);
        finder = await Open();
        query = Field<TextBox>(finder, "Query");
        query.Text = "#50";
        Check(Field<ListBox>(finder, "Results").SelectedItem is DeckMatch { Hidden: true, CanEdit: false } &&
            Send(query, Key.F2) && popup.IsOpen && Send(query, Key.Enter), "A key outside the current grid cannot be edited.");
        await Idle();
        Check(picker.IsOpen && !deck.IsEditing && before.SequenceEqual(File.ReadAllBytes(store.FilePath)),
            "An out-of-grid result offers the array chooser without changing the page, grid or key.");
        picker.IsOpen = false;
        Console.WriteLine("PASS Deck gather: responsive width, original slot identity, empty position, edit and restore without key writes.");
        Console.WriteLine("PASS Deck finder: Hangul, original number, groups, review, keyboard, stale targets and read-only cancellation.");
    }
}
