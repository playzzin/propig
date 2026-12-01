using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private DesktopWorkspace? ManagedMemoView(WidgetEntry entry)
    {
        if (!managedNotes.TryGetValue(entry, out var target) || target.Account != firebase.Uid) return null;
        return target.DetachedWindow?.Content is ContentControl { Content: DesktopWorkspace view } ? view : null;
    }

    private void OpenManagerMemoRecovery(WidgetEntry entry)
    {
        if (ManagedMemoView(entry) is not { } view || managedNotes[entry].DetachedWindow is not { } window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.SetWidgetCollapsed(false);
        window.Activate();
        view.OpenMemoRecovery();
    }

    private void OfferReopen(string? account, string label, Action open, string? warning = null)
    {
        if (exiting || suspendingWidgets || firebase.Uid != account) return;
        manager.ShowCloseNotice(label, () =>
        {
            if (SessionRestored && !exiting && !suspendingWidgets && firebase.Uid == account) open();
        }, warning);
    }
}
