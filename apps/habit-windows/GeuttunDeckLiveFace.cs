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
    internal readonly record struct Reading(string Text, string Spoken, GeuttunSignal Signal = GeuttunSignal.Unknown,
        bool Attention = false, bool AlsoWorking = false);
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

    private readonly Button button;
    private readonly Viewbox box;
    private readonly Border? readingPlate;
    private readonly UIElement? icon;
    private readonly double iconSize, textSize;
    private string name, help;
    private readonly TextBlock text;
    private readonly GeuttunDeckSignal? signal;
    private Reading? displayed;

    internal string Target { get; }

    internal GeuttunDeckLiveFace(string target, Button button, Viewbox box, int keySize, double scale, Brush? ink,
        Border? readingPlate = null, GeuttunDeckSignal? signal = null)
    {
        Target = target;
        this.button = button;
        this.box = box;
        this.readingPlate = readingPlate;
        this.signal = signal;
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
        GeuttunDeckSkydive.Supports(key) ||
        key is { Action:"timer" or "stopwatch" } or { Action:"media", Target:"volume-up" or "volume-down" } ||
        key is { Action: "audio", Target: var target } && GeuttunDeckAudio.Name(target) != null ||
        key is { Action: "widget", Image: null } && LiveTarget(key.Target) is "clock" or "calendar" or "system" or "habit-daily" or "todo" or "usage";

    // The to-do planner key (the current widget) and an older "todo" key both show today's to-dos.
    internal static string LiveTarget(string target) => target == "todo-planner" ? "todo" : target;

    // Targets read from the user's own records. They need a data source from the app.
    internal static bool ReadsRecords(string target) => target is "habit-daily" or "todo" or "usage";

    internal static Reading? Habits(int done, int total) => total <= 0 ? null
        : new($"{done}/{total}\n습관", done == total ? $"오늘 습관 {total}개 모두 완료" : $"오늘 습관 {total}개 중 {done}개 완료");

    internal static Reading Todos(int remaining) =>
        remaining == 0 ? new("완료\n할 일", "오늘 일정 중 남은 할 일 없음") : new($"{remaining}\n남음", $"오늘 일정 중 남은 할 일 {remaining}개");

    // remaining: percent left in the most constrained 5-hour window, as the AI usage widget reports it.
    internal static Reading? AiUsage(string? provider, double? remaining)
    {
        if (provider == null || remaining is not double left || !double.IsFinite(left)) return null;
        var percent = Math.Clamp(left, 0, 100).ToString("0", Korean) + "%";
        return new($"{provider}\n{percent}", $"{provider} 5시간 한도 {percent} 남음");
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

    internal static Reading? Audio(string target, GeuttunDeckAudioState state)
    {
        if (GeuttunDeckAudio.Name(target) is not { } name) return null;
        return state switch
        {
            GeuttunDeckAudioState.On => new($"{name}\n켜짐", $"{name} 음소거 해제됨", GeuttunSignal.Active),
            GeuttunDeckAudioState.Muted => new($"{name}\n꺼짐", $"{name} 음소거됨", GeuttunSignal.Off),
            _ => new($"{name}\n없음", $"{name} 상태를 확인할 수 없음")
        };
    }

    internal static Reading Transition(bool stopping) => stopping
        ? new("Skydive\n중지 중", "Skydive 종료 확인 중", GeuttunSignal.Stopping)
        : new("Skydive\n시작 중", "Skydive 음성 연결 확인 중", GeuttunSignal.Starting);

    internal static Reading Skydive(SkydiveState state) => state switch
    {
        SkydiveState.Closed => new("Skydive\n꺼짐", "꺼짐, 누르면 음성 작업 시작", GeuttunSignal.Off),
        SkydiveState.Open => new("Skydive\n대기", "입력 대기, 누르면 음성 작업 시작", GeuttunSignal.Open),
        SkydiveState.Listening => new("Skydive\n듣는 중", "음성을 듣는 중, 누르면 중지", GeuttunSignal.Listening),
        SkydiveState.Task => new("Skydive\n작업 중", "작업 중, 누르면 중지", GeuttunSignal.Active),
        _ => new("Skydive\n미확인", "Skydive 상태를 확인할 수 없음")
    };

    // An overlay alone is not proof that the microphone is active.
    internal static bool Resolved(string? message, SkydiveWindow snapshot) => message switch
    {
        GeuttunDeckSkydive.CheckStop => snapshot.State is SkydiveState.Closed or SkydiveState.Open,
        GeuttunDeckSkydive.CheckStart => snapshot.State == SkydiveState.Listening,
        GeuttunDeckSkydive.NotOpened => snapshot.State is not (SkydiveState.Unknown or SkydiveState.Closed),
        // The bar of a stuck app can still be there. It is over once the app does something, or is gone.
        GeuttunDeckSkydive.AppStuck => !snapshot.MicLeft && (snapshot.State is not (SkydiveState.Unknown or SkydiveState.Closed) ||
            snapshot is { State: SkydiveState.Closed, ProcessId: 0 }),
        GeuttunDeckSkydive.MicStays => !snapshot.MicLeft && snapshot.State != SkydiveState.Unknown,
        // They ask for a click in the open bar.
        GeuttunDeckSkydive.MicIgnored or GeuttunDeckSkydive.NeverListens => snapshot.Working || snapshot.State == SkydiveState.Closed,
        GeuttunDeckSkydive.StartTimeout or GeuttunDeckSkydive.MicHidden or GeuttunDeckSkydive.DeckLate => snapshot.Working,
        _ => false
    };

    // Feedback is presentation only. Presses continue to use the verified snapshot.
    internal static Reading SkydiveResult(SkydiveWindow snapshot, string? warning)
    {
        // Give actual capture its own portrait even when the work overlay remains.
        // Keep the task indicator and native identity independent of presentation.
        var value = Skydive(snapshot.State);
        if (snapshot is { State: SkydiveState.Listening, TaskDuringCapture: true })
            value = value with { AlsoWorking = true, Spoken = "음성을 듣는 중, 작업 진행 중, 누르면 중지" };
        // An open microphone is worth a word even if nobody has pressed the key.
        if (snapshot is { MicLeft: true, Working: false }) value = value with { Attention = true, Text = "Skydive\n마이크 켜짐",
            Spoken = $"{value.Spoken}. 대화가 끝났는데 마이크가 켜져 있음" };
        if (warning is null or "" or GeuttunDeckSkydive.Busy or GeuttunDeckSkydive.Changed ||
            Resolved(warning, snapshot)) return value;
        bool working = value.Signal is GeuttunSignal.Listening or GeuttunSignal.Active;
        return value with
        {
            Attention = true,
            Text = working ? value.Text + " !" : warning switch
            {
                GeuttunDeckSkydive.MicHidden => "Skydive\n창 확인",
                GeuttunDeckSkydive.MicIgnored or GeuttunDeckSkydive.NeverListens => "Skydive\n마이크 확인",
                GeuttunDeckSkydive.AppStuck => "Skydive\n앱 멈춤",
                GeuttunDeckSkydive.MicStays => "Skydive\n마이크 켜짐",
                _ => "Skydive\n확인 필요"
            },
            Spoken = $"{(working ? value.Spoken : "Skydive 확인 필요")}. {warning.TrimStart('!', ' ')}"
        };
    }

    internal void Update(Reading? value)
    {
        value ??= Target == GeuttunDeckSkydive.Target ? Skydive(SkydiveState.Unknown) : Audio(Target, GeuttunDeckAudioState.Unavailable);
        if (displayed == value) return;
        displayed = value;
        if (readingPlate != null) readingPlate.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
        if (value is { } reading)
        {
            text.Text = reading.Text;
            if (signal != null)
            {
                signal.Show(reading.Signal, reading.Attention, reading.AlsoWorking);
                box.MaxWidth = box.MaxHeight = textSize;
                box.Child = signal.Tile;
            }
            else if(Target is "volume-up" or "volume-down" && icon!=null)
            {
                if(ReferenceEquals(box.Child,icon))
                {
                    box.Child=null;
                    var stack=new StackPanel();
                    stack.Children.Add(new Viewbox { Child=icon,Height=24,Stretch=Stretch.Uniform });
                    stack.Children.Add(text);
                    box.MaxWidth=box.MaxHeight=textSize;
                    box.Child=stack;
                }
            }
            else if (!ReferenceEquals(box.Child, text))
            {
                box.MaxWidth = box.MaxHeight = textSize;
                box.Child = text;
            }
            Announce(reading);
        }
        else
        {
            box.MaxWidth = box.MaxHeight = iconSize;
            if(box.Child is StackPanel stack && stack.Children[0] is Viewbox glyph)
            {
                glyph.Child=null;
                stack.Children.Clear();
            }
            box.Child = icon;
            RestoreAutomation();
        }
    }

    private void Announce(Reading reading)
    {
        AutomationProperties.SetName(button, $"{name}, {reading.Spoken}");
        AutomationProperties.SetHelpText(button, $"{reading.Spoken}. {help}");
    }

    internal void RefreshAutomation()
    {
        name = AutomationProperties.GetName(button);
        help = AutomationProperties.GetHelpText(button);
        if (displayed is { } value) Announce(value);
    }

    internal void RestoreAutomation()
    {
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetHelpText(button, help);
    }
}

internal sealed class GeuttunDeckLiveSampler : IDisposable
{
    private static readonly TimeSpan Regular = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Rapid = TimeSpan.FromMilliseconds(125);
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = Regular };
    private long rapidUntil, nextRegular;
    private readonly Action update;
    private readonly Func<DateTime> localTime;
    private LocalPcSystem? system;
    private DateTime? time;
    private GeuttunDeckLiveFace.Reading? clock, calendar, usage;
    private bool readSystem;
    private long nextSystemSample;

    private readonly GeuttunDeckLiveSources? sources;
    private readonly HashSet<string> targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (GeuttunDeckAudioState State, Task<GeuttunDeckAudioState> Pending)> audio = new(StringComparer.Ordinal);
    private GeuttunDeckLiveFace.Reading? habits, todos, ai;
    private long nextHabits, nextTodos, nextAi;
    private Task<GeuttunDeckLiveFace.Reading?>? todoRead,volumeRead;
    private readonly GeuttunDeckAudio speaker=new();
    private GeuttunDeckLiveFace.Reading? volume;
    private bool volumeVisible;
    private const int SkydiveValid = 1500, SkydiveRecent = 10_000, SkydiveReaction = 250;
    private Task<SkydiveWindow>? skydiveRead;
    private long skydiveReadStarted;
    // The latest state Windows could tell, and when that reading began. One that fails or stalls does not
    // blank the key; it counts until the previous state is too old to act on.
    private SkydiveWindow skydiveSeen, skydivePainted;
    private long skydiveSeenAt;
    private (SkydiveWindow State, long Until) skydiveBefore;
    internal Func<long> SkydiveClock { get; init; } = () => Environment.TickCount64;
    internal SkydiveWindow SkydiveSnapshot => targets.Contains(GeuttunDeckSkydive.Target) &&
        SkydiveClock() - skydiveSeenAt < SkydiveValid ? skydiveSeen : default;
    // What a press answers. Nobody reacts within a quarter of a second, so a face that has just turned over
    // between idle and working is not the one the user saw. A press on it would do the opposite of what was meant.
    internal SkydiveWindow SkydiveUnderFinger => SkydiveSnapshot is { State: not SkydiveState.Unknown } now &&
        skydiveBefore.Until > SkydiveClock() && skydiveBefore.State.Working != now.Working ? skydiveBefore.State : SkydiveSnapshot;
    internal bool SkydiveWasWorking => skydiveSeen.Working && SkydiveClock() - skydiveSeenAt < SkydiveRecent;
    internal void RefreshSkydive(SkydiveWindow? confirmed)
    {
        if (!targets.Contains(GeuttunDeckSkydive.Target)) return;
        // The task window often precedes the first capture signal by a few seconds.
        // Use the same visible-view timer and leave all other sources at their normal rate.
        if (confirmed is { Working: true })
        {
            long now = SkydiveClock();
            rapidUntil = now + 5000;
            nextRegular = now + 500;
            timer.Interval = Rapid;
        }
        else EndRapidReads();
        if (confirmed is { State: not SkydiveState.Unknown } result)
        {
            skydiveSeen = result;
            skydiveSeenAt = SkydiveClock();
            skydiveBefore = default; // the key said that it was connecting or stopping, so the user knows
        }
        // A query started before the gesture cannot overwrite its confirmed result.
        BeginSkydiveRead();
    }

    private void EndRapidReads()
    {
        rapidUntil = nextRegular = 0;
        if (timer.Interval != Regular) timer.Interval = Regular;
    }

    private void BeginSkydiveRead()
    {
        skydiveReadStarted = SkydiveClock();
        var read = skydiveRead = Task.Run(() => Guarded(ReadSkydive));
        // Use it as soon as it is there. With the next tick a deck that has just been opened would show no
        // state for half a second, and a press would always work with the reading before the last one.
        _ = read.ContinueWith(_ => timer.Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(read, skydiveRead)) return;
            AdoptSkydive();
            if (timer.IsEnabled && skydivePainted != SkydiveSnapshot) Update();
        }), TaskScheduler.Default);
    }

    private void AdoptSkydive()
    {
        if (skydiveRead is not { IsCompletedSuccessfully: true, Result: { State: not SkydiveState.Unknown } result } ||
            skydiveReadStarted < skydiveSeenAt) return;
        if (SkydiveSnapshot is { State: not SkydiveState.Unknown } shown && shown.Working != result.Working)
            skydiveBefore = (shown, SkydiveClock() + SkydiveReaction);
        skydiveSeen = result;
        skydiveSeenAt = skydiveReadStarted;
    }

    private void SampleSkydive()
    {
        // Never queue a second read behind a slow driver.
        if (skydiveRead is { IsCompleted: false }) return;
        AdoptSkydive();
        BeginSkydiveRead();
    }

    private void Update()
    {
        skydivePainted = SkydiveSnapshot;
        update();
    }

    internal Func<SkydiveWindow> ReadSkydive { get; init; }

    internal GeuttunDeckLiveSampler(Func<bool> canRead, Action update, Func<DateTime>? localTime = null, GeuttunDeckLiveSources? sources = null)
    {
        this.update = update;
        this.localTime = localTime ?? (() => DateTime.Now);
        this.sources = sources;
        ReadSkydive = sources?.Skydive ?? WindowsLaunchMonitor.ReadSkydive;
        timer.Tick += (_, _) =>
        {
            // The visibility check reads account state. A failure there stops the faces instead of the app.
            if (!Guarded(canRead)) Stop();
            else if (!SampleTick()) return;
            Update();
        };
    }

    private bool SampleTick()
    {
        if (rapidUntil != 0)
        {
            long now = SkydiveClock();
            if (now >= rapidUntil) EndRapidReads();
            else if (now < nextRegular)
            {
                SampleSkydive();
                return skydivePainted != SkydiveSnapshot;
            }
            else nextRegular = now + 500;
        }
        Sample();
        return true;
    }

    internal bool IsRunning => timer.IsEnabled;
    internal TimeSpan SampleInterval => timer.Interval;

    // For checks: the background to-do read in flight, if any.
    internal Task? PendingRead => todoRead;

    internal GeuttunDeckLiveFace.Reading? ReadingFor(string target) => target switch
    {
        "volume-up" or "volume-down" => volume ?? new("미확인","음량 미확인"),
        "clock" => clock, "calendar" => calendar, "system" => usage,
        "habit-daily" => habits, "todo" => todos, "usage" => ai,
        "mic" when targets.Contains(target) && audio.GetValueOrDefault(target).State == GeuttunDeckAudioState.On
            && sources?.VoiceReady?.Invoke() is bool ready => ready
                ? new("마이크\n음성 대기", "마이크 켜짐, 스카이다이브 명령 대기 중", GeuttunSignal.Listening)
                : new("마이크\n마이크만", "마이크 켜짐, 음성 대기 꺼짐", GeuttunSignal.Open),
        "speaker" or "mic" when targets.Contains(target) => GeuttunDeckLiveFace.Audio(target, audio.GetValueOrDefault(target).State),
        GeuttunDeckSkydive.Target => GeuttunDeckLiveFace.SkydiveResult(SkydiveSnapshot, null),
        _ => null
    };

    // Only read the sources of the live keys on screen.
    internal void Start(bool sampleSystem, IEnumerable<string>? faceTargets = null)
    {
        var wanted = sources == null ? [] : (faceTargets ?? [])
            .Where(target => target == GeuttunDeckSkydive.Target || GeuttunDeckLiveFace.ReadsRecords(target) || GeuttunDeckAudio.Name(target) != null)
            .ToHashSet(StringComparer.Ordinal);
        bool wantsVolume=faceTargets?.Any(t=>t is "volume-up" or "volume-down")==true;
        if(volumeVisible!=wantsVolume) { volumeRead=null; volume=null; }
        volumeVisible=wantsVolume;
        if (timer.IsEnabled && readSystem == sampleSystem && targets.SetEquals(wanted)) return;
        if (readSystem && !sampleSystem) PauseSystem();
        foreach (var target in targets.Except(wanted)) Forget(target);
        targets.Clear();
        targets.UnionWith(wanted);
        readSystem = sampleSystem;
        Sample();
        timer.Start();
    }

    internal void Stop()
    {
        timer.Stop();
        volumeVisible=false;volumeRead=null;volume=null;
        time = null;
        clock = calendar = null;
        if (readSystem) PauseSystem();
        readSystem = false;
        foreach (var target in targets) Forget(target);
        targets.Clear();
    }

    // For checks: take a reading now, as the timer would.
    internal void SampleNow() => SampleTick();

    private void Forget(string target)
    {
        switch (target)
        {
            case "habit-daily": habits = null; nextHabits = 0; break;
            case "todo": todos = null; nextTodos = 0; todoRead = null; break;
            case "usage": ai = null; nextAi = 0; break;
            case "speaker" or "mic": audio.Remove(target); break;
            case GeuttunDeckSkydive.Target: EndRapidReads(); skydiveRead = null; break;
        }
    }

    private static T? Guarded<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Text.Json.JsonException or InvalidOperationException or OperationCanceledException or TimeoutException)
        { return default; }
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
        if(volumeVisible)
        {
            volume=volumeRead is { IsCompletedSuccessfully:true } ? volumeRead.Result : null;
            if(volumeRead is not {IsCompleted:false}) volumeRead=speaker.Volume();
        }
        if (sources is not { } read) return;
        if (targets.Contains(GeuttunDeckSkydive.Target)) SampleSkydive();
        if (read.Audio is { } readAudio)
        {
            foreach (var target in targets)
            {
                if (GeuttunDeckAudio.Name(target) == null) continue;
                var pending = audio.GetValueOrDefault(target).Pending;
                if (pending is { IsCompleted: false }) continue;
                var state = pending is { Status: TaskStatus.RanToCompletion } ? pending.Result : GeuttunDeckAudioState.Unavailable;
                audio[target] = (state, readAudio(target));
            }
        }

        // Habits are in memory and AI usage is the widget's last reading: both are cheap on this thread.
        if (targets.Contains("habit-daily") && ticks >= nextHabits) { habits = Guarded(read.Habits); nextHabits = ticks + 2_000; }
        if (targets.Contains("usage") && ticks >= nextAi) { ai = Guarded(read.Usage); nextAi = ticks + 5_000; }
        if (!targets.Contains("todo")) return;
        // The to-do file can be locked by sync for a moment: read it away from the UI thread.
        if (todoRead is { IsCompleted: true } done)
        {
            todos = done.Status == TaskStatus.RanToCompletion ? done.Result : null;
            todoRead = null;
        }
        if (todoRead == null && ticks >= nextTodos)
        {
            nextTodos = ticks + 10_000;
            if (Guarded(read.Todos) is { } background) todoRead = Task.Run(() => Guarded(background));
            else todos = null;
        }
    }

    public void Dispose()
    {
        Stop();
        system?.Dispose();
        system = null;
    }
}

// Record readers return null when there is no account data to show. Todos supplies a background file read.
// Audio schedules an endpoint read on the MTA and returns Unavailable when it cannot confirm the state.
internal sealed record GeuttunDeckLiveSources(Func<GeuttunDeckLiveFace.Reading?> Habits,
    Func<Func<GeuttunDeckLiveFace.Reading?>?> Todos, Func<GeuttunDeckLiveFace.Reading?> Usage,
    Func<string, Task<GeuttunDeckAudioState>>? Audio = null, Func<bool?>? VoiceReady = null,
    Func<SkydiveWindow>? Skydive = null);
