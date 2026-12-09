using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed class NativeUsage : ScrollViewer, IDisposable
{
    private readonly ProPigWindow owner;
    private readonly PcWidgetHub hub;
    private readonly string account;
    private readonly Action checkSession;
    private readonly Func<bool> sessionReady;
    private readonly TimeProvider time;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = NativeUsageModel.PollInterval };
    private readonly StackPanel panel = new() { Margin = new Thickness(10, 8, 10, 10) };
    private readonly TextBlock measured = Label("이 PC에서 사용량을 수집하는 중입니다.", muted: true);
    private readonly TextBlock readStatus = Label("", muted: true);
    private readonly TextBlock noteStatus = Label("", muted: true);
    private readonly TextBlock commandStatus = Label("", muted: true);
    private readonly TextBlock refreshStatus = Label("", muted: true);
    private readonly StackPanel history = new();
    private readonly ProviderCard[] providers;
    private readonly TokenHistory codexHistory = new("Codex");
    private readonly TokenHistory claudeHistory = new("Claude Code");
    private readonly StackPanel creditRows = new();
    private readonly Expander credits, settings;
    private readonly TextBox shortInput = Input("Antigravity 5시간 잔여 (%)");
    private readonly TextBox weeklyInput = Input("Antigravity 주간 잔여 (%)");
    private readonly Button save, clear;
    private readonly List<Button> commands = [];
    private PcReset[]? shownCredits;
    private bool busy, disposed, applyingManual, manualDirty;

    internal bool IsReady { get; private set; }

    internal NativeUsage(ProPigWindow owner, PcWidgetHub hub, string account, Action checkSession, Func<bool> sessionReady,
        TimeProvider? time = null)
    {
        this.owner = owner;
        this.hub = hub;
        this.account = account;
        this.checkSession = checkSession;
        this.sessionReady = sessionReady;
        this.time = time ?? TimeProvider.System;
        SetResourceReference(StyleProperty, "HabitScrollViewer");
        SetResourceReference(FontFamilyProperty, "GeuttunFontSans");
        SetResourceReference(ForegroundProperty, "HabitText");
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        AutomationProperties.SetName(this, "AI 사용량");
        foreach (var status in new[] { readStatus, noteStatus, commandStatus, refreshStatus })
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Content = panel;
        panel.Children.Add(measured);
        panel.Children.Add(readStatus);
        var refresh = new WrapPanel();
        AddButton(refresh, "지금 새로고침", () => Run("usage-refresh"));
        panel.Children.Add(refresh);
        panel.Children.Add(refreshStatus);
        providers =NativeUsageModel.Providers.Select(item => new ProviderCard(item.Id, item.Name, item.Note)).ToArray();
        foreach (var provider in providers) panel.Children.Add(provider.Body);
        history.Children.Add(codexHistory.Body);
        history.Children.Add(claudeHistory.Body);
        panel.Children.Add(history);
        credits = Section("Codex 초기화권", creditRows);
        panel.Children.Add(credits);

        var note = new StackPanel { Children = { Label("Antigravity IDE에서 확인한 값을 기록할 수 있습니다. 최신 CLI 한도가 있으면 그 값을 표시합니다.", muted: true),
            Label("5시간 잔여 (%)"), WidgetPresentation.WithInputFocusOutline(shortInput),
            Label("주간 잔여 (%)"), WidgetPresentation.WithInputFocusOutline(weeklyInput) } };
        var noteButtons = new WrapPanel();
        save = AddButton(noteButtons, "잔여량 저장", SaveNote);
        clear = AddButton(noteButtons, "기록 비우기", () => Run("note/antigravity/-/-"));
        note.Children.Add(noteButtons);
        note.Children.Add(noteStatus);
        panel.Children.Add(Section("사용량 직접 기록", note));
        shortInput.TextChanged += ManualChanged;
        weeklyInput.TextChanged += ManualChanged;

        var connection = new StackPanel();
        connection.Children.Add(hub.ConnectionSettings(account, CanRun));
        connection.Children.Add(Heading("AI 사용량 연결"));
        connection.Children.Add(Label("Codex는 이 PC의 Codex 기록과 로그인한 ChatGPT 계정에서 Codex 한도를 읽습니다. " +
            "Claude Code는 자동 확인을 켜면 이 PC의 Claude Code 로그인 토큰으로 Anthropic에서 한도를 읽습니다. 토큰은 Anthropic 말고는 어디에도 보내거나 저장하지 않습니다. " +
            "Gemini(Antigravity)의 한도는 연결한 CLI의 상태줄이 갱신합니다.", muted: true));
        var claudeButtons = new WrapPanel();
        AddButton(claudeButtons, "Claude Code 자동 확인 켜기", () => Run("claude-auto/on"));
        AddButton(claudeButtons, "Claude Code 자동 확인 끄기", () => Run("claude-auto/off"));
        AddButton(claudeButtons, "Claude Code 상태줄 연결 해제", () => Run("statusline/claude/remove"));
        connection.Children.Add(claudeButtons);
        var antigravityButtons = new WrapPanel();
        AddButton(antigravityButtons, "Antigravity CLI 연결", () => Run("statusline/antigravity/connect"));
        AddButton(antigravityButtons, "Antigravity CLI 연결 해제", () => Run("statusline/antigravity/remove"));
        connection.Children.Add(antigravityButtons);
        connection.Children.Add(commandStatus);
        settings = Section("이 PC 연결 설정", connection);
        panel.Children.Add(settings);
        Paint(null);

        timer.Tick += (_, _) => Poll();
        Loaded += ActivityChanged;
        Unloaded += ActivityChanged;
        IsVisibleChanged += (_, _) => UpdateActivity();
        owner.StateChanged += ActivityChanged;
        owner.WidgetCollapseChanged += UpdateActivity;
        UpdateCommands();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        var scale = WidgetPresentation.ValidScale(placement.ScalePercent) / 100d;
        panel.LayoutTransform = new ScaleTransform(scale, scale);
        history.Visibility = placement.IsVisible("history") ? Visibility.Visible : Visibility.Collapsed;
        credits.Visibility = placement.IsVisible("credits") ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void OpenSettings()
    {
        if (!CanRun()) return;
        settings.IsExpanded = true;
        settings.BringIntoView();
        settings.Focus();
    }

    private bool CanObserve()
    {
        if (disposed || !IsLoaded || !IsVisible || owner.IsWidgetCollapsed || owner.WindowState == WindowState.Minimized) return false;
        try { checkSession(); return true; }
        catch (OperationCanceledException) { return false; }
    }

    private bool CanRun() => sessionReady() && CanObserve();

    private void ActivityChanged(object? sender, EventArgs args) => UpdateActivity();

    private void UpdateActivity()
    {
        if (!CanObserve()) { timer.Stop(); UpdateCommands(); return; }
        if (timer.IsEnabled) return;
        Poll();
        timer.Start();
    }

    private void Poll()
    {
        if (!CanObserve()) { timer.Stop(); UpdateCommands(); return; }
        try
        {
            if (hub.ReadNativeUsage(account, CanObserve) is { } sample)
            {
                Paint(sample.Usage);
                LoadManual(sample.Manual);
                readStatus.Text = "";
                IsReady = true;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (CanObserve()) readStatus.Text = IsReady ? "사용량을 다시 확인하지 못했습니다. 이전 측정을 표시합니다." : "사용량을 확인하지 못했습니다.";
        }
        UpdateCommands();
    }

    private void Paint(PcUsage? usage)
    {
        var now = time.GetLocalNow();
        var stamp = NativeUsageModel.Stamp(usage?.UpdatedAt, now);
        measured.Text = usage == null ? "이 PC에서 사용량을 수집하는 중입니다." :
            stamp.Length == 0 ? "이 PC에서 수집한 사용량" : "이 PC의 사용량 · " + stamp;
        foreach (var provider in providers)
            provider.Show(usage?.Providers.FirstOrDefault(item => item.Id == provider.Id), usage?.UpdatedAt, now);
        codexHistory.Show(usage?.Daily ?? []);
        claudeHistory.Show(usage?.ClaudeDaily);
        var rows = usage?.Resets ?? [];
        if (shownCredits != null && shownCredits.SequenceEqual(rows)) return;
        shownCredits = rows;
        creditRows.Children.Clear();
        creditRows.Children.Add(Label(rows.Length == 0 ? "수집된 초기화권 내역이 없습니다." : $"지급 내역 {rows.Length}건"));
        foreach (var row in rows)
            creditRows.Children.Add(Label($"지급 {row.Granted} · " + (row.Expires == null ? "만료일 표시 없음" : $"만료 {row.Expires}"), muted: true));
    }

    private void LoadManual(PcProvider? manual)
    {
        if (manualDirty || busy) return;
        applyingManual = true;
        var shortText = manual?.Short?.ToString(CultureInfo.InvariantCulture) ?? "";
        var weeklyText = manual?.Weekly?.ToString(CultureInfo.InvariantCulture) ?? "";
        if (shortInput.Text != shortText) shortInput.Text = shortText;
        if (weeklyInput.Text != weeklyText) weeklyInput.Text = weeklyText;
        applyingManual = false;
    }

    private void ManualChanged(object sender, TextChangedEventArgs args)
    {
        if (!applyingManual) manualDirty = true;
        UpdateCommands();
    }

    private void SaveNote()
    {
        var first = shortInput.Text.Trim();
        var second = weeklyInput.Text.Trim();
        var rawShort = first.Length == 0 ? "-" : first;
        var rawWeekly = second.Length == 0 ? "-" : second;
        if (first == "-" || second == "-" || !PcWidgetHub.TryUsageAmount(rawShort, out _) || !PcWidgetHub.TryUsageAmount(rawWeekly, out _))
        {
            noteStatus.Text = "잔여량은 0~100 사이로 입력해 주세요.";
            return;
        }
        Run($"note/antigravity/{rawShort}/{rawWeekly}");
    }

    private async void Run(string target)
    {
        if (busy || !CanRun()) return;
        var editsNote = target.StartsWith("note/", StringComparison.Ordinal);
        var status = editsNote ? noteStatus : target == "usage-refresh" ? refreshStatus : commandStatus;
        busy = true;
        status.Text = "";
        UpdateCommands();
        try
        {
            var message = await hub.Execute(target, owner, account, CanRun);
            if (!CanObserve()) return;
            status.Text = message;
            if (editsNote) manualDirty = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException)
        {
            if (CanObserve()) status.Text = "동작을 완료하지 못했습니다. 다시 시도해 주세요.";
        }
        finally
        {
            busy = false;
            if (CanObserve()) Poll();
            else UpdateCommands();
        }
    }

    private void UpdateCommands()
    {
        var enabled = !busy && CanRun();
        foreach (var button in commands) button.IsEnabled = enabled;
        shortInput.IsReadOnly = weeklyInput.IsReadOnly = !enabled;
        save.IsEnabled = enabled && (!string.IsNullOrWhiteSpace(shortInput.Text) || !string.IsNullOrWhiteSpace(weeklyInput.Text));
        clear.IsEnabled = enabled;
    }

    private Button AddButton(Panel target, string title, Action action)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 4, 4, 0), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(StyleProperty, "HabitButton");
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => action();
        commands.Add(button);
        target.Children.Add(button);
        return button;
    }

    private static TextBox Input(string title)
    {
        var box = new TextBox { MaxLength = 18, Margin = new Thickness(0, 2, 0, 4), Padding = new Thickness(5, 2, 5, 2) };
        AutomationProperties.SetName(box, title);
        return box;
    }

    private static Expander Section(string title, UIElement body)
    {
        var expander = new Expander { Header = Heading(title), Content = body, Margin = new Thickness(0, 7, 0, 0) };
        AutomationProperties.SetName(expander, title);
        return expander;
    }

    private static TextBlock Heading(string text)
    {
        var label = Label(text);
        label.FontWeight = FontWeights.SemiBold;
        return label;
    }

    private static TextBlock Label(string text, bool muted = false)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, muted ? "HabitMuted" : "HabitText");
        return label;
    }

    private static ProgressBar Meter()
    {
        var bar = new ProgressBar { Height = 6, Focusable = false, Margin = new Thickness(0, 2, 0, 2) };
        bar.SetResourceReference(ForegroundProperty, "HabitMint");
        bar.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeProgressTrack");
        return bar;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        Loaded -= ActivityChanged;
        Unloaded -= ActivityChanged;
        owner.StateChanged -= ActivityChanged;
        owner.WidgetCollapseChanged -= UpdateActivity;
    }

    private sealed class ProviderCard
    {
        internal string Id { get; }
        internal Border Body { get; }
        private readonly TextBlock plan = Label("");
        private readonly TextBlock state = Label("", muted: true), auth = Label("", muted: true), guide = Label("", muted: true);
        private readonly TextBlock stamp = Label("", muted: true), pace = Label("", muted: true), source = Label("", muted: true);
        private readonly TextBlock spend = Label("");
        private readonly StackPanel quotas = new();
        private readonly Dictionary<string, LimitCard> cards = new(StringComparer.Ordinal);

        internal ProviderCard(string id, string name, string note)
        {
            Id = id;
            var heading = Heading(name);
            heading.FontSize = 16;
            plan.FontWeight = FontWeights.SemiBold;
            var local = new StackPanel();
            local.Children.Add(heading);
            local.Children.Add(Label(note, muted: true));
            local.Children.Add(plan);
            foreach (var row in new UIElement[] { state, quotas, spend, auth, source, pace, guide, stamp })
                local.Children.Add(row);
            Body = new Border { Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 8, 0, 0),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = local };
            Body.SetResourceReference(BorderBrushProperty, "HabitLine");
            Body.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeControlFill");
            AutomationProperties.SetAutomationId(Body, "usage-" + id);
        }

        internal void Show(PcProvider? raw, long? updated, DateTimeOffset now)
        {
            var provider = NativeUsageModel.Current(raw, now);
            plan.Text = provider?.Plan ?? "구독 플랜 미확인";
            state.Text = NativeUsageModel.State(Id, provider);
            var available = provider?.Status is "OK" or "MANUAL";
            var windows = available ? NativeUsageModel.Windows(provider!) : [];
            // The 5-hour and weekly windows first, then per-model windows in the order the provider sent them.
            var ordered = windows.OrderBy(limit => limit.Id switch { "5h" => 0, "7d" => 1, _ => 2 }).ToArray();
            if (!cards.Keys.SequenceEqual(ordered.Select(limit => limit.Id)))
            {
                cards.Clear();
                quotas.Children.Clear();
                foreach (var limit in ordered)
                {
                    var card = new LimitCard();
                    cards[limit.Id] = card;
                    quotas.Children.Add(card.Body);
                }
            }
            foreach (var limit in ordered) cards[limit.Id].Show(NativeUsageModel.Label(Id, limit), limit, now);
            // Readings older than ten minutes stay readable but dimmed, with their age in the stamp.
            quotas.Opacity = NativeUsageModel.Dimmed(provider, now) ? 0.55 : 1;
            Text(spend, NativeUsageModel.Spend(provider?.Today ?? raw?.Today));
            Text(guide, NativeUsageModel.Guidance(Id, provider));
            Text(auth, Id == "claude" ? NativeUsageModel.ClaudeAuth(provider?.AuthStatus) : "");
            var origin = !available ? "" : provider?.Status == "MANUAL" ? "IDE에서 확인한 값 · 직접 입력" : NativeUsageModel.Source(provider);
            Text(source, origin.Length == 0 ? "" : origin + (provider?.MeasuredAt == null ? " · 측정 시각 미제공" : ""));
            Text(pace, available ? NativeUsageModel.Pace(provider!, updated, now) : "");
            Text(stamp, NativeUsageModel.Stamp(provider?.MeasuredAt, now));
        }

        private static void Text(TextBlock label, string value)
        {
            label.Text = value;
            label.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private sealed class LimitCard
        {
            private readonly TextBlock text = Label("");
            private readonly TextBlock reset = Label("", muted: true);
            private readonly ProgressBar bar = Meter();
            internal StackPanel Body { get; } = new() { Margin = new Thickness(0, 3, 0, 0) };

            internal LimitCard()
            {
                Body.Children.Add(text);
                Body.Children.Add(bar);
                Body.Children.Add(reset);
            }

            internal void Show(string name, PcLimit limit, DateTimeOffset now)
            {
                var level = NativeUsageModel.Severity(limit, now);
                // The level is written out, not only coloured.
                text.Text = name + " " + NativeUsageModel.Format(limit.Remaining) + "%" + level switch
                {
                    NativeUsageModel.Level.Danger => " · 위험", NativeUsageModel.Level.Warning => " · 주의", _ => ""
                };
                bar.Value = Math.Clamp(limit.Remaining, 0, 100);
                bar.SetResourceReference(ForegroundProperty, level switch
                {
                    NativeUsageModel.Level.Danger => "GeuttunBrushStatusError",
                    NativeUsageModel.Level.Warning => "GeuttunBrushStatusAttention",
                    _ => "HabitMint"
                });
                AutomationProperties.SetName(bar, text.Text);
                var exhaustion = NativeUsageModel.Exhaustion(limit, now);
                var when = NativeUsageModel.Reset(limit.ResetsAt, now, limit.Expired);
                Text(reset, exhaustion.Length == 0 ? when : when.Length == 0 ? exhaustion : when + " · " + exhaustion);
            }
        }
    }

    private sealed class TokenHistory
    {
        private readonly string provider;
        private readonly StackPanel rows = new();
        private PcDay[]? shown;
        private bool painted;
        internal StackPanel Body { get; } = new() { Margin = new Thickness(0, 8, 0, 0) };

        internal TokenHistory(string provider)
        {
            this.provider = provider;
            Body.Children.Add(Heading(provider + " 최근 7일 토큰"));
            if (provider == "Claude Code") Body.Children.Add(Label("이 PC의 세션 기록 · PC 현지 날짜 기준", muted: true));
            Body.Children.Add(rows);
        }

        internal void Show(PcDay[]? days)
        {
            var next = days?.TakeLast(7).ToArray();
            if (painted && (shown == null ? next == null : next != null && shown.SequenceEqual(next))) return;
            painted = true;
            shown = next;
            rows.Children.Clear();
            if (next == null || next.Length == 0)
            {
                rows.Children.Add(Label(next == null ? $"{provider} 일별 토큰을 확인하지 못했습니다." : "일별 집계 기록이 없습니다.", muted: true));
                return;
            }
            var counts = next.Select(day => day.Tokens).OfType<long>().ToArray();
            var peak = Math.Max(counts.DefaultIfEmpty().Max(), 1);
            if (counts.Length != 0)
                rows.Children.Add(Label("집계일 평균 " + NativeUsageModel.Tokens((long)Math.Round(counts.Average())) + " 토큰", muted: true));
            foreach (var day in next)
            {
                var label = Label(day.Date + " · " + (day.Tokens is long tokens ? NativeUsageModel.Tokens(tokens) + " 토큰" : "집계 없음"));
                rows.Children.Add(label);
                if (day.Tokens is not long amount) continue;
                var bar = Meter();
                bar.Value = 100d * amount / peak;
                AutomationProperties.SetName(bar, label.Text);
                rows.Children.Add(bar);
            }
        }
    }
}
