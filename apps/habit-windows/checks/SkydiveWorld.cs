using System.Drawing;
using ProPig.Habits;

// A simulated official app, mouse and hand on a virtual clock, behind the real press and click code. Nothing
// here reads or touches Windows. Every wait only moves the clock, so thousands of presses take seconds.
internal sealed class SkydiveWorld(int seed)
{
    internal static readonly Point Mic = new(935, -413);
    private readonly Random random = new(seed);
    private readonly object gate = new();
    private long now = 100_000;

    // The app. Times are moments on the virtual clock.
    internal bool Resident = true;
    internal long BarAt = long.MaxValue, WorkFrom = long.MaxValue, WorkUntil = long.MaxValue;
    internal int OpensIn = 400, Animation = 350, SelfStartsIn = -1, HearsIn = 900, StopsIn = 300;
    internal bool Deaf, OpenRefused, StopRefused, StopIgnored, CoveredMic;
    internal bool TaskOverlay; // a work overlay per monitor, listed in another order at every reading
    internal long LeftUntil; // windows of a finished session are still on the screen
    internal long BlinkUntil; // a running session reads as closed, only its windows give it away
    internal double Unreadable; // share of readings Windows cannot answer
    internal Func<long, bool>? BlindAt;
    internal uint Pid = 32;
    internal long HiddenAt = long.MaxValue; // the user hides the deck

    // The hand on the mouse: movements and held buttons or keys as periods.
    internal readonly List<(long From, long To, int Dx, int Dy)> Moves = [];
    internal readonly List<(long From, long To)> Holds = [];

    // What the press did.
    internal int Clicks, Opens, Stops, Refused, Escapes, StopsWhileIdle;
    internal readonly List<string> Harm = [];
    private Point place = new(-2040, 271);
    private long placedAt = 100_000, lastEscape;
    internal readonly Point Origin = new(-2040, 271);

    internal long Now { get { lock (gate) return now; } }
    internal int Next(int from, int to) { lock (gate) return random.Next(from, to); }
    internal double Chance() { lock (gate) return random.NextDouble(); }
    internal void Spend(int milliseconds) { lock (gate) now += milliseconds; }
    internal Task Wait(int milliseconds) { Spend(milliseconds + Next(0, 12)); return Task.CompletedTask; }

    internal bool Working { get { lock (gate) return now >= WorkFrom && now < WorkUntil; } }
    internal bool Shown { get { lock (gate) return now >= BarAt; } }
    internal bool MicShown => Shown && !Working && Now >= BarAt + Animation && !CoveredMic && Now < WorkFrom;

    internal SkydiveWindow Peek()
    {
        var idle = new SkydiveWindow(SkydiveState.Closed, 0, Resident ? Pid : 0, Resident ? 17 : 0);
        var state = Shown ? idle with { State = SkydiveState.Open, Handle = 100, Bar = 100, ProcessId = Pid, Taskbar = 17 } : idle;
        if (!Working || Now < BlinkUntil) return state;
        if (!TaskOverlay) return state.WithCapture(true);
        return (state with { ProcessId = Pid, Taskbar = 17 }).WithTaskOverlay(140 + Next(0, 6), Pid).WithCapture(Next(0, 2) == 0);
    }

    internal SkydiveWindow Read()
    {
        Spend(Next(3, 9));
        return BlindAt?.Invoke(Now) == true || Unreadable > 0 && Chance() < Unreadable ? default : Peek();
    }

    // The taskbar command: opens a hidden bar, stops a running session. It is a toggle.
    internal bool? Activate(SkydiveWindow expected)
    {
        Spend(Next(4, 20));
        if (Working)
        {
            if (!expected.Working) Harm.Add("a start stopped a running session");
            if (StopRefused) { Refused++; return false; }
            Stops++;
            if (!StopIgnored) WorkUntil = Now + StopsIn;
            return true;
        }
        if (expected.Working) { StopsWhileIdle++; return false; }
        if (OpenRefused) { Refused++; return false; }
        Show();
        return true;
    }

    internal string Launch()
    {
        Spend(Next(10, 60));
        if (OpenRefused) { Refused++; return GeuttunDeckSkydive.CheckStart; }
        Show();
        return "✓";
    }

    private void Show()
    {
        Opens++;
        Resident = true;
        BarAt = Now + OpensIn;
        if (SelfStartsIn >= 0) WorkFrom = BarAt + SelfStartsIn;
    }

    internal bool Escape()
    {
        Spend(3);
        Escapes++;
        if (Now - lastEscape < 1000 && Working) WorkUntil = Now + 100;
        lastEscape = Now;
        return true;
    }

    internal bool Held() => Holds.Any(hold => Now >= hold.From && Now < hold.To);

    private long LastInput()
    {
        long last = 0, at = Now;
        foreach (var (from, to, _, _) in Moves) if (from <= at) last = Math.Max(last, Math.Min(at, to));
        foreach (var (from, to) in Holds) if (from <= at) last = Math.Max(last, to <= at ? to : from);
        return last;
    }

    private Size Hand(long from, long to)
    {
        double x = 0, y = 0;
        foreach (var move in Moves)
        {
            long a = Math.Max(from, move.From), b = Math.Min(to, move.To);
            if (b <= a) continue;
            double part = (double)(b - a) / (move.To - move.From);
            x += move.Dx * part;
            y += move.Dy * part;
        }
        return new((int)Math.Round(x), (int)Math.Round(y));
    }

    internal Point Pointer() => place + Hand(placedAt, Now);

    // Where the pointer would be if nobody had borrowed it.
    internal Point Expected() => Origin + Hand(100_000, Now);

    private bool Put(Point target) { place = target; placedAt = Now; return true; }

    private uint Click()
    {
        Clicks++;
        if (Pointer() is var at && (Math.Abs(at.X - Mic.X) > 3 || Math.Abs(at.Y - Mic.Y) > 3)) Harm.Add($"a click beside the microphone at {at}");
        if (Held()) Harm.Add("a click while the user holds a button");
        if (Now - 60 > HiddenAt) Harm.Add("a click after the deck was hidden"); // the last look at the icon takes a moment
        if (Working) Harm.Add("a click on a running session");
        else if (!Shown) Harm.Add("a click without the bar");
        else if (!Deaf) WorkFrom = Now + HearsIn;
        Spend(45);
        return 2;
    }

    internal WindowsLaunchMonitor.MicPointer Hand() => new(() => Pointer(), Put, Held,
        () => (uint)Math.Clamp(Now - LastInput(), 0, 100_000), milliseconds => Spend(milliseconds + Next(0, 16)), Click, () => { });

    internal MicTap Tap(SkydiveWindow seen, Func<bool> fresh)
    {
        Spend(Next(4, 14));
        if (seen != Read() || !MicShown) return MicTap.NotReady;
        return WindowsLaunchMonitor.MicResult(WindowsLaunchMonitor.SingleMicClick(Mic, Hand(), () =>
        {
            bool same = fresh() && seen == Read() && MicShown;
            Spend(Next(6, 24)); // sampling the icon takes a few frames
            return same && MicShown;
        }));
    }

    internal GeuttunDeckSkydive Controller(Action<string>? report = null, GeuttunDeckSkydive.PressLimits? limits = null) =>
        new(Read, Activate, Escape) { Now = () => Now, Wait = Wait, MicIdle = _ => MicShown, SessionLeft = _ => Working || Now < LeftUntil,
            Report = report, Limits = limits ?? new() };

    internal Task<string> Press(SkydiveWindow face, GeuttunDeckSkydive key, Func<bool>? current = null, bool mayStart = true) =>
        key.Press(face, current ?? (() => true), Launch, Tap, _ => { }, mayStart);

    // The deck answers whether the press still stands. While other programs hold up all window work it does not
    // answer in time, and every such question costs its full 450 ms.
    internal bool Answer(double late)
    {
        if (Chance() >= late) { Spend(Next(0, 6)); return true; }
        Spend(450);
        throw new TimeoutException();
    }

    // A hand that has just pressed the key with the mouse: it lets go a little later and keeps moving.
    internal void PressedWithMouse()
    {
        Holds.Add((Now, Now + Next(0, 60)));
        long at = Now, until = Chance() < .25 ? at : at + Next(60, 900);
        while (at < until)
        {
            long to = at + Next(8, 60);
            Moves.Add((at, to, Next(-40, 40), Next(-40, 40)));
            at = to + (Chance() < .3 ? Next(10, 90) : 0);
        }
    }
}
