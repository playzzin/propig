using ProPig.Habits;

// A simulated official app on a virtual clock, behind the real press code. It does what the installed app was seen
// doing: only the command of its taskbar entry reaches it. The command opens the closed app, which then starts to
// listen by itself, stops a session, and puts an idle bar away. A launch only brings up the idle bar, and after a
// long pause the command does no more than that either. The windows are read by the real SkydiveRest. Nothing here
// reads or touches Windows. Every wait only moves the clock, so thousands of presses take seconds.
internal sealed class SkydiveWorld(int seed)
{
    internal const nint Entry = 17;
    internal uint Pid = 32;
    private readonly Random random = new(seed);
    private readonly object gate = new();
    private long now = 100_000, began = 100_000;

    // The app. Times are moments on the virtual clock.
    internal bool Resident = true;
    internal long BarAt = long.MaxValue, BarUntil = long.MaxValue, WorkFrom = long.MaxValue, WorkUntil = long.MaxValue;
    internal int OpensIn = 300, HearsIn = 300; // from the command to the bar, and from the bar to listening
    internal int LaunchesIn = 2500, EntryIn;   // from the launch to the bar, and from the bar to the taskbar entry
    internal int ClosesIn = 100, StopsIn = 300, RestsFor = 1000; // nobody has seen the app open sooner after it had gone
    internal int LaunchHearsIn = -1;           // an app that starts to listen after the launch without any command
    internal bool Mute, BarStays;              // never listens; keeps its bar after a session
    internal int DeafOpens;                    // so many times it comes up without listening, as after a long pause
    internal int DropOpens;                    // so many times it lets go of the microphone at once and stays idle
    internal bool Editor;                      // the bar shows its text field, and the window of a task with it
    internal SkydiveView? Early;               // the window of a task is there before the app listens, and this with it
    internal bool Typed;                       // the work was asked for in writing, the microphone stays off
    internal bool FieldStays;                  // nothing but the icon in the bar shows that work
    internal bool PanelStays;                  // a session with the text field on: the panel stays without the field
    internal int KeepsMic;                     // its microphone stays on after a session: 1 while the bar is there, 2 for good, 3 for MicLag
    internal bool Heard;                       // that session was before
    internal int MicLag;                       // until the microphone is off, once the bar has gone
    internal int Fades, FrameLasts;            // until the bar is drawn completely, the panel first, and until the frame has gone
    internal long MovesUntil;                  // the bar follows the pointer to another screen and is not complete there
    internal bool ShowsStart;                  // the microphone does not look idle while the app is about to listen
    internal bool OpenRefused, AwayRefused, AwayIgnored, EndsWithBar, StopRefused, StopIgnored;
    internal bool IgnoresOpens;                // stuck: it takes the request to open, and nothing comes of it
    internal int FreeFor;                      // it is busy while it opens, until so long before the bar is there
    internal bool Hangs;                       // it is busy until its bar has gone
    internal bool Typing, Covered;             // the bar shows a send button, or another window
    internal long HandFrom = long.MaxValue, HandUntil = long.MaxValue; // the user's pointer moves over the bar
    internal string Version = "new";           // the installed version of the app
    internal string? Remembered;               // the version that did not listen by itself, for all keys of this PC
    internal bool TaskOverlay;                 // a work overlay per monitor, listed in another order at every reading
    internal int Mixup;                        // for so long after a command the taskbar entry passes for the bar
    internal long LeftUntil;                   // windows of a finished session are still on the screen
    internal long BlinkUntil;                  // a running session reads as idle, only its windows give it away
    internal long FrameUntil;                  // the frame of a finished session is still around the screen
    internal double Unreadable;                // share of readings Windows cannot answer
    internal int SlowReads;                    // on a busy PC the reading before a request takes up to so long
    internal Func<long, bool>? BlindAt;
    internal long HiddenAt = long.MaxValue;    // the user hides the deck
    private long entryAt, goneAt, micUntil, commandAt = long.MinValue / 2;

    // What the press did.
    internal int Launches, Aways, Opens, Stops, Refused, Escapes;
    internal SkydiveWindow Confirmed;          // what the face was told with the result
    internal readonly List<string> Harm = [];
    private long lastEscape;

    internal long Now { get { lock (gate) return now; } }
    internal int Next(int from, int to) { lock (gate) return random.Next(from, to); }
    internal double Chance() { lock (gate) return random.NextDouble(); }
    internal void Spend(int milliseconds) { lock (gate) now += milliseconds; }
    internal Task Wait(int milliseconds) { Spend(milliseconds + Next(0, 12)); return Task.CompletedTask; }

    internal bool Working => Now is var at && at >= WorkFrom && at < WorkUntil;
    internal bool Shown => Now is var at && at >= BarAt && at < BarUntil;
    internal int Sent => Launches + Aways + Opens + Stops + Escapes;
    // One opening has to be enough, or a second one is known to be in vain.
    internal bool Quick => Remembered != null || !Mute && DeafOpens + DropOpens == 0 && (ShowsStart || Early != null || HearsIn < 2900);
    internal bool Hears => Windows().Item2; // its microphone is on
    private bool Comes => WorkFrom != long.MaxValue && Now < WorkFrom;
    // The app is about to listen, and with a microphone that is always on that looks exactly like listening. If it lets
    // go of it at once, nobody can tell either: behind a busy deck an answer is up to half a second older than its
    // reading, and a window over the microphone hides that it is idle again.
    internal bool Foreseen => WorkFrom != long.MaxValue && Now < (Session ? WorkFrom : Covered ? long.MaxValue : WorkUntil + 500) &&
        Shown && KeepsMic == 2 && Heard && (ShowsStart || Early != null);
    // null: something lies over the microphone.
    private bool? Icon => Covered ? null : Shown && Now >= Math.Max(MovesUntil, DrawnFrom + Fades) && !Working && !Typing && !(ShowsStart && Comes);
    private bool MicIdle => Icon == true && !(Now >= HandFrom && Now < HandUntil + WindowsLaunchMonitor.ReachingHand.Pause);

    // What the app draws. A session has no input panel, or no text field on it. Both are back soon after the end.
    private long DrawnFrom => WorkUntil <= Now && Session ? WorkUntil : BarAt;
    private bool Session => WorkUntil - WorkFrom > 200; // and not only a microphone that went off again at once
    private SkydiveView View => Working && !PanelStays && !FieldStays ? SkydiveView.None
        : Comes && Early is { } early ? early
        : Now < Math.Max(MovesUntil, DrawnFrom + Fades * 3 / 10) ? SkydiveView.None
        : Editor && !(Working && PanelStays) && Now >= DrawnFrom + Fades ? SkydiveView.Field : SkydiveView.Panel;

    // One reader for the key and its face, like in the deck.
    private SkydiveRest? rest;
    internal SkydiveWindow Peek()
    {
        var (windows, capture) = Windows();
        return (rest ??= new(_ => View, _ => Icon, () => Now)).Read(windows, capture);
    }

    // The deck and the hardware keys read the state all the time, not only during a press.
    internal void Watch(int milliseconds)
    {
        for (long until = Now + milliseconds; Now < until; Peek()) Spend((int)Math.Min(500, until - Now));
        began = Now;
    }
    internal long Took => Now - began;         // since the scene was set

    private (SkydiveWindow, bool) Windows()
    {
        bool entry = Resident && Now >= entryAt;
        var idle = new SkydiveWindow(SkydiveState.Closed, 0, entry ? Pid : 0, entry ? Entry : 0);
        var state = Shown ? idle with { State = SkydiveState.Open, Handle = 100, Bar = 100, ProcessId = Pid } : idle;
        if (entry && Now < commandAt + Mixup) state = new(SkydiveState.Open, Entry, Pid, 0, Entry);
        bool works = Working && Now >= BlinkUntil;
        if (works) state = state with { ProcessId = Pid, Taskbar = Entry };
        if (works && TaskOverlay) state = state.WithTaskOverlay(140 + Next(0, 6), Pid);
        else if (works && Typed || Shown && (Editor || Comes && Early != null)) state = state.WithTaskOverlay(90, Pid);
        bool on = works && !Typed && (!TaskOverlay || Next(0, 2) == 0);
        Heard = Resident && (on && Session || Heard && (works || KeepsMic == 2 || KeepsMic == 3 && Now < micUntil ||
            KeepsMic == 1 && (Shown || Now < goneAt + MicLag)));
        return (state, on || KeepsMic > 0 && Heard);
    }

    internal SkydiveWindow Read()
    {
        Spend(Next(3, 9));
        return BlindAt?.Invoke(Now) == true || Unreadable > 0 && Chance() < Unreadable ? default : Peek();
    }

    // The command of the taskbar entry. The same command opens, puts away and stops, so what it does depends on the
    // app alone. Like the real call it is not sent if the app has changed since the reading.
    internal bool? Activate(SkydiveWindow expected) => Activate(expected, null);

    // stands: asked last. After that nothing may take any time.
    internal bool? Activate(SkydiveWindow expected, Func<bool>? stands)
    {
        Spend(Next(4, 20) + (SlowReads > 0 ? Next(0, SlowReads) : 0));
        if (!expected.SameStopTarget(Peek()) || expected.State == SkydiveState.Open && View == SkydiveView.None ||
            expected.State != SkydiveState.Closed && expected.Bar == 0 || stands?.Invoke() == false) return false;
        if (Now - (stands == null ? 60 : 0) > HiddenAt && !expected.Working) Harm.Add("a command after the deck was hidden");
        if (Working)
        {
            if (!expected.Working) Harm.Add("a start stopped a running session");
            if (StopRefused) { Refused++; return false; }
            Stops++;
            if (!StopIgnored) End(StopsIn);
        }
        else if (Shown)
        {
            if (AwayRefused) { Refused++; return false; }
            Aways++;
            if (Typing) Harm.Add("the user's text was thrown away");
            if (Now - 60 > HandFrom && Now < HandUntil) Harm.Add("the bar went away under the user's hand");
            if (Opens > 0 && Now - BarAt < 2900 && !expected.Working) Harm.Add("the app got no time to listen"); // a stop means just that
            if (AwayIgnored) return true;
            WorkFrom = long.MaxValue;
            BarUntil = goneAt = Now + ClosesIn;
            if (EndsWithBar) Resident = false;
        }
        else
        {
            if (OpenRefused) { Refused++; return false; }
            Opens++;
            if (Now < goneAt + RestsFor) { Harm.Add("the app was opened before it was ready"); return true; }
            if (IgnoresOpens) { commandAt = Now; return true; }
            Show(OpensIn, Mute || DeafOpens > 0 ? -1 : HearsIn);
            if (DeafOpens > 0) DeafOpens--;
            else if (DropOpens > 0)
            {
                DropOpens--;
                WorkUntil = WorkFrom + Next(20, 130);
                FrameUntil = WorkUntil + FrameLasts;
            }
        }
        commandAt = Now;
        return true;
    }

    internal string Launch() => Launch(null);

    internal string Launch(Func<bool>? stands)
    {
        Spend(Next(10, 60) + (SlowReads > 0 ? Next(0, SlowReads) : 0));
        if (Peek() != new SkydiveWindow(SkydiveState.Closed)) { Harm.Add("a second copy was launched"); return GeuttunDeckSkydive.CheckStart; }
        if (stands?.Invoke() == false) return GeuttunDeckSkydive.CheckStart;
        if (Now - (stands == null ? 120 : 0) > HiddenAt) Harm.Add("a launch after the deck was hidden");
        if (OpenRefused) { Refused++; return GeuttunDeckSkydive.CheckStart; }
        Launches++;
        Resident = true;
        Show(LaunchesIn, LaunchHearsIn);
        entryAt = BarAt + EntryIn;
        return "✓";
    }

    // The keyboard shortcut of the official app, pressed by the user, opens it like the taskbar entry.
    internal void OpenByHand() => Show(0, HearsIn);
    internal void CloseByHand(long at) => (BarUntil, goneAt) = (at, at);
    // A session, seen by the reader of the key, that ended just now.
    internal void Finished(bool barStays)
    {
        (BarAt, WorkFrom, WorkUntil, BarStays) = (0, 0, long.MaxValue, barStays);
        Peek();
        End(0);
    }
    // The user goes to the microphone and clicks it. Then the app begins to listen, if its bar is still there.
    internal void ClickByHand(long from, long click, int listens = 0)
    {
        (HandFrom, HandUntil) = (from, click);
        if (Now >= click && Shown && WorkFrom == long.MaxValue) WorkFrom = Now + listens;
    }

    private void Show(int bar, int listening)
    {
        BarAt = Now + bar;
        BarUntil = WorkUntil = long.MaxValue;
        WorkFrom = listening < 0 ? long.MaxValue : BarAt + listening;
    }

    private void End(int after)
    {
        WorkUntil = Now + after;
        FrameUntil = WorkUntil + FrameLasts;
        micUntil = WorkUntil + MicLag;
        if (!BarStays) BarUntil = goneAt = WorkUntil;
    }

    internal bool Escape()
    {
        Spend(3);
        Escapes++;
        if (Now - lastEscape < 1000 && Working) End(100);
        lastEscape = Now;
        return true;
    }

    // command: the helper of a single command, for example of a call. It has no deck that can press Esc, and no memory.
    internal GeuttunDeckSkydive Controller(Action<string>? report = null, GeuttunDeckSkydive.PressLimits? limits = null,
        Func<SkydiveWindow, bool?>? activate = null, bool command = false) =>
        new(Read, activate ?? Activate, command ? null : Escape)
        {
            Now = () => Now, Wait = Wait, Report = report, Limits = limits ?? new(),
            SessionLeft = _ => Shown || Working || Now < Math.Max(FrameUntil, LeftUntil), // the panel of an open bar is a window as well
            MicLeft = _ => { Spend(Next(2, 6)); return Windows().Item2; },
            Answers = _ => { bool busy = BarAt != long.MaxValue && Now < BarAt - FreeFor || Hangs && Shown && BarUntil != long.MaxValue;
                Spend(busy ? 250 : Next(0, 4)); return !busy; },
            MicIdle = seen => { Spend(Next(6, 24)); return seen == Peek() && MicIdle; }, // sampling the icon takes a few frames
            Pointed = _ => { Spend(Next(0, 3)); return Shown && Now >= HandFrom && Now < HandUntil; },
            Memory = command ? null : new(_ => Version, () => Remembered, value => Remembered = value)
        };

    internal Task<string> Press(SkydiveWindow face, GeuttunDeckSkydive key, Func<bool>? current = null, bool mayStart = true)
    {
        Confirmed = default;
        return key.Press(face, current ?? (() => true), Launch, seen => Confirmed = seen, mayStart);
    }

    // The deck answers whether the press still stands. While other programs hold up all window work it does not
    // answer in time, and every such question costs its full 450 ms.
    internal bool Answer(double late)
    {
        if (Chance() >= late) { Spend(Next(0, 6)); return true; }
        Spend(450);
        throw new TimeoutException();
    }
}
