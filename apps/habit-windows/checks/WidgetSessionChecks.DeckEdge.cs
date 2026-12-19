using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static async Task ExerciseDeckEdge(ProPigWindow window, string root, HabitApp controller, Action<ProPigWindow> escape)
    {
        var deck = window.CurrentDeck!;
        var original = window.Title;
        var layout = new WidgetLayoutStore(root, null);
        DesktopWidgetPlacement Placement() => layout.ReadOrUpdate().Placement("geuttun-xl");
        var store = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL);
        var home = store.Read().ActivePageId;
        var apps = store.AddPage("웹앱").ActivePageId;
        store.AddPage("웹앱 2");
        var shopping = store.AddPage("쇼핑").ActivePageId;
        var labels = new[] { "가격 비교", "관심 상품", "장보기", "할인", "주문", "배송", "쿠폰", "중고 거래", "후기" };
        var icons = new[] { "star", "note", "clock", "grid" };
        var colors = new[] { "#2D727E", "#68518C", "#366D54", "#975C34" };
        // Leave deliberate gaps. The fixture cannot launch external sites, even if pressed.
        for (var i = 0; i < labels.Length; i++)
            store.SetKey(shopping, i * 2 + 2, new(labels[i], "next-page", "", colors[i % 4], icons[i % 4]));
        store.SelectPage(home);
        deck.ReloadProfiles();
        var before = File.ReadAllBytes(store.FilePath);
        Button Control(string name) => (Button)deck.FindName(name);
        Button Id(DependencyObject parent, string id) =>
            Visuals<Button>(parent).Single(b => AutomationProperties.GetAutomationId(b) == id);
        static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        async Task<UIElement> Settings()
        {
            Press(Control("DeckTools"));
            await Idle();
            return window.XlCharacterPicker!.Child;
        }

        Check(window.Title == "그뚠뎃" && deck.FindName("ParkDeck") == null, "Unified title without edge parking.");
        var clicks = 0;
        deck.ClickFeedback = () => clicks++;
        var sound = GeuttunDeckClickSound.Click();
        Check(sound.Length == 1964 && sound.AsSpan(0,4).SequenceEqual("RIFF"u8) && sound.Skip(44).Any(x => x != 0),
            "The short PCM sound contains audio.");
        var profileRail = (DockPanel)deck.FindName("ProfileRail");
        Check(!profileRail.IsVisible && ((StackPanel)deck.FindName("ProfileChips")).Children.Count == 0 &&
            ((Grid)deck.FindName("XlPager")).Margin.Left == 0 &&
            ((UniformGrid)deck.FindName("PageChips")).Children.Count == GeuttunDeckStore.VisiblePages(store.Read()).Count,
            "With one profile the categories take the full header without a blank profile slot.");
        Press(Id(await Settings(), "DeckProfiles"));
        await Idle();
        var profiles = Control("ProfileMenu").ContextMenu;
        Check(profiles is { IsOpen: true, IsVisible: true } && profiles.PlacementTarget == Control("DeckTools") &&
            profiles.Items.OfType<MenuItem>().Any(m => Equals(m.Header, "프로필 추가…") && m.IsEnabled) &&
            profiles.Items.OfType<MenuItem>().Any(m => Equals(m.Header, "이전 배치 복원…")),
            "The visible quick settings button anchors profile management, including add and restore.");
        profiles!.IsOpen = false;
        await Idle();
        Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Browsing profiles never rewrites the only profile.");
        Console.WriteLine("PASS One profile leaves the header to categories and keeps add and restore in quick settings.");
        var settings = await Settings();
        foreach (string id in new[] { "DeckScreens", "DeckOpenLauncher", "DeckProfiles", "DeckAllSettings" })
            Check(Id(settings, id) is { IsVisible: true, ActualHeight: >= 40 }, "Reachable quick setting " + id);
        GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)settings, "deck-quick-settings.png");
        Press(Id(settings, "DeckStyle-classic"));
        await Idle();
        Check(Grid.GetRow((Grid)deck.FindName("XlPager")) == 1, "Classic navigation stays available.");
        Press(Id(settings, "DeckStyle-icons"));
        Check(!Visuals<Button>(settings).Any(b => AutomationProperties.GetAutomationId(b).StartsWith("DeckSide-")),
            "No edge settings in the character menu.");
        GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)settings, "deck-quick.png");
        Press(Id(settings, "DeckSound-off"));
        await Idle();
        window.XlCharacterPicker!.IsOpen = false;
        await Idle();
        var muted = clicks;
        Check(muted > 0 && Placement().Window.Deck is {MuteClicks:true}, "Button feedback can be switched off.");
        Press(Id(deck, "GeuttunXLPage-" + shopping));
        await Idle();
        Check(clicks == muted && store.Read().ActivePageId == shopping, "Muted clicks still change pages.");
        GeuttunDeckEditorFlowChecks.Capture(window, "deck-shopping.png");
        var visit = window.WidgetBounds;
        var shoppingBytes = File.ReadAllBytes(store.FilePath);
        Check(GeuttunDeckInspectorChecks.SendKey(deck, Key.F11), "F11 opens the current deck.");
        await Idle();
        Check(window.IsDeckFullscreen, "Fullscreen remains available.");
        Check(((Button)window.Template.FindName("WidgetActionButton",window)).IsVisible,
            "The caption settings key stays visible in fullscreen.");
        var menu = window.ContextMenu!;
        menu.PlacementTarget = window;
        menu.IsOpen = true;
        await Idle();
        var windowSize = menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == "DeckWindowSize");
        Check(!windowSize.IsEnabled && AutomationProperties.GetItemStatus(windowSize) == "전체 화면",
            "The deck cannot resize from the settings menu while fullscreen.");
        menu.IsOpen = false;
        await Idle();
        escape(window);
        await Idle();
        Check(!window.IsDeckFullscreen && window.Title == original &&
            (window.WidgetBounds.TopLeft - visit.TopLeft).Length < 1.6 && shoppingBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)),
            "Fullscreen escape restores the window without touching the deck.");
        var sheet = await Settings();
        Check(!Visuals<Button>(sheet).Any(b => AutomationProperties.GetAutomationId(b) is "DeckQuickAdd" or "DeckQuickEdit"
            || AutomationProperties.GetAutomationId(b).StartsWith("XLCharacter-")),
            "Quick settings do not repeat the editor or the pose picker.");
        window.XlCharacterPicker!.IsOpen = false;
        Press(Control("Edit"));
        await Idle();
        Check(deck.IsEditing, "The toolbar opens the editor.");
        Press(Control("WidgetMode"));
        await Idle();
        Press(Id(deck, "XLWidget-geuttun-xl"));
        await Idle();
        Press(Id(deck, "DeckSound-on"));
        await Idle();
        Check(Placement().Window.Deck?.MuteClicks != true, "The embedded panel edits the same preference.");
        var card = Id(deck, "XLWidget-geuttun-xl");
        card.Focus();
        Check(GeuttunDeckInspectorChecks.SendKey(card, Key.Z, ModifierKeys.Control), "Undo sound setting.");
        await Idle();
        Check(Placement().Window.Deck?.MuteClicks == true, "Settings undo restores mute.");
        Press(Control("Edit"));
        await Idle();
        await ExerciseDeckFinder(window, store, layout, shopping, apps);
        window.Close();
        await Idle();
        Console.WriteLine("PASS Unified title, no edge controls, fullscreen, click sound, mute, embedded setting and undo.");
    }
}
