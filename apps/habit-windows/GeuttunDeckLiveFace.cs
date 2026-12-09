using System.Globalization;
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
        key is { Action: "widget", Image: null, Target: "clock" or "calendar" or "system" };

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

    internal GeuttunDeckLiveSampler(Func<bool> canRead, Action update, Func<DateTime>? localTime = null)
    {
        this.localTime = localTime ?? (() => DateTime.Now);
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
        "clock" => clock, "calendar" => calendar, "system" => usage, _ => null
    };

    internal void Start(bool sampleSystem)
    {
        if (timer.IsEnabled && readSystem == sampleSystem) return;
        if (readSystem && !sampleSystem) PauseSystem();
        readSystem = sampleSystem;
        Sample();
        timer.Start();
    }

    internal void Stop()
    {
        timer.Stop();
        time = null;
        clock = calendar = null;
        if (readSystem) PauseSystem();
        readSystem = false;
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
    }

    public void Dispose()
    {
        Stop();
        system?.Dispose();
        system = null;
    }
}
