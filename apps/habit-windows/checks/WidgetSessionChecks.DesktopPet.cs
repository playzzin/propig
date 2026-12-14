using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static async Task ExercisePet(Application app, HabitApp controller, string directory, bool restored)
    {
        static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        static Button Id(DependencyObject parent, string id) => Visuals<Button>(parent).Single(b =>
            AutomationProperties.GetAutomationId(b) == id && b.IsVisible);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        DesktopPet? Pet() => app.Windows.OfType<DesktopPet>().SingleOrDefault(p => p.IsVisible);
        ProPigWindow WindowFor(DesktopSurface surface) => app.Windows.OfType<ProPigWindow>()
            .Single(w => w.SurfaceName == WidgetEntry.ForSurface(surface).Label);
        var layout = new WidgetLayoutStore(directory, null);
        var config = layout.Preferences();
        await Idle();
        if (restored)
        {
            var resumed = Pet() ?? throw new InvalidOperationException("Pet did not reopen after cold start.");
            var anchor = config.PetPosition!;
            var monitor = ProPigWindow.WidgetMonitors().Single(m => m.Device == anchor.Device);
            var actual = ProPigWindow.WidgetScreenBounds(resumed);
            var expected = DesktopPet.FitPet(monitor, anchor, false);
            Check(resumed.Portrait.Source != null && config.ShowDesktopPet && anchor.IsValid && Math.Abs(actual.Left - expected.Left * monitor.Scale) < 2 &&
                Math.Abs(actual.Top - expected.Top * monitor.Scale) < 2, "Restore the last resting position, not the expanded bounds.");
            Click(resumed.Face); await Idle(); Click(resumed.Dismiss); await Idle();
            Check(Pet() == null && !layout.Preferences().ShowDesktopPet, "Dismiss and persist opt-out.");
            Console.WriteLine("PASS desktop character cold restart, exact anchor and persistent dismissal.");
            return;
        }
        Check(!config.ShowDesktopPet && Pet() == null, "Existing profiles do not get an unexpected topmost window.");
        var secondary = new WidgetMonitor(0, "left", new(-1920,0,1920,1080), new(-1920,0,1920,1020), 1.5, false);
        foreach (var offset in new[] { "left", "gone" })
        foreach (var large in new[] { false, true })
            Check(secondary.Work.Contains(DesktopPet.FitPet(secondary, new(offset, 5000, -80), large)),
                "Clamp both poses on negative coordinates and monitor loss.");
        WidgetTrayMenu(controller).Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
            .Single(item => item.Text == "바탕화면 그뚠이").PerformClick();
        await Idle();
        var pet = Pet() ?? throw new InvalidOperationException("Missing tray companion.");
        Check(!pet.ShowInTaskbar && pet.Topmost && !pet.Palette.IsVisible && pet.Portrait.Source != null,
            "One quiet, taskbar-free character.");
        var initialWidth = pet.ActualWidth;
        GeuttunDeckEditorFlowChecks.Capture(pet, "pet-rest.png");
        Click(pet.Face); await Idle();
        Check(pet.Palette.IsVisible && pet.Deck.IsVisible && pet.Launcher.IsVisible &&
            pet.ActualWidth > initialWidth && pet.VisibilityAction.TranslatePoint(new Point(0,pet.VisibilityAction.ActualHeight),pet).Y <= pet.ActualHeight,
            "Both choices and window visibility fit in the enlarged surface.");
        await Task.Delay(190);
        GeuttunDeckEditorFlowChecks.Capture(pet, "pet-open.png");
        Check(GeuttunDeckInspectorChecks.SendKey(pet.Deck, Key.Escape) && !pet.Palette.IsVisible, "Esc returns to the character.");
        Check(GeuttunDeckInspectorChecks.SendKey(pet.Face, Key.Left) && layout.Preferences().PetPosition is { IsValid: true },
            "Moving saves the resting monitor anchor.");
        var moved = layout.Preferences().PetPosition;
        Click(pet.Face); await Idle(); Click(pet.Deck); await Idle();
        var deck = WindowFor(DesktopSurface.GeuttunXL);
        Check(deck.IsVisible && deck.CurrentDeck != null && !pet.Palette.IsVisible, "Open deck from the pet.");
        Click(pet.Face); await Idle();
        Check(GeuttunDeckInspectorChecks.SendKey(pet.Launcher, Key.D2), "Choose launcher with 2.");
        await Idle();
        var launcher = WindowFor(DesktopSurface.QuickLauncher);
        Check(launcher.IsVisible && !launcher.IsWidgetCollapsed, "Open launcher without a second deck.");
        Click(pet.Face); await Idle(); Click(pet.VisibilityAction); await Idle();
        Check(!deck.IsVisible && !launcher.IsVisible && pet.IsVisible, "Hide just the two program windows.");
        Click(pet.Face); await Idle(); Click(pet.Launcher); await Idle();
        Check(launcher.IsVisible && !deck.IsVisible && WindowFor(DesktopSurface.QuickLauncher) == launcher,
            "Reveal the chosen launcher only, reusing its window.");
        Click(pet.Face); await Idle(); Click(pet.Deck); await Idle();
        Check(WindowFor(DesktopSurface.GeuttunXL) == deck && deck.IsVisible, "Reuse the same deck.");
        var dock = Visuals<QuickLauncherView>(launcher).Single();
        Click(Visuals<Button>(dock).Single(b => b.IsVisible &&
            AutomationProperties.GetAutomationId(b) is "QuickLauncherProfileName" or "QuickLauncherMascot"));
        await Idle();
        var panel = dock.ManagerWindow!;
        GeuttunDeckEditorFlowChecks.Capture(panel, "pet-launcher-menu.png");
        Click(Id(panel, "QuickLauncherGlass")); await Idle();
        Check(!launcher.UseGlass && deck.UseGlass, "Glass changes only the selected window.");
        Click(Id(panel, "QuickLauncherGlass")); await Idle();
        Click(Id(panel, "QuickLauncherDesktopPet")); await Idle();
        Check(Pet() == null && launcher.UseGlass && !layout.Preferences().ShowDesktopPet, "The launcher controls the same pet.");
        async Task<UIElement> Menu()
        {
            Click((Button)deck.CurrentDeck!.FindName("DeckTools"));
            await Idle();
            return deck.XlCharacterPicker!.Child;
        }
        Click(Id(await Menu(), "DeckGlass")); await Idle();
        Check(!deck.UseGlass && launcher.UseGlass, "The deck controls its own glass.");
        Click(Id(await Menu(), "DeckGlass")); await Idle();
        var actions = await Menu();
        GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)actions, "pet-deck-menu.png");
        Click(Id(actions, "DeckDesktopPet")); await Idle();
        Check(Pet() != null && deck.UseGlass && layout.Preferences().PetPosition == moved &&
            layout.Preferences().ShowDesktopPet && !app.MainWindow.IsVisible, "No duplicate hosts or movement on expansion.");
        Console.WriteLine("PASS desktop character, keyboard and click activation, visibility, tray, both character menus and glass.");
    }
}
