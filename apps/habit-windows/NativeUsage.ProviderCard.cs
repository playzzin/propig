using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class NativeUsage
{
    internal sealed class ProviderCard
    {
        internal string Id { get; }
        internal Border Body { get; }
        private readonly bool paired;
        private readonly TextBlock plan = Label("", true), state = Label("", true), auth = Label("", true), guide = Label("", true),
            stamp = Label("", true), pace = Label("", true), source = Label("", true), spend = Label("");
        private readonly UniformGrid primary = new() { Columns = 1 };
        private readonly StackPanel extra = new();
        private readonly Dictionary<string, LimitCard> primaryCards = new(StringComparer.Ordinal), extras = new(StringComparer.Ordinal);

        internal ProviderCard(string id, string name, string note)
        {
            Id = id;
            paired = id is "claude" or "codex";
            var heading = Heading(name);
            heading.FontSize = 15;
            heading.Margin = new(0, 0, 7, 0);
            plan.VerticalAlignment = VerticalAlignment.Center;
            var header = new WrapPanel { Children = { heading, plan } };
            ToolTipService.SetToolTip(heading, note);
            var local = new StackPanel();
            local.Children.Add(header);
            state.FontSize = stamp.FontSize = source.FontSize = 11;
            foreach (var row in new UIElement[] { state, primary, extra, stamp, guide, source, spend, auth, pace }) local.Children.Add(row);
            Body = new NativeInformationGroup { Padding = new(9, 6, 9, 7), Margin = new(0, 5, 0, 0),
                BorderThickness = new(1), CornerRadius = new(9), Child = local };
            Body.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
            Body.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
            AutomationProperties.SetAutomationId(Body, "usage-" + id);
            AutomationProperties.SetName(Body, name + " 사용량");
            AutomationProperties.SetAutomationId(stamp, "usage-" + id + "-sample");
            if (!paired) { primary.Visibility = Visibility.Collapsed; return; }
            foreach (string key in new[] { "5h", "7d" })
            {
                var tile = new LimitCard(id, key);
                primaryCards.Add(key, tile);
                primary.Children.Add(tile.Body);
            }
            primary.SizeChanged += (_, _) =>
            {
                int columns = primary.ActualWidth >= 370 ? 2 : 1;
                if (primary.Columns != columns) primary.Columns = columns;
            };
        }

        internal void Show(PcProvider? raw, long? updated, DateTimeOffset now)
        {
            var provider = NativeUsageModel.Current(raw, now);
            Text(plan, provider?.Plan ?? "");
            var available = provider?.Status is "OK" or "MANUAL";
            var windows = available ? NativeUsageModel.Windows(provider!) : [];
            var rawWindows = raw == null ? [] : NativeUsageModel.Windows(raw);
            var shown = new HashSet<string>(StringComparer.Ordinal);
            string status = NativeUsageModel.State(Id, provider);
            if (windows.Any(limit => limit.Expired)) status = windows.All(limit => limit.Expired) ? "갱신 대기" : "일부 갱신 대기";
            if (available && NativeUsageModel.Dimmed(provider, now)) status = "갱신 대기 · 마지막 측정값";
            Text(state, status);
            primary.Opacity = extra.Opacity = available && NativeUsageModel.Dimmed(provider, now) ? .85 : 1;
            if (paired)
            {
                foreach (string key in new[] { "5h", "7d" })
                {
                    int minutes = key == "5h" ? 300 : 10080;
                    static bool Main(PcLimit limit, string id, int duration) =>
                        limit.Model == null && (limit.Id == id || limit.Minutes == duration);
                    var limit = windows.FirstOrDefault(value => Main(value, key, minutes));
                    // A detailed per-model window must never stand in for the account's weekly or 5h window.
                    if (limit != null) shown.Add(limit.Id);
                    var prior = rawWindows.FirstOrDefault(value => Main(value, key, minutes));
                    primaryCards[key].Show(key == "5h" ? "5시간 잔여" : "7일 잔여", limit, now, prior?.ResetsAt);
                }
            }
            var other = windows.Where(limit => !shown.Contains(limit.Id)).DistinctBy(limit => limit.Id)
                .OrderBy(limit => limit.Id switch { "5h" => 0, "7d" => 1, _ => 2 }).ToArray();
            if (!extras.Keys.SequenceEqual(other.Select(limit => limit.Id)))
            {
                extras.Clear(); extra.Children.Clear();
                foreach (var limit in other)
                {
                    var card = new LimitCard(Id, limit.Id);
                    extras.Add(limit.Id, card); extra.Children.Add(card.Body);
                }
            }
            foreach (var limit in other) extras[limit.Id].Show(NativeUsageModel.Label(Id, limit), limit, now,
                rawWindows.FirstOrDefault(value => value.Id == limit.Id)?.ResetsAt);
            Text(stamp, paired ? NativeUsageModel.SampleStamp(provider, now) : NativeUsageModel.Stamp(provider?.MeasuredAt, now));
            Text(spend, NativeUsageModel.Spend(provider?.Today ?? raw?.Today));
            Text(guide, NativeUsageModel.Guidance(Id, provider));
            Text(auth, Id == "claude" ? NativeUsageModel.ClaudeAuth(provider?.AuthStatus) : "");
            var origin = !available ? "" : provider?.Status == "MANUAL" ? "IDE에서 확인한 값 · 직접 입력" : NativeUsageModel.Source(provider);
            Text(source, origin.Length == 0 ? "" : origin + (provider?.MeasuredAt == null ? " · 측정 시각 미제공" : ""));
            Text(pace, available ? NativeUsageModel.Pace(provider!, updated, now) : "");
        }

        private static void Text(TextBlock label, string value)
        {
            label.Text = value;
            label.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private sealed class LimitCard
        {
            private readonly TextBlock text = Label(""), reset = Label("", true);
            private readonly ProgressBar bar = Meter();
            internal StackPanel Body { get; } = new() { Margin = new(0, 2, 4, 2) };
            internal LimitCard(string id, string period)
            {
                text.FontWeight = FontWeights.SemiBold;
                text.FontSize = 13;
                reset.FontSize = 11;
                reset.Margin = new(0);
                Body.Children.Add(text); Body.Children.Add(bar); Body.Children.Add(reset);
                AutomationProperties.SetAutomationId(text, $"usage-{id}-{period}-remaining");
                AutomationProperties.SetAutomationId(reset, $"usage-{id}-{period}-reset");
            }

            internal void Show(string name, PcLimit? limit, DateTimeOffset now, long? priorReset)
            {
                if (limit == null)
                {
                    text.Text = name + " —";
                    reset.Text = "초기화 시각 미제공";
                    bar.Visibility = Visibility.Collapsed;
                    return;
                }
                if (limit.Expired)
                {
                    text.Text = name + " · 갱신 대기";
                    var deadline = NativeUsageModel.Time(limit.ResetsAt ?? priorReset);
                    reset.Text = $"직전 측정 {NativeUsageModel.Format(limit.Remaining)}%" +
                        (deadline.HasValue ? $"  ·  초기화 예정 시각 {deadline.Value.ToLocalTime():MM-dd HH:mm} 경과" : "");
                    bar.Visibility = Visibility.Collapsed;
                    return;
                }
                var level = NativeUsageModel.Severity(limit, now);
                text.Text = name + " " + NativeUsageModel.Format(limit.Remaining) + "%" + level switch
                {
                    NativeUsageModel.Level.Danger => " · 위험", NativeUsageModel.Level.Warning => " · 주의", _ => ""
                };
                bar.Visibility = Visibility.Visible;
                bar.Value = Math.Clamp(limit.Remaining, 0, 100);
                bar.SetResourceReference(ForegroundProperty, level switch
                {
                    NativeUsageModel.Level.Danger => "GeuttunBrushStatusError", NativeUsageModel.Level.Warning => "GeuttunBrushStatusAttention", _ => "HabitMint"
                });
                AutomationProperties.SetName(bar, text.Text);
                string when = NativeUsageModel.ResetClock(limit.ResetsAt, now);
                string exhaustion = NativeUsageModel.Exhaustion(limit, now);
                reset.Text = exhaustion.Length == 0 ? when : when + " · " + exhaustion;
            }
        }
    }
}
