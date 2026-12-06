namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private sealed record ClosedWidget(string? Account, string Key);
    private ClosedWidget? lastClosedWidget;

    private void OfferReopen(string? uid, string key, string label, Action reopen, string? warning = null)
    {
        if (exiting || suspendingWidgets || uid != firebase.Uid) return;
        var notice = lastClosedWidget = new(uid, key);
        manager.ShowCloseNotice(label, () =>
        {
            if (!ReferenceEquals(lastClosedWidget, notice) || uid != firebase.Uid ||
                !SessionRestored || exiting || suspendingWidgets) return;
            ForgetClosedWidget();
            reopen();
        }, () => { if (ReferenceEquals(lastClosedWidget, notice)) ForgetClosedWidget(); }, warning);
    }

    private void ForgetClosedWidget()
    {
        lastClosedWidget = null;
        manager.ClearCloseNotice();
    }
}
