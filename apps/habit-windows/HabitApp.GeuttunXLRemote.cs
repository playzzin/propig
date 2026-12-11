namespace ProPig.Habits;

// Commands from a physical Stream Dock XL (or any launcher) through the registered protocol:
//   propig-widgets:geuttun-xl/summon        same as Ctrl+Alt+Shift+X
//   propig-widgets:geuttun-xl/page/next     next page (wraps)
//   propig-widgets:geuttun-xl/page/previous previous page (wraps)
//   propig-widgets:geuttun-xl/page/3        page 3 of the active profile
//   propig-widgets:geuttun-xl/group/3       open the key group at slot 3
//   propig-widgets:geuttun-xl/group/back    return to the parent page (also group/1 inside a group)
// A second launch forwards the command to the running app over the same-user pipe.
internal sealed partial class HabitApp
{
    internal const string XLRemotePrefix = "geuttun-xl/";
    // A device key held a little long can send its command twice; a second summon inside this window would close the XL.
    private const long SummonRepeatMs = 400;
    private long lastRemoteSummon = long.MinValue / 2;

    private void RunXLRemote(string id)
    {
        if (exiting || suspendingWidgets || applyingSavedLayout || !SessionRestored || editingLayout || ActiveCleanupPending()) return;
        var command = id[XLRemotePrefix.Length..];
        if (command == "summon")
        {
            var now = Environment.TickCount64;
            if (now - lastRemoteSummon < SummonRepeatMs) return;
            lastRemoteSummon = now;
            ToggleXLSummon();
            return;
        }
        var pageCommand = command.StartsWith("page/", StringComparison.Ordinal);
        if (!pageCommand && !command.StartsWith("group/", StringComparison.Ordinal)) return;
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        // A page key shows the XL first when it is closed, hidden, minimized or folded, so the user sees the page it turned to.
        if (xlSummon == null && WidgetWindow(entry) is not ProPigWindow
            { IsVisible: true, IsWidgetCollapsed: false, WindowState: not System.Windows.WindowState.Minimized })
            ToggleXLSummon();
        if (WidgetWindow(entry) is ProPigWindow window && DeckView(window) is { } deck) deck.TurnPageRemotely(pageCommand ? command["page/".Length..] : command);
    }
}
