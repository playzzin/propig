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
        if (editing || HasUnsavedDraft || RegistrationInProgress || launching || editorDialogOpen)
        {
            const string busy = "! 키 편집이나 실행 중에는 외부 장치로 페이지를 바꾸지 않습니다.";
            Say(busy, warning: true);
            return busy;
        }
        var index = saved.Pages.IndexOf(page);
        var target = command switch
        {
            "next" => (index + 1) % saved.Pages.Count,
            "previous" => (index - 1 + saved.Pages.Count) % saved.Pages.Count,
            _ => int.TryParse(command, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number - 1 : -1
        };
        if (target < 0 || target >= saved.Pages.Count)
        {
            var missing = $"! {command}번 페이지가 없습니다. 이 프로필에는 페이지가 {saved.Pages.Count}개 있습니다.";
            Say(missing, warning: true);
            return missing;
        }
        if (target == index) return "";
        SelectPageFromView(saved.Pages[target].Id);
        return "✓";
    }

    private string? queuedRemotePage;

    private void RunQueuedRemotePage(object? sender, System.Windows.RoutedEventArgs args)
    {
        Loaded -= RunQueuedRemotePage;
        if (queuedRemotePage is not { } command) return;
        queuedRemotePage = null;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => TurnPageRemotely(command));
    }
}
