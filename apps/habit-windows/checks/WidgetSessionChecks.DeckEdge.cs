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
        DeckEdgeRail[] Rails() => Application.Current.Windows.OfType<DeckEdgeRail>().Where(r => r.IsVisible).ToArray();
        static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        async Task<UIElement> Settings()
        {
            Press(Control("DeckTools"));
            await Idle();
            return window.XlCharacterPicker!.Child;
        }

        Check(Rails().Length == 0 && !JsonSerializer.Serialize(Placement().Window).Contains("\"Deck\""),
            "Legacy layouts do not reserve an edge or rewrite default appearance.");
        foreach (var scale in new[] { 1d, 1.25, 1.5, 2d })
        foreach (var side in new[] { false, true })
        foreach (var align in new[] { "top", "center", "bottom" })
        {
            var work = new WidgetMonitor(0, "test", default, new(-2560,-308,2560,1080), scale, false).Work;
            var look = new DeckAppearance("both", true, align);
            var thin = DeckEdgeRail.Bounds(work, 16, side, false, look);
            var full = DeckEdgeRail.Bounds(work, 16, side, true, look);
            Rect Pixels(Rect r) => new(new Point(Math.Round(r.Left * scale),Math.Round(r.Top * scale)),
                new Point(Math.Round(r.Right * scale),Math.Round(r.Bottom * scale)));
            Check(Pixels(work).Contains(Pixels(full)) && Pixels(full).Contains(Pixels(thin)) && thin.Width == 2 &&
                (side ? Pixels(full).Right == 0 : Pixels(full).Left == -2560), $"DPI {scale} {align} {side}: {work}, {thin}, {full} / {Pixels(work)}, {Pixels(thin)}, {Pixels(full)}");
        }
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
        Press(Id(settings, "DeckStyle-classic"));
        await Idle();
        Check(Grid.GetRow((Grid)deck.FindName("XlPager")) == 1, "Classic navigation stays available.");
        Press(Id(settings, "DeckStyle-icons"));
        Press(Id(settings, "DeckSide-both"));
        Press(Id(settings, "DeckAlign-bottom"));
        Press(Id(settings, "DeckPeek-hidden"));
        await Idle();
        Check(Placement().Window.Deck == new DeckAppearance("both", true, "bottom") && Rails().Length == 2 &&
            Rails().All(r => !r.IsActive && !r.ShowActivated && !r.ShowInTaskbar && r.Width == 2), "Both tabs are non-activating and saved.");
        GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)settings, "deck-quick.png");
        Press(Id(settings, "DeckPeek-line"));
        Press(Id(settings, "DeckAlign-center"));
        var stale = Id(settings, "DeckSide-off");
        window.XlCharacterPicker!.IsOpen = false;
        await Idle();
        Press(stale);
        Check(Rails().Length == 2 && before.SequenceEqual(File.ReadAllBytes(store.FilePath)),
            "A dismissed menu cannot write. Appearance never edits the deck.");
        Check(Grid.GetRow((Grid)deck.FindName("XlPager")) == 0 &&
            GeuttunDeckView.GetLauncherFace(Id(deck, "GeuttunDeckSlot1")), "Launcher run mode uses one row and icon faces.");
        GeuttunDeckEditorFlowChecks.Capture(window, "deck-launcher.png");
        var saved = Placement();
        Press(Control("ParkDeck"));
        await Idle();
        Check(window.WindowState == WindowState.Minimized && Rails().Length == 2, "Parking must keep both rails.");
        var rail = Rails().OrderBy(r => r.Left).Last();
        var thinWidth = ProPigWindow.WidgetScreenBounds(rail).Width;
        rail.Expand(true);
        await Idle();
        Check(ProPigWindow.WidgetScreenBounds(rail).Width > thinWidth && !rail.IsActive &&
            SendMessage(new WindowInteropHelper(rail).Handle, 0x21, 0, 0) == 3, "Hover expands the strip without taking activation.");
        GeuttunDeckEditorFlowChecks.Capture(rail, "deck-edge.png");
        var detached = Id(rail, "DeckTab-" + apps);
        Press(Id(rail, "DeckTab-" + shopping));
        await Idle();
        Check(window.IsVisible && window.WindowState == WindowState.Normal && store.Read().ActivePageId == shopping &&
            window.Title == original && window.Topmost, "Selecting shopping visits the existing window without running a key.");
        var keys = (UniformGrid)deck.FindName("Keys");
        var packed = keys.Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
        Check(ProPigWindow.WidgetScreenBounds(window).Right <= ProPigWindow.WidgetScreenBounds(rail).Left,
            "An active visit must leave the collapsed strip visible.");
        Check(keys.Columns == 4 && keys.Rows == 3 && window.Width <= 380 && packed.Length == 10 &&
            packed[0] == keys.Children[2] && packed[8] == keys.Children[18] && packed[9] == keys.Children[19] &&
            store.Read().Pages.Single(p => p.Id == shopping).Keys[18].Title == labels[8],
            "The side panel packs nine sparse keys and one free slot without changing indices.");
        var monitors = (UniformGrid)deck.FindName("MonitorChips");
        var categories = (UniformGrid)deck.FindName("PageChips");
        Check(categories.IsVisible && categories.Children.Count == 5 && !((ComboBox)deck.FindName("Pages")).IsVisible &&
            categories.Children.OfType<Button>().All(b => b.IsVisible && b.ActualWidth >= 36) &&
            AutomationProperties.GetItemStatus(Id(categories, "GeuttunXLPage-" + shopping)) == "선택됨",
            "The compact single-profile visit exposes five direct categories, including the active shopping page.");
        Check(!profileRail.IsVisible && monitors.IsVisible && monitors.Children.Count > 0 &&
            monitors.Children.OfType<Button>().All(b => b.IsVisible && b.ActualWidth >= 28 &&
                new Rect(window.RenderSize).Contains(b.TransformToAncestor(window).TransformBounds(new Rect(b.RenderSize)))),
            "Every launch display is a direct button even during an edge visit.");
        GeuttunDeckEditorFlowChecks.Capture(window, "deck-shopping.png");
        var visit = window.WidgetBounds;
        var shoppingBytes = File.ReadAllBytes(store.FilePath);
        Check(GeuttunDeckInspectorChecks.SendKey(deck, Key.F11), "Fullscreen is available during a side-tab visit.");
        await Idle();
        Check(window.IsDeckFullscreen && Rails().Length == 0 && keys.Columns == 8 && keys.Children.OfType<Button>().All(b => b.IsVisible),
            "Fullscreen hides the temporary rails and restores the original key grid.");
        GeuttunDeckEditorFlowChecks.Capture(window, "deck-shopping-fullscreen.png");
        escape(window);
        await Idle();
        Check(!window.IsDeckFullscreen && window.WindowState == WindowState.Normal && window.SummonTopmost &&
            (window.WidgetBounds.TopLeft - visit.TopLeft).Length < 1.6 && (window.WidgetBounds.BottomRight - visit.BottomRight).Length < 1.6 &&
            Rails().Length == 2 && keys.Columns == 4 && packed.SequenceEqual(keys.Children.OfType<Button>().Where(b => b.IsVisible)) &&
            shoppingBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)),
            "First Escape restores the same compact visit without changing the shopping page or layout.");
        rail = Rails().OrderBy(r => r.Left).Last();
        Console.WriteLine("PASS side-tab fullscreen, grid, Escape to the same compact shopping page and both rails.");
        Press(detached);
        Check(store.Read().ActivePageId == shopping, "Detached tab ignored.");
        rail.Expand(true);
        await Idle();
        Press(Id(rail, "DeckTab-" + apps));
        await Idle();
        Check(store.Read().ActivePageId == apps && window.Topmost, "A second tab navigates the same visit.");
        escape(window);
        await Task.Delay(700);
        var restored = Placement();
        Check(window.WindowState == WindowState.Minimized && (saved.Left,saved.Top,saved.Width,saved.Height) ==
            (restored.Left,restored.Top,restored.Width,restored.Height), "Esc restores parked state and preserves placement.");
        controller.ActivatePanel("geuttun-xl");
        await Idle();
        Check(keys.Columns == 8 && keys.Children.OfType<Button>().All(b => b.IsVisible),
            "A regular visit restores every original key.");
        controller.ToggleWidgetVisibility();
        await Idle();
        Check(Rails().Length == 0, "Hide all also hides the side tabs.");
        controller.ToggleWidgetVisibility();
        await Idle();
        Check(Rails().Length == 2, "Restoring the group restores tabs.");
        var sheet = await Settings();
        Press(Id(sheet, "DeckSide-left"));
        Check(Rails().Length == 1, "Switch to one side.");
        Press(Id(sheet, "DeckSide-off"));
        Check(Rails().Length == 0 && Placement().Window.Deck == null, "Default appearance removes all edge windows.");
        Press(Id(sheet, "DeckQuickAdd"));
        await Idle();
        Check(deck.IsEditing && keys.Columns == 8, "The character shortcut opens the real editor.");
        Press(Control("WidgetMode"));
        await Idle();
        Press(Id(deck, "XLWidget-geuttun-xl"));
        await Idle();
        Press(Id(deck, "DeckSide-right"));
        await Idle();
        Check(Rails().Length == 1 && Placement().Window.Deck?.Side == "right", "The embedded panel edits the same setting.");
        var card = Id(deck, "XLWidget-geuttun-xl");
        card.Focus();
        Check(GeuttunDeckInspectorChecks.SendKey(card, Key.Z, ModifierKeys.Control), "Undo edge setting.");
        await Idle();
        Check(Rails().Length == 0 && Placement().Window.Deck == null, "Widget undo removes the rail.");
        Press(Id(deck, "DeckSide-right"));
        await Idle();
        Press(Control("Edit"));
        await Idle();
        await ExerciseDeckFinder(window, store, layout, shopping, apps);
        window.Close();
        await Idle();
        Check(Rails().Length == 0, "No orphaned topmost window after close.");
        Console.WriteLine("PASS Deck edge: launcher/classic, settings, stale controls, both sides, negative DPI, parking, page visits, Esc, group visibility and teardown.");
    }
}
