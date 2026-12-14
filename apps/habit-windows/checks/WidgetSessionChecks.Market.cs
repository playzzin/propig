using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private const string MarketDetailTitle = "국내 증시 · 시세 연결과 차트";
    private const string MarketRoute = FirebaseHabits.WebOrigin + "/propig/desktop/market";
    private const long FixtureQuoteTime = 1_704_412_800_000;

    internal static void CheckNativeMarketWindows()
    {
        CheckMarketBridgeAndCache();
        var profile = Directory.CreateTempSubdirectory("propig-market-check-");
        File.WriteAllText(Path.Combine(profile.FullName, ".market-fixture"), profile.Name);
        try
        {
            foreach (var account in new[] { false, true })
            foreach (var phase in new[] { "market-open", "market-restore" })
            {
                var args = $"--widget-session-live {phase} \"{profile.FullName}\"{(account ? " --account" : "")}";
                if (phase == "market-open" && DesktopLayerChecks.OnGitHubHostedRunner)
                    DesktopLayerChecks.RunOnInteractiveFixtureDesktop(args);
                else DesktopLayerChecks.RunOnFixtureDesktop(args, timeout: 90000);
            }
        }
        finally
        {
            for (var retry = 0; ; retry++)
            {
                try { profile.Delete(recursive: true); break; }
                catch (IOException) when (retry < 20) { Thread.Sleep(100); }
                catch (IOException) { Console.WriteLine("Temporary market fixture profile retained until the browser releases it."); break; }
            }
        }
    }

    private static void PrepareMarketFixture(string phase, string directory, bool account)
    {
        var profile = new DirectoryInfo(Path.GetFullPath(directory));
        Check((DesktopLayerChecks.OnFixtureDesktop() || DesktopLayerChecks.OnGitHubHostedRunner) &&
            profile.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
            profile.Name.StartsWith("propig-market-check-", StringComparison.Ordinal) &&
            !profile.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            File.ReadAllText(Path.Combine(profile.FullName, ".market-fixture")) == profile.Name,
            "Market checks require a disposable Windows fixture.");
        if (phase == "market-restore") return;
        new WidgetLayoutStore(directory, null).ReadOrUpdate(layout =>
        {
            var entry = WidgetEntry.ForSurface(DesktopSurface.Market);
            entry.SetOpen(layout, account ? null : "other-market-account", true);
            var placement = layout.Placement(entry.Id);
            placement.Width = 240;
            placement.Height = 315;
            placement.ScalePercent = 125;
            placement.HiddenParts = ["chart"];
        });
    }

    private static void CheckMarketBridgeAndCache()
    {
        Check(MarketWidget.MayOpen(MarketWidget.QuoteOrigin + MarketWidget.DomesticPath) &&
            MarketWidget.MayOpen(MarketWidget.QuoteOrigin + MarketWidget.OverseasPath) &&
            MarketWidget.MayOpen(MarketWidget.QuoteOrigin + MarketWidget.CryptoPath) &&
            !MarketWidget.MayOpen("https://nid.naver.com/nidlogin.login") &&
            !MarketWidget.MayOpen("https://m.stock.naver.com:1234/crypto") &&
            !MarketWidget.MayOpen("http://m.stock.naver.com/crypto") &&
            !MarketWidget.MayOpen("https://foreign@m.stock.naver.com/crypto") &&
            !MarketWidget.MayOpen("https://m.stock.naver.com.example.org/crypto"),
            "Only supported public HTTPS quote pages may become the market document.");
        var entry = new Uri(MarketRoute + "?account=1");
        var active = true;
        var received = new List<NativeMarketSnapshot>();
        var bridge = new MarketWidgetBridge(false, () => active, received.Add);
        var id = bridge.Script.Split('"')[3];
        var message = MarketWire(id);
        void Accept(string input, string? source = null, string? current = null) =>
            bridge.Receive(entry, current ?? entry.AbsoluteUri, source ?? entry.AbsoluteUri, input);
        Accept(message);
        Check(bridge.AllowNavigation(1) && bridge.AllowNavigation(1) && !bridge.AllowNavigation(2),
            "The market bridge binds once to a trusted top-level document.");
        Accept(message, "https://example.invalid/propig/desktop/market?account=1");
        Accept(message, MarketRoute);
        Accept(message, current: "https://example.invalid/");
        Accept(MarketWire(Guid.NewGuid().ToString("D")));
        Accept(message.Replace("\"close\":1234.5", "\"close\":1234.5,\"serviceKey\":\"synthetic-not-a-quote\""));
        Accept(message.Replace("\"change\":1.2", "\"change\":\"1.2\""));
        Accept(message.Replace("2024-01-04", "2024-02-30"));
        Check(received.Count == 0, "The snapshot must reject the wrong source, round, document, unknown fields and malformed quotes.");
        Accept(message);
        active = false;
        Accept(MarketWire(id, "9999"));
        Check(received.Count == 1, "A late message from a retired renderer must not reach the cache.");
        var oneShotReceived = new List<NativeMarketSnapshot>();
        var oneShot = new MarketWidgetBridge(true, () => true, oneShotReceived.Add);
        var shot = MarketWire(oneShot.Script.Split('"')[3]);
        Check(oneShot.AllowNavigation(3), "The one-shot renderer binds to its own document.");
        oneShot.Receive(entry, entry.AbsoluteUri, entry.AbsoluteUri, shot);
        oneShot.Receive(entry, entry.AbsoluteUri, entry.AbsoluteUri, shot.Replace("1234.5", "9999"));
        Check(oneShotReceived.Count == 1 && oneShotReceived[0].Quotes.Single().Close == 1234.5,
            "A completed one-shot document must not deliver a late second snapshot.");
        var stored = new NativeMarketSnapshot();
        var now = DateTimeOffset.FromUnixTimeMilliseconds(FixtureQuoteTime).AddDays(5);
        stored.Merge(received.Single(), false, now);
        var older = received.Single();
        older.ListRevision--;
        older.Watchlist = [NativeMarketSnapshot.Indices[1]];
        older.Quotes = [];
        stored.Merge(older, false, now);
        Check(stored.ListRevision == 12 && stored.Quotes.Single().QuotedAt == FixtureQuoteTime && stored.Watchlist[0].Code == "KOSPI",
            "Older account preferences cannot replace the list or renew an old receipt timestamp.");
        Console.WriteLine("PASS market message trust and allow-list, immutable quote receipt and lower watchlist revision protection.");
    }

    private static string MarketWire(string id, string close = "1234.5", string status = "ready") => $$"""
        {"type":"market-snapshot","version":1,"id":"{{id}}","snapshot":{"watchlist":[{"code":"KOSPI","name":"코스피","kind":"index"}],
        "quotes":{{(status == "ready" ? "[{\"code\":\"KOSPI\",\"close\":" + close + ",\"change\":1.2,\"date\":\"2024-01-04\",\"quotedAt\":" + FixtureQuoteTime + "}]" : "[]")}},
        "listRevision":12,"status":"{{status}}"} }
        """;

    private static async Task CheckMarketPhase(Application app, HabitApp controller, string phase, string directory,
        bool account, MarketFixturePages pages)
    {
        var uid = account ? FixtureUid : null;
        var restore = phase == "market-restore";
        ProPigWindow? Find() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == MarketWidget.Title);
        if (!restore)
        {
            Check(Find() == null, "The market window stored for another owner cannot open.");
            controller.ActivatePanel("main");
            Visuals<TextBox>(app.MainWindow).Single(box => box.IsVisible).Text = "국내 증시";
            app.MainWindow.UpdateLayout();
            ClickButton(NamedButton(app.MainWindow, $"{MarketWidget.Title} 열기"));
        }
        await WaitFor(() => Find() is { IsVisible: true }, "The existing catalog or stored layout must show the market window.");
        var window = Find()!;
        var board = Visuals<MarketWidget>(window).Single();
        if (!restore) await CheckPublicQuotes(board, pages);
        ClickButton(NamedButton(board, "KRX 관심 종목"));
        await WaitFor(() => Visuals<NativeMarket>(window).SingleOrDefault() is { IsReady: true },
            "The local market cache must settle offline.");
        var market = Visuals<NativeMarket>(window).Single();
        bool Displays(string text) => Visuals<TextBlock>(market).Any(label => label.IsVisible && label.Text.Contains(text, StringComparison.Ordinal));
        bool BrowserOpen() => Visuals<WebView2>(window).Any();
        var expected = account ? "2,345.5" : "1,234.5";
        var other = account ? "1,234.5" : "2,345.5";
        Check(!BrowserOpen() && pages.Loads == 0 && Math.Abs(window.ActualWidth - 240) < 2 &&
            Math.Abs(window.ActualHeight - 315) < 2 && !NamedButton(market, "전체 차트").IsVisible,
            "The narrow WPF window must honor saved size and section options without launching WebView2.");
        if (restore)
        {
            Check(Displays(expected) && Displays("오래된 시세") && !Displays(other) && !window.IsActive &&
                (!account || Displays("000660")),
                "A new offline process must show only the owner's stale quote without taking focus.");
            Check(LegacyWidgetFixtures.Catalog.ToRestore(new WidgetLayoutStore(directory, null).ReadOrUpdate(), uid)
                .Any(entry => entry.Id == "market"), "The original market ID remains in the owner's layout.");
            Console.WriteLine($"PASS offline market cold restore ({(account ? "account" : "guest")}), quote, layout, focus and no WebView2.");
            return;
        }
        Check(Displays("저장된 시세가 없습니다") && !Displays(other), "A new scope starts empty even when another owner has quotes.");
        await pages.SeedPreviousProfile();
        var refresh = NamedButton(market, "시세 새로고침");
        ClickButton(refresh);
        await WaitFor(() => Displays(expected) && !BrowserOpen(), "Explicit refresh must read the matching previous profile, cache the quote and release WebView2.");
        Check(pages.ProfileMatches != 0 && Displays("2024-01-04") && Displays("+1.2%"), "The actual browser profile and numeric quote fields must survive.");
        var cache = NativeMarketSnapshot.Cache(directory, uid);
        var saved = cache.ReadOrUpdate(() => new(), inspect: NativeMarketSnapshot.VerifyCache);
        Check(saved.Quotes.Single().QuotedAt == FixtureQuoteTime, "Receipt time is independent of the refresh time.");
        pages.Outcome = "failed";
        ClickButton(refresh);
        await WaitFor(() => !BrowserOpen() && Displays("시세를 확인하지 못했습니다"), "A failed lookup must be explained while releasing the lookup WebView.");
        Check(Displays(expected) && Displays("저장된 시세를 표시합니다") && Displays("저장된 값"),
            "A failed lookup must label the retained quote as the last saved value.");
        foreach (var (value, notice) in new[] { ("unconnected", "시세 연결이 필요"), ("empty", "조회된 시세가 없"), ("offline", "오프라인") })
        {
            pages.Outcome = value;
            ClickButton(refresh);
            await WaitFor(() => !BrowserOpen() && Displays(notice), "A finished lookup must show its specific status.");
            Check(Displays(expected) && Displays("저장된 시세를 표시합니다") && Displays("저장된 값"),
                "An empty, unconnected or offline lookup must label the retained quote as saved.");
        }
        SetCalendarFocus(new WindowInteropHelper(window).Handle);
        Keyboard.Focus(refresh);
        foreach (var theme in Enum.GetValues<WidgetTheme>())
        {
            controller.ThemeResources.Apply(theme, theme == WidgetTheme.Paper ? "plum" : "sky", WidgetThemeChecks.FixtureFont);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(Displays(expected) && refresh.IsKeyboardFocused &&
                refresh.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont, StringComparison.OrdinalIgnoreCase) &&
                Visuals<ScrollViewer>(market).First().ScrollableWidth == 0,
                "The four widget themes and a Korean font must preserve quotes, focus and narrow layout.");
        }
        pages.Outcome = "ready";
        ClickButton(NamedButton(market, "시세 연결 설정"));
        var details = app.Windows.OfType<ProPigWindow>().Single(pane => pane.Title == MarketDetailTitle);
        var web = Visuals<WebView2>(details).Single();
        await WaitFor(() => web.IsVisible && web.CoreWebView2 != null && pages.ProfileMatches >= 2,
            "Opening settings must activate the real separate market WebView.");
        var core = web.CoreWebView2;
        await WaitForAsync(async () => await core.ExecuteScriptAsync(
                "window.fixtureRead === true && window.__geuttunNativeMarket.section === 'settings' && !!document.querySelector('[data-market-settings]')") == "true",
            "The previous encrypted key must be observed in the settings document, with the key kept in its profile.");
        var loads = pages.Loads;
        ClickButton(refresh);
        ClickButton(NamedButton(market, "종목 검색"));
        await WaitForAsync(async () => await core.ExecuteScriptAsync("window.fixtureCommands.join(',') === 'refresh,search'") == "true",
            "Refresh and search must use the currently open detail renderer and its connection.");
        Check(pages.Loads == loads && app.Windows.OfType<ProPigWindow>().Count(pane => pane.Title == MarketDetailTitle) == 1,
            "The active detail renderer must remain the sole browser for the current market window.");
        Check(core.Settings is { AreHostObjectsAllowed: false, IsPasswordAutosaveEnabled: false } && !core.Profile.IsInPrivateModeEnabled,
            "The dedicated profile stays persistent without password capture or privileged host objects.");
        core.Navigate("https://example.invalid/synthetic-market");
        await Task.Delay(120);
        Check(WidgetWebHost.IsEntry(new Uri(MarketRoute + (account ? "?account=1" : "")), core.Source),
            "The market WebView must reject an untrusted top-level document.");
        await core.ExecuteScriptAsync("publishPartialMarket()");
        await WaitFor(() => Displays("일부 시세") && Displays("일부 종목은 저장된 시세") && Displays("코스닥"),
            "A partial lookup must distinguish its new quote from the retained saved index.");
        Check(Displays(expected) && Displays("저장된 값") && Displays("877.5"),
            "The successful row and the retained row must both be shown with their own results.");
        if (account)
        {
            await core.ExecuteScriptAsync("publishMarket(54321, 'ready', '005930', 65)");
            await WaitFor(() => Displays("005930") && Displays("54,321"), "The detail view must show a confirmed selected stock.");
            await core.ExecuteScriptAsync("publishMarket(112233, 'ready', '035420', 65)");
            await WaitFor(() => Displays("035420") && Displays("112,233") && !Displays("005930"),
                "The first confirmed instrument change at equal revision must reach the live details.");
            await core.ExecuteScriptAsync("publishMarket(2345.5, 'ready', '000660', 65)");
            await WaitFor(() => Displays("000660") && Displays(expected) && !Displays("035420"),
                "The second confirmed instrument change at equal revision must replace the earlier stock and its quote.");
            await core.ExecuteScriptAsync("publishMarket(9876.5, 'partial', '005930', -1)");
            await WaitFor(() => Displays("일부 시세"), "An unconfirmed list can still update the attempt status.");
            Check(Displays("000660") && !Displays("005930"), "An unconfirmed list from the active document must not revert the stock.");
            await core.ExecuteScriptAsync("publishMarket(9876.5, 'ready', '005930', 64)");
            await WaitFor(() => Displays("현재 종목의 새 시세가 없습니다"), "A lower revision must identify a retained quote.");
            Check(Displays("000660") && !Displays("005930") && Displays("저장된 값"), "A lower revision must not revert the stock.");

            details.Close();
            pages.Symbol = "005930";
            pages.ListRevision = 65;
            ClickButton(refresh);
            await WaitFor(() => !BrowserOpen() && Displays("005930"), "An explicitly reopened reader must accept the current equal-revision list.");
            pages.Symbol = "000660";
            ClickButton(refresh);
            await WaitFor(() => !BrowserOpen() && Displays("000660") && Displays(expected) && !Displays("005930"),
                "A second one-shot lookup must replace the equally revised old selection and release the WebView.");
            var current = cache.ReadOrUpdate(() => new());
            Check(current.ListRevision == 65 && current.Quotes.Single().QuotedAt == FixtureQuoteTime,
                "Confirmed list replacement preserves the receive time.");
            ClickButton(NamedButton(market, "시세 연결 설정"));
            details = app.Windows.OfType<ProPigWindow>().Single(pane => pane.Title == MarketDetailTitle);
            web = Visuals<WebView2>(details).Single();
            await WaitFor(() => web.CoreWebView2 != null && web.IsVisible, "The previous account detail connects before the session changes.");
            core = web.CoreWebView2;
            var firebase = (FirebaseHabits)typeof(HabitApp).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
                .Single(field => field.FieldType == typeof(FirebaseHabits)).GetValue(controller)!;
            try { await firebase.RestoreAsync(); }
            catch (HttpRequestException) { }
            Check(firebase.Uid == FixtureUid, "The replacement session deliberately uses the same account.");
            await core.ExecuteScriptAsync("publishMarket(9876.5, 'ready', '005930', 66)");
            await Task.Delay(300);
            Check(Displays(expected) && Displays("000660") && !Displays("005930") &&
                cache.ReadOrUpdate(() => new()).Quotes.Single() == current.Quotes.Single(),
                "The retired same-UID session must not update the cache or the WPF window.");
            Console.WriteLine("PASS confirmed equal-revision legacy stock changes through details and two one-shot lookups.");
        }
        details.Close();
        Check(!BrowserOpen() && app.Windows.OfType<ProPigWindow>().All(pane => pane.Title != MarketDetailTitle),
            "Closing settings must release its WebView, leaving only the native market.");
        Console.WriteLine($"PASS market {(account ? "account" : "guest")} legacy WebView2, explicit refresh and details, failure cache, permissions and themes.");
    }

    private static async Task CheckPublicQuotes(MarketWidget market, MarketFixturePages pages)
    {
        var web = Visuals<WebView2>(market).Single();
        Task Displays(string text) => WaitForAsync(async () => web.IsVisible && web.CoreWebView2 is { } core &&
            JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("document.querySelector('main')?.textContent")) == text,
            "The selected public quote must be visible in the widget.");
        await Displays("Fixture KOSPI 2,600.00");
        var core = web.CoreWebView2;
        Check(core.Profile.IsInPrivateModeEnabled && core.Settings is { IsWebMessageEnabled: false, AreHostObjectsAllowed: false } &&
            pages.Loads == 0 && NamedButton(market, "국내 증시").IsVisible,
            "The default quote page must work without using the KRX renderer or the account browser profile.");
        Check(await core.ExecuteScriptAsync("typeof window.__geuttunWidgetGlass") == "\"undefined\"",
            "The provider must receive no app-owned widget scripts.");
        ClickButton(NamedButton(market, "해외 증시"));
        await Displays("Fixture S&P 500 5,600.00");
        ClickButton(NamedButton(market, "코인 시세"));
        await Displays("Fixture BTC 90,500,000 KRW");
        core.Navigate("https://nid.naver.com/nidlogin.login");
        await Task.Delay(100);
        Check(core.Source == MarketWidget.QuoteOrigin + MarketWidget.CryptoPath,
            "The market widget must block navigation to sign-in.");
        pages.PublicFails = true;
        market.Refresh();
        await WaitFor(() => !web.IsVisible && NamedButton(market, "다시 시도").IsVisible, "A provider failure must offer retry.");
        pages.PublicFails = false;
        ClickButton(NamedButton(market, "다시 시도"));
        await WaitFor(() => Visuals<WebView2>(market).SingleOrDefault() is { IsVisible: true, CoreWebView2: { } retried } &&
            retried.Source == MarketWidget.QuoteOrigin + MarketWidget.CryptoPath,
            "Retry must reopen the selected public market.");
        Console.WriteLine("PASS keyless public domestic, overseas and crypto tabs, navigation restrictions and retry.");
    }

    private static async Task WaitForAsync(Func<Task<bool>> condition, string message)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!await condition())
        {
            Check(clock.Elapsed < TimeSpan.FromSeconds(15), message);
            await Task.Delay(65);
        }
    }

    private sealed class MarketFixturePages
    {
        private readonly string directory;
        private readonly bool account;
        private readonly string route;
        private readonly string profile;
        internal string Outcome { get; set; } = "ready";
        internal string Symbol { get; set; } = "KOSPI";
        internal long ListRevision { get; set; } = 12;
        internal int Loads { get; private set; }
        internal int ProfileMatches { get; private set; }
        internal bool PublicFails { get; set; }
        private string PreviousFolder => Path.Combine(directory, "MarketWebView");

        internal MarketFixturePages(string directory, bool account)
        {
            this.directory = directory;
            this.account = account;
            route = MarketRoute + (account ? "?account=1" : "");
            profile = PublicWidgetView.AccountProfileName(account ? FixtureUid : null);
            EventManager.RegisterClassHandler(typeof(WebView2), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
            {
                var web = (WebView2)sender;
                if (Window.GetWindow(web) is not ProPigWindow { SurfaceName: MarketWidget.Title } and not ProPigWindow { Title: MarketDetailTitle }) return;
                web.CoreWebView2InitializationCompleted += (_, ready) =>
                {
                    if (ready.IsSuccess) Serve(web.CoreWebView2, seed: false);
                };
            }));
        }

        private void Serve(CoreWebView2 core, bool seed)
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += (_, request) =>
            {
                if (!seed && ServePublicQuote(core, request)) return;
                if (!WidgetWebHost.IsEntry(new Uri(route), request.Request.Uri)) return;
                if (!seed) Loads++;
                if (!seed && core.Profile.ProfileName == profile && core.Environment.UserDataFolder == PreviousFolder) ProfileMatches++;
                var html = FixtureHtml(seed);
                request.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            };
        }

        private bool ServePublicQuote(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs request)
        {
            var quote = request.Request.Uri switch
            {
                MarketWidget.QuoteOrigin + MarketWidget.DomesticPath => "Fixture KOSPI 2,600.00",
                MarketWidget.QuoteOrigin + MarketWidget.OverseasPath => "Fixture S&P 500 5,600.00",
                MarketWidget.QuoteOrigin + MarketWidget.CryptoPath => "Fixture BTC 90,500,000 KRW",
                _ => null,
            };
            if (quote == null) return false;
            var html = $"<!doctype html><meta charset=utf-8><main>{quote}</main>";
            request.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                PublicFails ? 503 : 200, PublicFails ? "Service Unavailable" : "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            return true;
        }

        internal async Task SeedPreviousProfile()
        {
            var web = new WebView2();
            var shell = new Window { Content = web, Width = 100, Height = 100, ShowActivated = false, ShowInTaskbar = false };
            shell.Show();
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: PreviousFolder);
                var options = environment.CreateCoreWebView2ControllerOptions();
                options.ProfileName = profile;
                await web.EnsureCoreWebView2Async(environment, options);
                Serve(web.CoreWebView2, seed: true);
                web.CoreWebView2.Navigate(route);
                await WaitForAsync(async () => await web.ExecuteScriptAsync("window.fixtureRead === true") == "true",
                    "The previous named profile must hold a synthetic encrypted IndexedDB entry.");
            }
            finally { web.Dispose(); shell.Close(); }
        }

        private string FixtureHtml(bool seed) => $$$"""
            <!doctype html><meta charset=utf-8><main data-market-settings>시세 연결 설정</main><script>
            const open = indexedDB.open('geuttun-market', 1), scope = 'guest', expected = '{{{(account ? "fixture-account" : "fixture-guest")}}}';
            open.onupgradeneeded = () => open.result.createObjectStore('connections');
            const encode = new TextEncoder();
            window.fixtureCommands = [];
            chrome.webview.addEventListener('message', ({data}) => {
              if (data.type === 'market-command' && data.version === 1 && data.id === window.__geuttunNativeMarket?.id)
                window.fixtureCommands.push(data.action);
            });
            open.onsuccess = async () => {
              const db = open.result;
              if ({{{(seed ? "true" : "false")}}}) {
                const key = await crypto.subtle.generateKey({name:'AES-GCM', length:256}, false, ['encrypt','decrypt']);
                const iv = crypto.getRandomValues(new Uint8Array(12));
                const ciphertext = await crypto.subtle.encrypt({name:'AES-GCM', iv, additionalData:encode.encode(scope)},key,encode.encode(expected));
                const write = db.transaction('connections','readwrite');
                write.objectStore('connections').put({sealed:{key,iv,ciphertext}},scope);
                write.oncomplete = () => { window.fixtureRead = true; db.close(); };
                return;
              }
              const get = db.transaction('connections','readonly').objectStore('connections').get(scope);
              get.onsuccess = async () => {
                const sealed = get.result?.sealed;
                if (sealed) {
                  const value = await crypto.subtle.decrypt({name:'AES-GCM',iv:sealed.iv,additionalData:encode.encode(scope)},sealed.key,sealed.ciphertext);
                  window.fixtureRead = new TextDecoder().decode(value) === expected;
                }
                db.close();
                const update = () => publishMarket({{{(account ? "2345.5" : "1234.5")}}}, window.fixtureRead ? '{{{Outcome}}}' : 'failed',
                  '{{{Symbol}}}', {{{ListRevision}}});
                if (!{{{(account ? "true" : "false")}}}) { update(); return; }
                const requestId = crypto.randomUUID();
                chrome.webview.addEventListener('message', ({data}) => {
                  if (data.type !== 'workspace-session' || data.requestId !== requestId || data.uid !== '{{{FixtureUid}}}') return;
                  chrome.webview.postMessage({ type:'workspace-connected', version:1, requestId });
                  update();
                });
                chrome.webview.postMessage({type:'workspace-ready', version:1, requestId});
              };
            };
            function publishMarket(close, status, code = 'KOSPI', listRevision = 12) {
              const id = window.__geuttunNativeMarket?.id;
              if (!id) return;
              const item = code === 'KOSPI' ? {code,name:'코스피',kind:'index'} :
                {code,name:({'005930':'삼성전자','000660':'SK하이닉스','035420':'NAVER'})[code],kind:'stock'};
              chrome.webview.postMessage({type:'market-snapshot',version:1,id,snapshot:{
                watchlist:[item], listRevision, status,
                quotes:status==='ready'||status==='partial'?[{code,close,change:1.2,date:'2024-01-04',quotedAt:{{{FixtureQuoteTime}}}}]:[]
              }});
            }
            function publishPartialMarket() {
              const id = window.__geuttunNativeMarket.id;
              chrome.webview.postMessage({type:'market-snapshot',version:1,id,snapshot:{
                watchlist:[{code:'KOSPI',name:'코스피',kind:'index'},{code:'KOSDAQ',name:'코스닥',kind:'index'}],
                listRevision:12, status:'partial',
                quotes:[{code:'KOSDAQ',close:877.5,change:null,date:'2024-01-04',quotedAt:{{{FixtureQuoteTime}}}}]
              }});
            }
            </script>
            """;
    }
}
