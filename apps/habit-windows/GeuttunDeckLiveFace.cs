using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed class GeuttunDeckLiveFace
{
    internal readonly record struct Reading(string Text, string Spoken);
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

    private readonly Button button;
    private readonly Viewbox box;
    private readonly UIElement? icon;
    private readonly double iconSize, textSize;
    private readonly string name, help;
    private readonly TextBlock text;
    private Reading? displayed;

    internal string Target { get; }

    internal GeuttunDeckLiveFace(string target, Button button, Viewbox box, int keySize, double scale, Brush? ink)
    {
        Target = target;
        this.button = button;
        this.box = box;
        icon = box.Child;
        iconSize = box.MaxWidth;
        textSize = 64 * scale;
        name = AutomationProperties.GetName(button);
        help = AutomationProperties.GetHelpText(button);

        var fontSize = target == "clock" ? (keySize == 0 ? 14 : keySize == 1 ? 18 : 24)
            : (keySize == 0 ? 10 : keySize == 1 ? 12 : 16);
        text = new TextBlock { FontSize = fontSize * scale, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        if (ink != null) text.Foreground = ink;
        else text.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
    }

    internal static bool Supports(GeuttunDeckKey? key) =>
        key is { Action: "widget", Image: null, Target: "clock" or "calendar" or "system" or "habit-daily" or "todo" or "usage" };

    // Targets read from the user's own records. They need a data source from the app.
    internal static bool ReadsRecords(string target) => target is "habit-daily" or "todo" or "usage";

    internal static Reading? Habits(int done, int total) => total <= 0 ? null
        : new($"{done}/{total}\n습관", done == total ? $"오늘 습관 {total}개 모두 완료" : $"오늘 습관 {total}개 중 {done}개 완료");

    internal static Reading Todos(int remaining) =>
        remaining == 0 ? new("완료\n할 일", "오늘 남은 할 일 없음") : new($"{remaining}\n남음", $"오늘 남은 할 일 {remaining}개");

    // remaining: percent of the most constrained short window, as the AI usage widget reports it.
    internal static Reading? AiUsage(string? provider, double? remaining)
    {
        if (provider == null || remaining is not double left || !double.IsFinite(left)) return null;
        var percent = Math.Clamp(left, 0, 100).ToString("0", Korean) + "%";
        return new($"{provider}\n{percent}", $"{provider} 한도 {percent} 남음");
    }

    internal static Reading Clock(DateTime now)
    {
        var time = now.ToString("HH:mm", Korean);
        return new(time, time);
    }

    internal static Reading Calendar(DateTime now) =>
        new(now.ToString("M.d\nddd", Korean), now.ToString("M월 d일 dddd", Korean));

    internal static Reading? Usage(double? cpu, double? ram)
    {
        if (cpu is not double cpuUsed || ram is not double ramUsed) return null;
        var cpuText = cpuUsed.ToString("0", Korean) + "%";
        var ramText = ramUsed.ToString("0", Korean) + "%";
        return new($"CPU {cpuText}\nRAM {ramText}", $"CPU {cpuText}, 메모리 {ramText}");
    }

    internal void Update(Reading? value)
    {
        if (displayed == value) return;
        displayed = value;
        if (value is { } reading)
        {
            text.Text = reading.Text;
            if (!ReferenceEquals(box.Child, text))
            {
                box.MaxWidth = box.MaxHeight = textSize;
                box.Child = text;
            }
            AutomationProperties.SetName(button, $"{name}, {reading.Spoken}");
            AutomationProperties.SetHelpText(button, $"{reading.Spoken}. {help}");
        }
        else
        {
            box.MaxWidth = box.MaxHeight = iconSize;
            box.Child = icon;
            RestoreAutomation();
        }
    }

    internal void RestoreAutomation()
    {
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetHelpText(button, help);
    }
}

internal sealed class GeuttunDeckLiveSampler : IDisposable
{
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Func<DateTime> localTime;
    private LocalPcSystem? system;
    private DateTime? time;
    private GeuttunDeckLiveFace.Reading? clock, calendar, usage;
    private bool readSystem;
    private long nextSystemSample;

    private readonly GeuttunDeckLiveSources? sources;
    private GeuttunDeckLiveFace.Reading? habits, todos, ai;
    private bool readRecords;
    private long nextHabits, nextTodos, nextAi;

    internal GeuttunDeckLiveSampler(Func<bool> canRead, Action update, Func<DateTime>? localTime = null, GeuttunDeckLiveSources? sources = null)
    {
        this.localTime = localTime ?? (() => DateTime.Now);
        this.sources = sources;
        timer.Tick += (_, _) =>
        {
            if (canRead()) Sample();
            else Stop();
            update();
        };
    }

    internal bool IsRunning => timer.IsEnabled;

    internal GeuttunDeckLiveFace.Reading? ReadingFor(string target) => target switch
    {
        "clock" => clock, "calendar" => calendar, "system" => usage,
        "habit-daily" => habits, "todo" => todos, "usage" => ai, _ => null
    };

    internal void Start(bool sampleSystem, bool sampleRecords = false)
    {
        sampleRecords &= sources != null;
        if (timer.IsEnabled && readSystem == sampleSystem && readRecords == sampleRecords) return;
        if (readSystem && !sampleSystem) PauseSystem();
        if (readRecords && !sampleRecords) PauseRecords();
        readSystem = sampleSystem;
        readRecords = sampleRecords;
        Sample();
        timer.Start();
    }

    // Habits live in memory; to-dos are a local file; AI usage reuses the widget's sampler.
    private static GeuttunDeckLiveFace.Reading? Guarded(Func<GeuttunDeckLiveFace.Reading?> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
        { return null; }
    }

    private void PauseRecords()
    {
        habits = todos = ai = null;
        nextHabits = nextTodos = nextAi = 0;
    }

    internal void Stop()
    {
        timer.Stop();
        time = null;
        clock = calendar = null;
        if (readSystem) PauseSystem();
        readSystem = false;
        if (readRecords) PauseRecords();
        readRecords = false;
    }

    private void PauseSystem()
    {
        system?.Pause();
        usage = null;
        nextSystemSample = 0;
    }

    private void Sample()
    {
        var now = localTime();
        if (time?.Ticks / TimeSpan.TicksPerMinute != now.Ticks / TimeSpan.TicksPerMinute)
            clock = GeuttunDeckLiveFace.Clock(now);
        if (time?.Date != now.Date)
            calendar = GeuttunDeckLiveFace.Calendar(now);
        time = now;

        var ticks = Environment.TickCount64;
        if (readSystem && ticks >= nextSystemSample)
        {
            var (pc, _) = (system ??= new LocalPcSystem()).Read();
            usage = GeuttunDeckLiveFace.Usage(pc.Cpu, pc.Ram);
            // CPU use needs two readings. Take the second one soon so a summoned XL shows values quickly.
            nextSystemSample = ticks + (pc.Cpu == null ? 500 : 2_000);
        }
        if (readRecords && sources is { } read)
        {
            if (ticks >= nextHabits) { habits = Guarded(read.Habits); nextHabits = ticks + 2_000; }
            if (ticks >= nextTodos) { todos = Guarded(read.Todos); nextTodos = ticks + 10_000; }
            if (ticks >= nextAi) { ai = Guarded(read.Usage); nextAi = ticks + 20_000; }
        }
    }

    public void Dispose()
    {
        Stop();
        system?.Dispose();
        system = null;
    }
}

// The app supplies readers for the signed-in user's records. Each reader returns null when the
// account changed, the data is unavailable, or there is nothing to show; the key then shows its icon.
internal sealed record GeuttunDeckLiveSources(Func<GeuttunDeckLiveFace.Reading?> Habits,
    Func<GeuttunDeckLiveFace.Reading?> Todos, Func<GeuttunDeckLiveFace.Reading?> Usage);
