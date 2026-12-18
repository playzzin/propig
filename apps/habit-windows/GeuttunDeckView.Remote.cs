using System.Globalization;

namespace ProPig.Habits;

// Page turns requested from outside the window, such as a physical Stream Dock key opening
// propig-widgets:geuttun-xl/page/next. They never interrupt editing or a running key.
internal sealed partial class GeuttunDeckView
{
    // command: "next", "previous" or a 1-based page number. Returns the status shown on the deck.
    internal string TurnPageRemotely(string command)
    {
        if (!IsLoaded)
        {
            // A just-opened XL reads its layout on Loaded; turn the page after that, once.
            if (queuedRemotePage == null) Loaded += RunQueuedRemotePage;
            queuedRemotePage = command;
            return "";
        }
        if (!current() || state is not { } saved || Page is not { } page) return "";
        if (ShelfOpen) return "! 보관함에서 키 페이지로 돌아간 뒤 다시 시도해 주세요.";
        if (editing || RegistrationInProgress || launching || editorDialogOpen)
        {
            const string busy = "! 키 편집이나 실행 중에는 외부 장치로 페이지를 바꾸지 않습니다.";
            Say(busy, warning: true);
            return busy;
        }
        if (command.StartsWith("group/", StringComparison.Ordinal))
        {
            var item = command["group/".Length..];
            var slot = SlotIndex(item);
            if (item == "back" || slot == GeuttunDeckStore.GroupBackSlot && page.IsGroup)
                return LeaveCurrentGroup() ? "✓" : "";
            if (slot >= 0 && slot < buttons.Count && OpenSelectedGroup(slot)) return "✓";
            const string missingGroup = "! 이 자리에 열 키 폴더가 없어요.";
            Say(missingGroup, warning: true);
            return missingGroup;
        }

        if (command is "next" or "previous")
        {
            var next = GeuttunDeckStore.CyclePage(saved, page.Id, command == "next" ? 1 : -1);
            if (next == page.Id) return "";
            SelectPageFromView(next);
            return "✓";
        }
        var visible = GeuttunDeckStore.VisiblePages(saved);
        var index = SlotIndex(command);
        if (index < 0 || index >= visible.Count)
        {
            var missing = $"! {command}번 페이지가 없습니다. 이 프로필에는 페이지가 {visible.Count}개 있습니다.";
            Say(missing, warning: true);
            return missing;
        }
        if (visible[index].Id == page.Id) return "";
        SelectPageFromView(visible[index].Id);
        return "✓";
    }

    private static int SlotIndex(string number) =>
        int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index - 1 : -1;

    private string? queuedRemotePage;

    private void RunQueuedRemotePage(object? sender, System.Windows.RoutedEventArgs args)
    {
        Loaded -= RunQueuedRemotePage;
        if (queuedRemotePage is not { } command) return;
        queuedRemotePage = null;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => TurnPageRemotely(command));
    }
}
