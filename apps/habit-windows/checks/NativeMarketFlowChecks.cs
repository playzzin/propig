using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static class NativeMarketFlowChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--native-market-flow"]) Run();
        else if (args is ["--native-market-flow-child"]) DesktopLayerChecks.RunSta(Check);
        else return false;
        return true;
    }

    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--native-market-flow-child");
    private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
    private static IEnumerable<T> Tree<T>(DependencyObject root) where T : FrameworkElement
    {
        if (root is T node) yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Tree<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static T ById<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Tree<T>(root).Single(node => AutomationProperties.GetAutomationId(node) == id);
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Wait(Func<bool> predicate, string why)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate()) { Require(clock.ElapsedMilliseconds < 5500, why); Pump(); Thread.Sleep(5); }
    }
    private static void Click(Button button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button)!;
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        Pump();
    }
    private static void KeyPress(Button button, Key key)
    {
        var source = PresentationSource.FromVisual(button)!;
        button.Focus();
        foreach (var (tunnel, bubble) in new[] { (Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent), (Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent) })
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = tunnel };
            button.RaiseEvent(args);
            if (!args.Handled) button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = bubble });
        }
        Pump();
    }

    private static void Check()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException("Private desktop required.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var folder = Directory.CreateTempSubdirectory("propig-market-flow-");
        var now = DateTimeOffset.UtcNow;
        var index = NativeMarketSnapshot.Indices[0];
        var alpha = new NativeMarketItem("123456", "긴 이름을 가진 합성 관심 종목 A", "stock");
        var beta = new NativeMarketItem("234567", "합성 관심 종목 B", "stock");
        NativeMarketQuote Quote(NativeMarketItem item, double price, DateTimeOffset observed) =>
            new(item.Code, price, 1.5, "2026-03-17", observed.ToUnixTimeMilliseconds());
        var qIndex = Quote(index, 921, now.AddHours(-1)); var qAlpha = Quote(alpha, 2341, now.AddHours(-3)); var qBeta = Quote(beta, 3908, now.AddHours(-15));
        var snapshot = new NativeMarketSnapshot { Watchlist = [index, alpha, beta], Quotes = [qIndex, qAlpha, qBeta], ListRevision = 2, Status = "ready" };
        var cache = NativeMarketSnapshot.Cache(folder.FullName, null);
        cache.ReadOrUpdate(() => new(), saved => saved.Merge(snapshot, true, now));
        var owner = new ProPigWindow("검수", 240, 330, "증시");
        var firebase = new FirebaseHabits(folder.FullName);
        NativeMarket? watch = null;
        int sessions = 0, lookups = 0;
        using var board = new MarketWidget(folder.FullName, () => watch = new NativeMarket(owner, firebase, null, (_, _) =>
        {
            sessions++; throw new InvalidOperationException("No account or network fixture permitted.");
        }, () => Task.CompletedTask, () => { lookups++; return false; }), () => false);
        var layout = new DesktopWidgetPlacement { ScalePercent = 125 };
        try
        {
            owner.Content = board;
            owner.Show();
            board.ApplyPresentation(layout); owner.UpdateLayout(); Pump();
            Button Tab(string id) => ById<Button>(board, "MarketTab" + id);
            string Selected() => new[] { "Domestic", "Overseas", "Crypto", "Watchlist" }.Single(label => AutomationProperties.GetItemStatus(Tab(label)) == "선택됨");
            Require(Selected() == "Domestic" && ById<TextBlock>(board, "MarketPublicFailure").Text.Contains("오프라인") &&
                !Tree<WebView2>(owner).Any() && !ById<TextBlock>(board, "MarketPublicPageReceipt").Text.Contains("KST"), "Offline start has recovery and no invented public quote receipt.");
            KeyPress(Tab("Domestic"), Key.Right); Require(Selected() == "Overseas", "Right moves from domestic to overseas.");
            KeyPress(Tab("Overseas"), Key.Right); Require(Selected() == "Crypto", "Right moves to crypto.");
            Click(ById<Button>(board, "MarketPublicRetry")); Require(Selected() == "Crypto", "Public retry stays in crypto.");
            Click(ById<Button>(board, "MarketPublicOpenSaved"));
            Wait(() => watch?.IsReady == true, "Local watchlist must load.");
            owner.UpdateLayout(); Pump();
            Require(Selected() == "Watchlist" && !Tree<WebView2>(owner).Any() && sessions == 0, "The recovery action only loads the local scope.");
            Button Row(string code) => ById<Button>(board, "MarketQuote-" + code);
            string Field(string name) => ById<TextBlock>(board, name).Text;
            string Stamp(NativeMarketQuote q) => DateTimeOffset.FromUnixTimeMilliseconds(q.QuotedAt).ToOffset(TimeSpan.FromHours(9))
                .ToString("MM-dd HH:mm", CultureInfo.GetCultureInfo("ko-KR"));
            Require(Field("MarketWatchLastReceipt").Contains(Stamp(qIndex)) && Field("MarketSelectedName").Contains(index.Code) &&
                Field("MarketSelectedReceipt").Contains("저장된 값") && Field("MarketSelectedReceipt").Contains(qIndex.Date),
                "Latest receipt and selected detail are derived from the stored quote itself.");
            var old = Row(beta.Code); KeyPress(old, Key.Enter);
            Require(Field("MarketSelectedName").Contains(beta.Code) && Field("MarketSelectedReceipt").Contains(Stamp(qBeta)),
                "Keyboard selection displays this stock's own older receipt.");
            var freshBeta = Quote(beta, 3991, now);
            watch!.ApplySnapshot(new() { Watchlist = [index, alpha, beta], Quotes = [freshBeta], ListRevision = 2, Status = "partial" });
            owner.UpdateLayout(); Pump();
            Require(ReferenceEquals(old, Row(beta.Code)) && old.IsKeyboardFocused && Field("MarketSelectedReceipt").Contains(Stamp(freshBeta)) &&
                Field("MarketWatchLastReceipt").Contains(Stamp(freshBeta)) && AutomationProperties.GetHelpText(old).Contains("3,991"),
                "A partial quote updates stable selected controls while focus stays on the same security.");
            KeyPress(old, Key.Space);
            Require(!ById<Border>(board, "MarketSelectedQuote").IsVisible, "Space closes the chosen stock's details.");
            int before = lookups;
            board.Refresh();
            Require(Selected() == "Watchlist" && watch!.IsReady && lookups > before && !Tree<WebView2>(owner).Any() &&
                Field("MarketWatchLastReceipt").Contains(Stamp(freshBeta)) && !ById<Border>(board, "MarketSelectedQuote").IsVisible,
                "A failed toolbar refresh keeps the KRX tab, its collapsed selection and its original receipt.");
            KeyPress(old, Key.Space);
            Require(Field("MarketSelectedReceipt").Contains("저장된 값"), "An offline failure marks the retained individual price.");
            Click(Row(index.Code));
            layout.SetVisible("indices", false); board.ApplyPresentation(layout); owner.UpdateLayout(); Pump();
            Require(!Tree<Button>(board).Any(node => AutomationProperties.GetAutomationId(node) == "MarketQuote-KOSPI") &&
                !Field("MarketSelectedName").Contains(index.Code) && !Field("MarketSelectedReceipt").Contains(Stamp(qIndex)), "Hiding the selected index clears it everywhere.");
            var scroll = Tree<ScrollViewer>(watch!).First();
            Require(scroll.ScrollableWidth < .1 && Tab("Watchlist").ActualWidth >= 40, "At 240 DIP and 125% all tabs and rows fit without side scrolling.");
            foreach (var label in new[]{ "Domestic","Overseas","Crypto","Watchlist" })
                Require(Tab(label).IsVisible && Tab(label).IsTabStop == (label == "Watchlist"), "One tab stop and four reachable primary controls.");
            KeyPress(Tab("Watchlist"), Key.Home); Require(Selected() == "Domestic", "Home selects the first public market.");
            KeyPress(Tab("Domestic"), Key.End); Require(Selected() == "Watchlist" && ReferenceEquals(watch, Tree<NativeMarket>(owner).Single()), "End reuses the offline native view.");
            Console.WriteLine("PASS public tabs, keyboard, truthful page state, offline recovery, local in-place refresh, tracked quote receipts, narrow layout and stable stock selection.");
        }
        finally
        {
            owner.Close(); app.Shutdown();
            if (folder.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                folder.Name.StartsWith("propig-market-flow-", StringComparison.Ordinal) && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                folder.Delete(true);
        }
    }
}
