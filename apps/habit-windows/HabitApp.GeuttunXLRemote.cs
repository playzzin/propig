namespace ProPig.Habits;

// Commands from a physical Stream Dock XL (or any launcher) through the registered protocol:
//   propig-widgets:geuttun-xl/summon        same as Ctrl+Alt+Shift+X
//   propig-widgets:geuttun-xl/page/next     next page (wraps)
//   propig-widgets:geuttun-xl/page/previous previous page (wraps)
//   propig-widgets:geuttun-xl/page/3        page 3 of the active profile
// A second launch forwards the command to the running app over the same-user pipe.
internal sealed partial class HabitApp
{
    internal const string XLRemotePrefix = "geuttun-xl/";

    private void RunXLRemote(string id)
    {
        if (exiting || suspendingWidgets || applyingSavedLayout || !SessionRestored || editingLayout || ActiveCleanupPending()) return;
        var command = id[XLRemotePrefix.Length..];
        if (command == "summon") { ToggleXLSummon(); return; }
        if (!command.StartsWith("page/", StringComparison.Ordinal)) return;
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        // A page key shows the XL first when it is closed or hidden, so the user sees the page it turned to.
        if (WidgetWindow(entry) is not ProPigWindow { IsVisible: true }) ToggleXLSummon();
        if (WidgetWindow(entry) is ProPigWindow window && DeckView(window) is { } deck) deck.TurnPageRemotely(command["page/".Length..]);
    }
}
