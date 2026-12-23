using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckAudioKeysChecks
{
    internal static bool Run(string[] args)
    {
        if (args is ["--xl-audio-keys"])
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-audio-keys-child");
        else if (args is ["--xl-audio-keys-child"])
            DesktopLayerChecks.RunSta(CheckAudioKeys);
        else if (args is ["--xl-audio-keys", "--read-only"])
            ProbeDefaults();
        else return false;
        return true;
    }

    private static void CheckAudioKeys()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "Audio key checks require a fixture desktop.");
        CheckToggle();
        CheckTimeout();
        CheckView();
        Console.WriteLine("PASS XL audio keys: MTA toggle/read-back, failure statuses, stale/timeout guard, Korean live faces, device loss and polling cadence.");
    }

    private static void CheckToggle()
    {
        var speaker = new Endpoint();
        var mic = new Endpoint { Muted = true };
        int unmuteEvents = 0;
        var audio = new GeuttunDeckAudio(target => target == "speaker" ? speaker : mic)
        {
            MicEnabled = () => unmuteEvents++
        };
        Check(audio.Toggle("speaker", () => true) == "✓ 스피커를 껐습니다." && speaker.Muted && speaker.Reads == 2 && speaker.Writes == 1,
            "Turning off a speaker reads both before and after writing.");
        Check(audio.Toggle("mic", () => true) == "✓ 마이크를 켰습니다." && !mic.Muted && mic.Reads == 2 && mic.Writes == 1,
            "Turning on a microphone reads back the unmuted state.");
        Check(Read(audio, "speaker") == GeuttunDeckAudioState.Muted && Read(audio, "mic") == GeuttunDeckAudioState.On,
            "Endpoint reads report both confirmed states.");
        Check(unmuteEvents == 1, "Only a confirmed mic unmute notifies the opt-in companion.");
        audio.Toggle("mic", () => true);
        audio.Toggle("mic", () => false);
        Check(mic.Muted && unmuteEvents == 1, "A mute or cancelled key must never start a listener.");
        audio.Toggle("mic", () => true);
        Check(!mic.Muted && unmuteEvents == 2, "The next explicit unmute enables listening again.");

        var missing = new GeuttunDeckAudio(_ => null);
        Check(Read(missing, "mic") == GeuttunDeckAudioState.Unavailable &&
            missing.Toggle("mic", () => true) == "! 마이크를 찾을 수 없습니다.", "A missing device has a specific message and no live state.");
        var broken = new GeuttunDeckAudio(_ => new Endpoint { ReadOverride = _ => throw new COMException() });
        Check(Read(broken, "mic") == GeuttunDeckAudioState.Unavailable &&
            broken.Toggle("mic", () => true) == "! 마이크 상태를 확인하지 못했습니다.", "A failed initial read reports unavailable.");
        var slowWrite = new Endpoint { WriteDelay = 400 };
        Check(new GeuttunDeckAudio(_ => slowWrite, timeoutMs: 200).Toggle("speaker", () => true) == "✓ 스피커를 껐습니다." && slowWrite.Muted,
            "A committed write that outlasts the read deadline is still reported as done.");
        var stuckWrite = new Endpoint { WriteDelay = 700 };
        Check(new GeuttunDeckAudio(_ => stuckWrite, timeoutMs: 200, commitTimeoutMs: 100).Toggle("mic", () => true).Contains("확인하지 못했습니다. 키 표시"),
            "A committed write that cannot be confirmed in time is reported as unknown, not as failed.");
        var oddError = new GeuttunDeckAudio(_ => new Endpoint { ReadOverride = _ => throw new ArgumentException() });
        Check(oddError.Toggle("mic", () => true) == "! 마이크 상태를 확인하지 못했습니다." && Read(oddError, "mic") == GeuttunDeckAudioState.Unavailable,
            "Any native error becomes a status, never an exception on the key press.");
        var failedWrite = new GeuttunDeckAudio(_ => new Endpoint { FailWrite = true });
        Check(failedWrite.Toggle("mic", () => true) == "! 마이크 상태를 바꾸지 못했습니다.", "A native write error reports failure.");
        var ignoredWrite = new GeuttunDeckAudio(_ => new Endpoint { IgnoreWrite = true });
        Check(ignoredWrite.Toggle("speaker", () => true) == "! 스피커 상태 변경을 확인하지 못했습니다.",
            "A write that leaves mute unchanged is unconfirmed.");
        var lostDuringWrite = new GeuttunDeckAudio(_ => new Endpoint
        {
            ReadOverride = endpoint => endpoint.Writes != 0 ? throw new COMException() : endpoint.Muted
        });
        Check(lostDuringWrite.Toggle("mic", () => true) == "! 마이크 상태 변경을 확인하지 못했습니다.",
            "A failed read-back cannot return success.");

        var stale = new Endpoint();
        var caller = Environment.CurrentManagedThreadId;
        var guardedAudio = new GeuttunDeckAudio(_ => stale);
        var status = guardedAudio.Toggle("speaker", () =>
        {
            Check(Environment.CurrentManagedThreadId == caller, "The view guard must run on its caller's STA.");
            return stale.Reads == 0;
        });
        Check(status.StartsWith("!", StringComparison.Ordinal) && stale.Reads == 1 && stale.Writes == 0,
            "If the slot becomes stale during the read, it cannot write.");
    }

    private static void CheckTimeout()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var endpoint = new Endpoint
        {
            ReadOverride = device =>
            {
                release.Task.WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult();
                return device.Muted;
            },
            OnDispose = () => disposed.SetResult()
        };
        var audio = new GeuttunDeckAudio(_ => endpoint, timeoutMs: 200);
        try
        {
            var elapsed = Stopwatch.StartNew();
            Check(audio.Toggle("speaker", () => true) == "! 스피커 응답 시간이 초과되었습니다." &&
                elapsed.Elapsed < TimeSpan.FromSeconds(1) && endpoint.Reads == 1, "A stalled read times out on the caller.");
            Check(Read(audio, "speaker") == GeuttunDeckAudioState.Unavailable && endpoint.Reads == 1,
                "A pending native call cannot queue more reads for the same endpoint.");
        }
        finally { release.SetResult(); }
        disposed.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        Check(endpoint.Writes == 0, "A read that finishes after the deadline cannot toggle.");
    }

    private static void CheckView()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var profile = Directory.CreateTempSubdirectory("xl-audio-keys-");
        var window = new Window { Width = 334, Height = 274, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            var speaker = new Endpoint();
            Endpoint? mic = new Endpoint { Muted = true };
            var audio = new GeuttunDeckAudio(target => target == "speaker" ? speaker : Volatile.Read(ref mic));
            var polls = new List<string>();
            var store = new GeuttunDeckStore(profile.FullName, null, GeuttunDeckKind.XL)
            {
                ToggleAudio = audio.Toggle,
                LiveData = new(() => null, () => null, () => null, target => { polls.Add(target); return audio.ReadAsync(target); })
            };
            var speakerPage = store.AddPage("출력").ActivePageId;
            var micPage = store.AddPage("입력").ActivePageId;
            var outputKey = new GeuttunDeckKey("출력 음소거", "audio", "speaker", "#164A42", "music");
            store.SetKey(speakerPage, 0, outputKey);
            store.SetKey(speakerPage, 1, outputKey);
            store.SetKey(micPage, 0, outputKey with { Title = "입력 음소거", Target = "mic" });
            store.SelectPage(speakerPage);

            var view = new GeuttunDeckView(store, () => true,
                _ => throw new InvalidOperationException("An audio key cannot open a widget."), new GeuttunDeckLauncher(
                    start: _ => throw new InvalidOperationException("An audio key cannot start a process.")));
            view.ApplyPresentation(new DesktopWidgetPlacement { HiddenParts = ["key-labels"] });
            var grid = (UniformGrid)view.FindName("Keys");
            Button Slot(int slot) => (Button)grid.Children[slot];
            string? Text(int slot) => (((Grid)Slot(slot).Content).Children.OfType<Viewbox>().Single().Child as TextBlock)?.Text;
            string Spoken() => AutomationProperties.GetName(Slot(0));
            var feedback = (TextBlock)view.FindName("Feedback");

            window.Content = view;
            window.Show();
            WaitFor(() => Text(0) == "스피커\n켜짐", "A new speaker key reads the real state on the shared polling timer.");
            Check(view.ActiveLiveTimerCount == 1 && Text(1) == "스피커\n켜짐" &&
                Spoken() == "1번 키 · 출력 음소거, 스피커 음소거 해제됨" && polls.SequenceEqual(["speaker", "speaker"]),
                "Duplicate keys share one read per tick and an off-page microphone is not read.");

            Slot(0).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(feedback.Text == "✓ 스피커를 껐습니다." && speaker.Muted, "A key click runs the store's toggle hook.");
            WaitFor(() => Text(0) == "스피커\n꺼짐", "The speaker face follows the confirmed mute state.");
            Check(Spoken().EndsWith("스피커 음소거됨", StringComparison.Ordinal), "The face speaks the muted state in Korean.");
            speaker.Muted = false;
            WaitFor(() => Text(0) == "스피커\n켜짐", "An external speaker change appears within about a second.");

            polls.Clear();
            store.SelectPage(micPage);
            view.ReloadProfiles();
            WaitFor(() => Text(0) == "마이크\n꺼짐", "Switching pages reads the microphone on the existing timer.");
            Check(polls.Count > 0 && polls.All(target => target == "mic"), "Only the visible audio target is sampled.");
            Volatile.Write(ref mic, null);
            WaitFor(() => Text(0) == "마이크\n없음", "Device loss replaces the last confirmed state within about a second.");
            Check(Spoken().EndsWith("마이크 상태를 확인할 수 없음", StringComparison.Ordinal), "Missing hardware also clears the spoken mute state.");
            Volatile.Write(ref mic, new Endpoint());
            WaitFor(() => Text(0) == "마이크\n켜짐", "A new default endpoint is read on the next polls.");
            if (!SystemParameters.HighContrast)
            {
                view.ApplyPresentation(new DesktopWidgetPlacement());
                string? Signal()
                {
                    var tile = ((Grid)Slot(0).Content).Children.OfType<Viewbox>().Single().Child as Border;
                    return tile?.Child is Grid panel && panel.Children[0] is Image { Source: not null } &&
                        panel.Children[1] is Border { Child: TextBlock status } ? status.Text : null;
                }
                WaitFor(() => Signal() == "켜짐", "The default microphone shows a portrait and on status.");
                Slot(0).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => Signal() == "꺼짐" && Spoken().EndsWith("마이크 음소거됨", StringComparison.Ordinal),
                    "The portrait follows the confirmed mute after tapping the key.");
                Volatile.Write(ref mic, null);
                WaitFor(() => Signal() == "미확인", "A disconnected microphone cannot be shown as muted.");
                view.ApplyPresentation(new DesktopWidgetPlacement { HiddenParts = ["key-labels"] });
            }
            window.Hide();
            Check(view.ActiveLiveTimerCount == 0 && Text(0) == "마이크\n없음", "Hiding stops the timer and clears the last audio state.");
        }
        finally
        {
            window.Close();
            app.Shutdown();
            profile.Delete(recursive: true);
        }
    }

    private static void WaitFor(Func<bool> ready, string message)
    {
        if (ready()) return;
        var frame = new DispatcherFrame();
        var elapsed = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => { if (ready() || elapsed.Elapsed >= TimeSpan.FromMilliseconds(1250)) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Check(ready(), message);
    }

    private static GeuttunDeckAudioState Read(GeuttunDeckAudio audio, string target) =>
        audio.ReadAsync(target).GetAwaiter().GetResult();

    private static void ProbeDefaults()
    {
        var audio = new GeuttunDeckAudio();
        foreach (var target in new[] { "speaker", "mic" })
        {
            var state = Read(audio, target);
            Console.WriteLine(state == GeuttunDeckAudioState.Unavailable
                ? $"SKIP XL Core Audio read-only ({target}): endpoint unavailable."
                : $"PASS XL Core Audio read-only ({target}): {state}.");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Endpoint : IGeuttunDeckAudioEndpoint
    {
        private int reads, writes;
        internal int Reads => Volatile.Read(ref reads);
        internal int Writes => Volatile.Read(ref writes);
        internal volatile bool Muted;
        internal bool FailWrite { get; init; }
        internal bool IgnoreWrite { get; init; }
        internal int WriteDelay { get; init; }
        internal Func<Endpoint, bool>? ReadOverride { get; init; }
        internal Action? OnDispose { get; init; }

        public bool GetMute()
        {
            Check(Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA, "Read mute on the MTA.");
            Interlocked.Increment(ref reads);
            return ReadOverride?.Invoke(this) ?? Muted;
        }

        public void SetMute(bool muted)
        {
            Check(Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA, "Write mute on the MTA.");
            Interlocked.Increment(ref writes);
            if (WriteDelay > 0) Thread.Sleep(WriteDelay);
            if (FailWrite) throw new COMException();
            if (!IgnoreWrite) Muted = muted;
        }

        public void Dispose() => OnDispose?.Invoke();
    }
}
