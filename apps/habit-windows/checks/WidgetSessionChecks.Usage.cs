using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;
using Forms = System.Windows.Forms;

internal static partial class WidgetSessionChecks
{
    private const BindingFlags UsageFixtureMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void CheckNativeUsageWindows()
    {
        CheckUsageModel();
        var profile = Directory.CreateTempSubdirectory("propig-usage-check-");
        File.WriteAllText(Path.Combine(profile.FullName, ".usage-fixture"), profile.Name);
        try
        {
            foreach (var phase in new[] { "usage-guest", "usage-open", "usage-restore", "usage-restore", "usage-signout", "usage-guest", "usage-return" })
                DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live {phase} \"{profile.FullName}\"{(phase == "usage-guest" ? "" : " --account")}", 95000);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static void PrepareUsageFixture(string phase, string directory)
    {
        var profile = new DirectoryInfo(Path.GetFullPath(directory));
        Check(DesktopLayerChecks.OnFixtureDesktop() &&
            profile.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
            profile.Name.StartsWith("propig-usage-check-", StringComparison.Ordinal) &&
            !profile.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            File.ReadAllText(Path.Combine(profile.FullName, ".usage-fixture")) == profile.Name,
            "Usage checks require their own temporary profile on an unswitched desktop.");
        if (phase != "usage-guest" || File.Exists(Path.Combine(directory, "widget-state.json"))) return;
        var store = new WidgetLayoutStore(directory, null);
        store.ReadOrUpdate(layout =>
        {
            layout.GuestWidgets.Add("usage"); // Old or corrupt selections must not grant guest access.
            layout.OpenWidgets["unrelated-usage-account"] = ["usage"];
            var placement = layout.Placement("usage");
            placement.Width = 240;
            placement.Height = 326;
            placement.ScalePercent = 125;
            placement.HiddenParts = ["credits"];
        });
        store.Preferences(choices =>
        {
            choices.PcDevices[FixtureUid] = new() { ShareItems = new(false, true, false) };
            choices.PcDevices["unrelated-usage-account"] = new()
                { ManualGemini = new("antigravity", "MANUAL", 99, 98, null, null) };
        });
    }

    private static void CheckUsageModel()
    {
        var now = new DateTimeOffset(2026, 4, 2, 3, 4, 0, TimeSpan.Zero);
        var quota = new PcProvider("claude", "OK", 25, 60, now.ToUnixTimeMilliseconds(),
            now.AddDays(2).ToUnixTimeMilliseconds(), now.AddMinutes(-2).ToUnixTimeMilliseconds(), "connected");
        var partial = NativeUsageModel.Current(quota, now);
        Check(partial is { Short: null, Weekly: 60, Status: "OK" } &&
            NativeUsageModel.Reset(quota.ShortReset, now) == "갱신 대기" &&
            NativeUsageModel.Pace(partial, null, now).Contains("하루 약"), "An elapsed quota cannot masquerade as live. Weekly pace remains.");
        var dimmed = NativeUsageModel.Current(quota with { MeasuredAt = now.AddMinutes(-16).ToUnixTimeMilliseconds() }, now);
        Check(dimmed is { Status: "OK", Weekly: 60 } && NativeUsageModel.Dimmed(dimmed, now) &&
            NativeUsageModel.Stamp(dimmed.MeasuredAt, now) == "16분 전 측정", "Readings older than ten minutes are dimmed with their age.");
        var stale = NativeUsageModel.Current(quota with { MeasuredAt = now.AddHours(-7).ToUnixTimeMilliseconds() }, now);
        Check(stale is { Status: "STALE", Short: null, Weekly: null } && NativeUsageModel.Stamp(stale.MeasuredAt, now).StartsWith("이전 측정") &&
            NativeUsageModel.Current(quota with { AuthStatus = "signed-out" }, now) is { Status: "LOGIN", Weekly: null },
            "Past and signed-out values must never be presented as current limits.");
        Check(NativeUsageModel.Current(quota with { MeasuredAt = now.AddMinutes(2).ToUnixTimeMilliseconds() }, now)
            is { Status: "STALE", MeasuredAt: null } && NativeUsageModel.State("codex", new("codex", "INSTALL", null, null, null, null)) == "CLI 설치 필요",
            "Future stamps are discarded and missing tools have a distinct state.");
        var guidance = new (PcProvider Provider, string Message)[]
        {
            (quota with { Status = "SETUP" }, "자동 확인 켜기"),
            (quota with { Status = "WAIT" }, "확인하는 중"),
            (quota with { Status = "STALE" }, "한 번 실행하면"),
            (quota with { Status = "NONE" }, "계정 한도가 없습니다"),
            (quota with { Source = "api-expired" }, "토큰이 만료되어 마지막 값"),
            (quota with { Status = "WAIT", AuthStatus = "signed-out" }, "로그인한 뒤 작업을 실행")
        };
        Check(guidance.All(item => NativeUsageModel.Guidance("claude", NativeUsageModel.Current(item.Provider, now)).Contains(item.Message)),
            "Claude's login, automatic check and renewal instructions.");
        Console.WriteLine("PASS AI quota projection, remaining windows, reset, dimming, stale and Claude automatic-check guidance.");
    }

    private sealed class UsageFixture
    {
        internal readonly FirebaseHabits Firebase;
        internal readonly PcWidgetHub Hub;
        internal readonly List<string> Commands = [];
        internal readonly List<PcSnapshot?> Transfers = [];
        internal int Reads { get; private set; }
        internal bool Partial, Automatic, Stale, ShortExpired;
        internal double CodexWeekly = 42;
        internal TaskCompletionSource? HeldTransfer;

        internal UsageFixture(HabitApp controller)
        {
            var type = typeof(HabitApp);
            T Field<T>(string name) => (T)type.GetField(name, UsageFixtureMembers)!.GetValue(controller)!;
            Firebase = Field<FirebaseHabits>("firebase");
            var update = type.GetMethod("UpdateDevice", UsageFixtureMembers)!
                .CreateDelegate<Func<string, Action<PcDeviceLink>, PcDeviceLink>>(controller);
            Hub = new(() => Firebase.Uid, Write, () => Field<Choices>("choices").PcDevices, update,
                controller.ActivatePanel, Field<CancellationTokenSource>("lifetime").Token,
                accountSession: Firebase.MemoSessionGuard, sampleUsage: Sample, configureStatusLine: StatusLine, configureClaudeAuto: AutoCheck);
            Field<PcWidgetHub>("pcWidgets").Dispose();
            type.GetField("pcWidgets", UsageFixtureMembers)!.SetValue(controller, Hub);
        }

        private Task Write(string account, Guid device, PcSnapshot? payload, CancellationToken cancel)
        {
            Check(account == FixtureUid, "Only the isolated account may publish a snapshot.");
            Transfers.Add(payload);
            return HeldTransfer?.Task.WaitAsync(cancel) ?? Task.CompletedTask;
        }

        private string StatusLine(string provider, bool remove)
        {
            Commands.Add(provider + (remove ? "/remove" : "/connect"));
            return "합성 상태줄 동작을 처리했습니다.";
        }

        private string AutoCheck(bool enabled)
        {
            Commands.Add(enabled ? "claude/auto-on" : "claude/auto-off");
            return "합성 자동 확인 동작을 처리했습니다.";
        }

        private PcUsage Sample()
        {
            Reads++;
            var now = DateTimeOffset.UtcNow;
            var observed = (Stale ? now.AddHours(-7) : now.AddMinutes(-1)).ToUnixTimeMilliseconds();
            var shortReset = now.AddMinutes(ShortExpired ? -1 : 15).ToUnixTimeMilliseconds();
            var weeklyReset = now.AddDays(2).ToUnixTimeMilliseconds();
            PcProvider[] providers =
            [
                Partial ? new("codex", "INSTALL", null, null, null, null) :
                    new PcProvider("codex", "OK", 16, CodexWeekly, shortReset, weeklyReset, observed) { Plan = "ChatGPT Pro" },
                Partial ? new("claude", "ERROR", null, null, null, null, AuthStatus: "unavailable") :
                    new PcProvider("claude", "OK", 20, 66, shortReset, weeklyReset, observed, "connected") { Plan = "Claude Max" },
                Automatic ? new("antigravity", "OK", 55, 80, shortReset, weeklyReset, observed) :
                    new("antigravity", "IDE", null, null, null, null)
            ];
            return new(observed, providers, [new("2026-01-02", 300), new("2026-01-03", null)],
                [new("2026-01-01", "2026-02-01")], Partial ? null : [new("2026-01-03", 588)]);
        }
    }

    private static async Task CheckUsagePhase(Application app, HabitApp controller, string phase, string directory, UsageFixture fixture)
    {
        ProPigWindow? Window() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == "AI 사용량");
        var entry = WidgetEntry.ForSurface(DesktopSurface.Usage);
        var layout = new WidgetLayoutStore(directory, null);
        if (phase == "usage-guest")
        {
            controller.ActivatePanel("usage");
            Check(Window() == null && fixture.Reads == 0 && fixture.Commands.Count == 0 && !entry.CanOpen(null) &&
                LegacyWidgetFixtures.Catalog.ToRestore(layout.ReadOrUpdate(), null).All(item => item.Id != "usage"),
                "Guest entry points and stale layout entries must not open AI usage.");
            Console.WriteLine("PASS guest AI usage authorization and no sampling.");
            return;
        }
        if (phase == "usage-signout")
        {
            await WaitFor(() => Window() != null, "The isolated account must restore before signing out.");
            var signOut = typeof(HabitApp).GetMethod("SignOut", UsageFixtureMembers)!;
            await (Task)signOut.Invoke(controller, null)!;
            Check(Window() == null && fixture.Firebase.Uid == null && !File.Exists(Path.Combine(directory, "session.bin")) &&
                LegacyWidgetFixtures.Catalog.ToRestore(layout.ReadOrUpdate(), FixtureUid).Contains(entry),
                "Signing out closes account usage and retains its separate layout.");
            Console.WriteLine("PASS real Windows logout switches to guest without changing the account layout.");
            return;
        }
        if (phase == "usage-open")
        {
            Check(Window() == null, "The usage window from a different account is ignored.");
            controller.ActivatePanel("main");
            Visuals<TextBox>(app.MainWindow).Single(input => input.IsVisible).Text = "AI 사용량";
            app.MainWindow.UpdateLayout();
            ClickButton(NamedButton(app.MainWindow, "AI 사용량 열기"));
        }
        await WaitFor(() => Window() is { IsVisible: true }, "The usual catalog or offline saved layout must open AI usage.");
        var window = Window()!;
        var usage = Visuals<NativeUsage>(window).Single();
        await WaitFor(() => usage.IsReady, "The active native view must receive its fixture sample.");
        bool Text(NativeUsage view, string label) => Visuals<TextBlock>(view).Any(block => block.IsVisible && block.Text.Contains(label, StringComparison.Ordinal));
        Expander Section(NativeUsage view, string label) => Visuals<Expander>(view).Single(part => AutomationProperties.GetName(part) == label);
        Check(Math.Abs(window.ActualWidth - 240) < 2 && Math.Abs(window.ActualHeight - 326) < 2 &&
            ((FrameworkElement)usage.Content).LayoutTransform is ScaleTransform { ScaleX: 1.25 } &&
            !Visuals<WebView2>(window).Any() && Text(usage, "7일 잔여 42%") && Text(usage, "Claude Code 최근 7일 토큰") &&
            Text(usage, "Claude Code 상태줄에서 수집") && Text(usage, "ChatGPT Pro") && Text(usage, "Claude Max") &&
            !Section(usage, "Codex 초기화권").IsVisible && !Text(usage, "주간 잔여 98%"),
            "Narrow account usage must render native quotas, history, scope and saved presentation settings.");
        if (phase != "usage-open")
        {
            Check(!window.IsActive && Text(usage, "주간 잔여 72%") &&
                LegacyWidgetFixtures.Catalog.ToRestore(layout.ReadOrUpdate(), FixtureUid).Contains(entry),
                "Cold offline processes restore only the account's note and window without taking focus.");
            Console.WriteLine($"PASS {phase} offline WPF AI usage, account note, window options, focus and no WebView2 in PID {Environment.ProcessId}.");
            return;
        }

        window.RequestClose();
        OpenUsageFromTray(controller);
        await WaitFor(() => Window() is { IsVisible: true }, "The tray must reopen the existing registered widget.");
        window = Window()!;
        usage = Visuals<NativeUsage>(window).Single();
        var guard = fixture.Firebase.MemoSessionGuard(FixtureUid);
        await fixture.Hub.Execute("ai-panel", window, FixtureUid, () => { guard(); return true; });
        Check(ReferenceEquals(window, Window()), "The existing AI panel command must find the native window.");

        usage.ApplyPresentation(new() { ScalePercent = 125, HiddenParts = ["history"] });
        var credits = Section(usage, "Codex 초기화권");
        credits.IsExpanded = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(!Text(usage, "최근 7일 토큰") && Text(usage, "지급 2026-01-01") && Text(usage, "만료 2026-02-01"),
            "The history and credits switches remain independent.");
        usage.ApplyPresentation(layout.ReadOrUpdate().Placement("usage"));

        var notes = Section(usage, "사용량 직접 기록");
        notes.IsExpanded = true;
        window.UpdateLayout();
        var shortInput = Visuals<TextBox>(notes).Single(input => AutomationProperties.GetName(input) == "Antigravity 5시간 잔여 (%)");
        var weeklyInput = Visuals<TextBox>(notes).Single(input => AutomationProperties.GetName(input) == "Antigravity 주간 잔여 (%)");
        static Border Outline(TextBox input) => ((Grid)VisualTreeHelper.GetParent(input)).Children.OfType<Border>().Single();
        static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;
        static bool HasOutline(TextBox input) => Outline(input) is { IsVisible: true, IsHitTestVisible: false } outline &&
            outline.BorderThickness.Left == 2 && ColorOf(outline.BorderBrush) == ColorOf((Brush)input.FindResource("GeuttunBrushChromeFocusRing"));
        shortInput.BringIntoView();
        SetCalendarFocus(new WindowInteropHelper(window).Handle);
        Keyboard.Focus(shortInput);
        shortInput.Text = "101";
        ClickButton(NamedButton(notes, "잔여량 저장"));
        Check(Text(usage, "0~100"), "Invalid amounts are rejected before dispatching the note action.");
        shortInput.Text = "18.5";
        weeklyInput.Text = "72";
        foreach (var theme in Enum.GetValues<WidgetTheme>())
        {
            controller.ThemeResources.Apply(theme, theme == WidgetTheme.Paper ? "plum" : "sky", WidgetThemeChecks.FixtureFont);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(Text(usage, "7일 잔여 42%") && shortInput.IsKeyboardFocused && HasOutline(shortInput) &&
                shortInput.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont, StringComparison.OrdinalIgnoreCase) &&
                shortInput.Text == "18.5", "Theme and Korean font changes retain focus and typed notes.");
            if (theme == WidgetTheme.Paper)
                Check(ColorOf(shortInput.BorderBrush) == ColorOf((Brush)shortInput.FindResource("HabitControlLine")) &&
                    ColorOf(shortInput.BorderBrush) != ColorOf(shortInput.Background), "Paper retains the themed input boundary.");
        }
        Check(shortInput.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && weeklyInput.IsKeyboardFocused &&
            HasOutline(weeklyInput) && !Outline(shortInput).IsVisible, "Tab moves the focus outline to the next usage input.");
        await Task.Delay(NativeUsageModel.PollInterval + TimeSpan.FromMilliseconds(150));
        Check(shortInput.Text == "18.5", "The visible sampler must not overwrite the focused draft.");
        ClickButton(NamedButton(notes, "잔여량 저장"));
        await WaitFor(() => Text(usage, "주간 잔여 72%"), "The Antigravity note must use the existing per-account setting.");
        ClickButton(NamedButton(notes, "기록 비우기"));
        await WaitFor(() => shortInput.Text == "" && Text(usage, "IDE에서 직접 기록 가능"), "Clearing a note restores the collector's status.");
        shortInput.Text = "18.5";
        weeklyInput.Text = "72";
        ClickButton(NamedButton(notes, "잔여량 저장"));

        async Task Paused(Action stop, Action resume, string state)
        {
            stop();
            var reads = fixture.Reads;
            await Task.Delay(NativeUsageModel.PollInterval + TimeSpan.FromMilliseconds(180));
            Check(fixture.Reads == reads, $"The {state} window must stop sampling.");
            resume();
            await WaitFor(() => fixture.Reads > reads, $"Returning from {state} must sample again.");
        }
        fixture.Partial = true;
        fixture.Automatic = true;
        await Paused(() => window.SetWidgetCollapsed(true), () => window.SetWidgetCollapsed(false), "folded");
        Check(Text(usage, "CLI 설치 필요") && Text(usage, "조회 실패") && Text(usage, "5시간 잔여 55%") &&
            Text(usage, "Claude Code 일별 토큰을 확인하지 못했습니다"), "One provider's failure must preserve other providers and distinguish missing history.");
        fixture.Partial = false;
        fixture.Automatic = false;
        fixture.Stale = true;
        await Paused(window.Hide, window.Show, "hidden");
        Check(Text(usage, "이전 측정") && !Text(usage, "7일 잔여 42%") && Text(usage, "주간 잔여 72%"),
            "Old automatic quotas must not look current; the account's manual record survives.");
        fixture.Stale = false;
        fixture.ShortExpired = true;
        await Paused(() => window.WindowState = WindowState.Minimized, () => window.WindowState = WindowState.Normal, "minimized");
        Check(Text(usage, "5시간 잔여 · 갱신 대기") && !Text(usage, "5시간 잔여 100%") && Text(usage, "7일 잔여 66%") && Text(usage, "직전 측정 20%"),
            "Only the expired window shows the previous measurement, with the weekly window intact.");
        fixture.ShortExpired = false;

        var caption = window.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "이 PC 연결 설정"));
        caption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, caption));
        var settings = Section(usage, "이 PC 연결 설정");
        Check(settings.IsExpanded, "The existing caption entry must open native PC connection settings.");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        var alias = Visuals<TextBox>(settings).Single(input => AutomationProperties.GetName(input) == "웹에 표시할 PC 별칭");
        alias.BringIntoView();
        SetCalendarFocus(new WindowInteropHelper(window).Handle);
        Keyboard.Focus(alias);
        foreach (var colors in new WidgetSystemColors[]
        {
            new(Colors.Black, Colors.White, Colors.Black, Colors.Yellow, Colors.Black),
            new(Colors.White, Colors.Black, Colors.White, Colors.Navy, Colors.White)
        })
        {
            controller.ThemeResources.UpdateSystemColors(colors);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(alias.IsKeyboardFocused && HasOutline(alias) && ColorOf(Outline(alias).BorderBrush) == colors.WindowText &&
                ColorOf(alias.Background) == colors.Control &&
                ColorOf(alias.CaretBrush) == colors.WindowText, "The keyboard outline and caret follow dark and light high-contrast resources.");
        }
        controller.ThemeResources.UpdateSystemColors(null);
        Console.WriteLine("PASS native AI usage inputs keep their themed keyboard outline, Paper boundary and high-contrast caret.");
        var actions = new[] { "Claude Code 자동 확인 켜기", "Claude Code 자동 확인 끄기", "Claude Code 상태줄 연결 해제", "Antigravity CLI 연결", "Antigravity CLI 연결 해제" };
        for (var index = 0; index < actions.Length; index++)
        {
            var button = NamedButton(settings, actions[index]);
            button.BringIntoView();
            window.UpdateLayout();
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            var count = index + 1;
            await WaitFor(() => fixture.Commands.Count == count, "Usage controls must support UI Automation invocation.");
        }
        Check(fixture.Commands.SequenceEqual(["claude/auto-on", "claude/auto-off", "claude/remove", "antigravity/connect", "antigravity/remove"]),
            "Only explicitly invoked consent, connect and disconnect gestures reach the synthetic receivers.");
        var share = Visuals<CheckBox>(settings).Single(box => Equals(box.Content, "내 계정의 웹에서 이 PC 보기"));
        share.IsChecked = true;
        share.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent, share));
        await WaitFor(() => fixture.Transfers.Count != 0, "The opt-in must use the existing selected-field sharing path.");
        Check(fixture.Transfers[0] is { Usage: not null, Sensors: null, Mirabox: null, MiraboxN4: null, System.Cpu: null } &&
            fixture.Transfers[0]!.SharedItems == new PcShareItems(false, true, false), "Only the chosen usage snapshot is shared.");
        fixture.HeldTransfer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var countBefore = fixture.Transfers.Count;
        ClickButton(NamedButton(notes, "잔여량 저장"));
        await WaitFor(() => fixture.Transfers.Count > countBefore, "The original view's note acknowledgement is held in flight.");
        try
        {
            await fixture.Firebase.RestoreAsync();
        }
        catch (HttpRequestException) { }
        var readsBefore = fixture.Reads;
        var oldView = usage;
        ClickButton(NamedButton(settings, "Claude Code 자동 확인 켜기"));
        Check(fixture.Commands.Count == 5, "An old same-UID generation cannot start another command.");
        window.RequestClose();
        fixture.CodexWeekly = 19;
        controller.ActivatePanel("usage");
        await WaitFor(() => Window() is { IsVisible: true }, "The same UID must reopen with a new generation.");
        var next = Visuals<NativeUsage>(Window()!).Single();
        fixture.HeldTransfer.TrySetResult();
        fixture.HeldTransfer = null;
        await WaitFor(() => Text(next, "7일 잔여 19%"), "The current view must display only its own sample.");
        Section(next, "사용량 직접 기록").IsExpanded = true;
        Window()!.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(fixture.Reads > readsBefore && !ReferenceEquals(oldView, next) && !Text(next, "직접 입력한 기록을 저장했습니다"),
            "A delayed result from the retired window must not appear in the current view.");
        fixture.Hub.ChangeSharing(FixtureUid, "share-off");
        Console.WriteLine("PASS native usage catalog, tray and AI action, WPF controls, polling lifecycle, chosen sharing fields and same-UID late result.");
    }

    private static void OpenUsageFromTray(HabitApp controller)
    {
        var menu = WidgetTrayMenu(controller);
        var widgets = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == "위젯");
        widgets.DropDownItems.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == "AI 사용량 · 열기").PerformClick();
    }

    private static Forms.ContextMenuStrip WidgetTrayMenu(HabitApp controller)
    {
        var tray = (WidgetTray)typeof(HabitApp).GetField("tray", UsageFixtureMembers)!.GetValue(controller)!;
        var menu = (Forms.ContextMenuStrip)typeof(WidgetTray).GetField("menu", UsageFixtureMembers)!.GetValue(tray)!;
        typeof(Forms.ToolStripDropDown).GetMethod("OnOpening", UsageFixtureMembers)!.Invoke(menu, [new CancelEventArgs()]);
        return menu;
    }
}
