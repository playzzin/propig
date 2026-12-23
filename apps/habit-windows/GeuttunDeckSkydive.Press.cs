using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ProPig.Habits;

// What one look at the official microphone led to. NotReady and InUse mean that nothing was sent, so
// the same press may look again. A lost foreground ends the gesture. Sent and Failed consume it.
internal enum MicTap { NotReady, InUse, Sent, Failed, FocusLost }

// One press of the Skydive key on the deck or on a hardware key. The face the user pressed decides only the
// intent, start or stop. Everything else is read again, because the official app keeps changing under the
// finger. Looking again is free; one press sends at most one opening request, one microphone click and one
// stop request, and it never turns a start into a stop or a stop into a start.
internal sealed partial class GeuttunDeckSkydive
{
    // Capture and work alternate within seconds, so this does not name one of them.
    internal const string Started = "✓ Skydive를 시작했어요. 같은 버튼으로 중지해요.";
    internal const string AlreadyWorking = "✓ Skydive가 이미 작업 중이에요. 다시 누르면 중지해요.";
    internal const string AlreadyStopped = "✓ Skydive 음성 작업이 이미 끝났어요.";
    internal const string NotOpened = "! Skydive가 제때 열리지 않았어요. 잠시 뒤 다시 눌러 주세요.";
    internal const string MicHidden = "! Skydive 입력창에서 마이크 모양을 확인할 수 없어 누르지 않았어요. 입력 중이거나 창이 가려졌는지 확인해 주세요.";
    internal const string MicInUse = "! 마우스 버튼이나 키를 누르고 있어 시작하지 않았어요. 다시 눌러 주세요.";
    internal const string MicFailed = "! Windows가 클릭을 전달하지 못했어요. Skydive의 마이크를 눌러 주세요.";
    internal const string MicIgnored = "! 마이크가 아직 대기 중이에요. Skydive 입력창에서 마이크를 확인해 주세요.";
    internal const string MicFocus = "! 입력을 받을 창을 확인하지 못해 마이크를 누르지 않았어요. 그뚠뎃과 Skydive 위에 열린 창을 확인해 주세요.";
    internal const string DeckLate = "! PC가 바빠 마이크를 제때 누르지 못했어요. 잠시 뒤 다시 눌러 주세요.";

    // Milliseconds. Unreadable: no state before anything was sent. Ended: closed for this long means that a
    // session is over, whatever windows it left. Covered: the open bar shows no idle microphone. Click: from
    // the opening request to the click. Confirm: from the click to real capture. Total: a start never waits
    // longer than this, whatever stage it is in.
    internal sealed record PressLimits(int Unreadable = 2500, int Ended = 1000, int Covered = 4000, int Click = 15000,
        int Confirm = 10000, int Stop = 8000, int Total = 60000);
    // The hardware keys drop their helper, and with it the press, after 18 seconds without an answer.
    internal static readonly PressLimits DeviceKey = new(Click: 10000, Confirm: 6000, Total: 16500);

    private long nextPress;
    internal PressLimits Limits { get; init; } = new();
    internal Func<long> Now { get; init; } = () => Environment.TickCount64;
    internal Func<int, Task> Wait { get; init; } = Task.Delay;
    // Recognizes the idle microphone without touching it, to tell a click without any effect from an unclear one.
    internal Func<SkydiveWindow, bool>? MicIdle { get; init; }
    // Windows of a session are visible although the app reads as closed.
    internal Func<SkydiveWindow, bool>? SessionLeft { get; init; }
    // One line per finished press: state codes, times and counts only.
    internal Action<string>? Report { get; init; }

    private sealed class Attempt(Func<bool> current, Func<long> clock,
        Func<SkydiveWindow, Func<bool>, MicTap>? idleCommand)
    {
        private int ended;
        internal int Unread, Busy, Left, Hidden, InUse, Escapes;
        internal long Late; // spent on questions the deck did not answer in time
        internal long? Opened, Requested;
        internal readonly Func<SkydiveWindow, Func<bool>, MicTap>? IdleCommand = idleCommand;
        internal bool ViaTaskbar;
        internal long? Clicked => ViaTaskbar ? null : Requested;

        // null: the deck could not answer in time (a settings file in use, or other programs that hold up all
        // window work of the PC). That is neither a permission to act nor a reason to give the press up.
        internal bool? Ask()
        {
            if (Volatile.Read(ref ended) != 0) return false;
            long asked = clock();
            try { return current() && Volatile.Read(ref ended) == 0; }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or
                InvalidDataException or JsonException or OperationCanceledException)
            {
                Busy++;
                Late += clock() - asked;
                return null;
            }
        }

        internal void End() => Volatile.Write(ref ended, 1);
    }

    // mayStart: false when the face has lost its reading shortly after a working session. The user may
    // be trying to stop that session, so the press must not open the microphone.
    internal async Task<string> Press(SkydiveWindow displayed, Func<bool> current, Func<string> open,
        Func<SkydiveWindow, Func<bool>, MicTap> microphone, Action<SkydiveWindow> confirmed, bool mayStart = true,
        Func<SkydiveWindow, Func<bool>, MicTap>? idleCommand = null)
    {
        long began = Now(), next = Interlocked.Read(ref nextPress);
        if (began < next || Interlocked.CompareExchange(ref nextPress, long.MaxValue, next) != next) return Busy;
        var press = new Attempt(current, Now, idleCommand);
        var shown = displayed;
        string result = CheckStart;
        try
        {
            if (displayed.State == SkydiveState.Unknown)
            {
                displayed = await Settle(press);
                if (displayed.State == SkydiveState.Unknown) return result = Unavailable;
                if (!displayed.Working && !mayStart) return result = Changed;
            }
            return result = displayed.Working ? await Stop(displayed, press, confirmed)
                : await Start(press, open, microphone, confirmed);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or
            Win32Exception or InvalidOperationException or TimeoutException or OperationCanceledException)
        { return result = "! Skydive 연결을 확인할 수 없어요. 공식 앱 상태를 확인해 주세요."; }
        finally
        {
            press.End();
            // Also cover the second release of a double click after a fast result.
            Interlocked.Exchange(ref nextPress, Now() + 500);
            Report?.Invoke($"{(displayed.Working ? "stop" : "start")} from={GeuttunSkydiveCommand.Reading(shown)} " +
                $"{Outcome(result)} total={Now() - began} open={press.Opened - began} click={press.Clicked - began} " +
                (press.ViaTaskbar ? $"idle-command={press.Requested - began} " : "") +
                $"unread={press.Unread} busy={press.Busy} late={press.Late} left={press.Left} hidden={press.Hidden} inuse={press.InUse} esc={press.Escapes}");
        }
    }

    private static string Outcome(string result) => result switch
    {
        AlreadyListening or AlreadyWorking or AlreadyStopped => "already",
        _ when result.StartsWith('✓') => "ok",
        CheckStart => "start-unconfirmed", StartTimeout => "start-timeout", CheckStop => "stop-unconfirmed",
        KeyChanged => "key-changed", Changed => "changed", Unavailable => "unreadable", NotOpened => "not-opened", DeckLate => "deck-late",
        MicHidden => "mic-hidden", MicInUse => "mic-in-use", MicFailed => "mic-failed", MicIgnored => "mic-ignored",
        MicFocus => "mic-focus",
        _ => "error"
    };

    private async Task<string> Start(Attempt press, Func<string> open,
        Func<SkydiveWindow, Func<bool>, MicTap> microphone, Action<SkydiveWindow> confirmed)
    {
        long began = Now(), steadySince = began, latest = began + Limits.Total, deadline = began + Limits.Covered;
        void Extend(int milliseconds) => deadline = Now() + milliseconds;
        // The app does not have to pay for a deck that answers late.
        long Until() => Math.Min(deadline + Math.Min(press.Late, Limits.Covered), latest);
        long? unreadSince = null, workedAt = null, closedSince = null;
        int refused = 0;
        uint host = 0;
        nint taskbar = 0, input = 0;
        MicTap? blocked = null;
        // before: the reading just before this one. known: the last state, which a missing reading does not change.
        SkydiveWindow before = default, known = default;
        // Why nothing was clicked, as far as this press could see.
        string Reason(string otherwise) => blocked switch { null => press.Late > 0 ? DeckLate : otherwise, MicTap.InUse => MicInUse, _ => MicHidden };
        while (true)
        {
            var seen = await Look();
            long now = Now();
            var allowed = press.Ask();
            if (allowed == false) return KeyChanged;
            // Nothing more is sent after the request, nor once the app has started by itself, not even if
            // that was visible for a single reading.
            bool spent = press.Requested != null || workedAt != null;
            if (seen.State == SkydiveState.Unknown)
            {
                press.Unread++;
                unreadSince ??= now;
                before = default;
                if (now >= Until()) return spent ? CheckStart : Reason(press.Opened != null ? CheckStart : Unavailable);
                if (!spent && press.Opened == null && now - unreadSince >= Limits.Unreadable) return Unavailable;
                await Wait(60);
                continue;
            }
            unreadSince = null;
            // The face can be stale, but a gesture must never migrate to a replacement host or idle bar.
            // Once the bar has been seen open, closing it is cancellation, not a request to open it again.
            if ((seen.ProcessId != 0 && host != 0 && seen.ProcessId != host) ||
                (seen.Taskbar != 0 && taskbar != 0 && seen.Taskbar != taskbar))
                return spent ? CheckStart : Changed;
            if (seen.ProcessId != 0) host = seen.ProcessId;
            if (seen.Taskbar != 0) taskbar = seen.Taskbar;
            if (!spent && !seen.Working)
            {
                if (input != 0 && (seen.State != SkydiveState.Open || seen.Bar != input)) return Changed;
                if (seen.State == SkydiveState.Open) input = seen.Bar;
            }
            if (seen.Working)
            {
                // Two readings in a row, so a window that flashes by is not reported as a session.
                if (before.Working && before.ProcessId == seen.ProcessId)
                {
                    confirmed(seen);
                    return press.Requested != null || press.Opened != null ? Started
                        : seen.State == SkydiveState.Listening ? AlreadyListening : AlreadyWorking;
                }
                if (!spent) Extend(Limits.Confirm);
                workedAt = now;
                before = seen;
                await Wait(60);
                continue;
            }

            bool steady = seen == before;
            if (seen != known) steadySince = now;
            before = known = seen;
            if (spent)
            {
                // Only the app can confirm a start. Never follow a pending command with a mouse click.
                if (now >= Until())
                    return press.Requested != null && workedAt == null && await Ask(MicIdle, seen, unclear: false) ? MicIgnored : CheckStart;
                // It was working for a moment without our help and is idle again.
                if (press.Requested == null && press.Opened == null && now - workedAt >= 1500) return Changed;
                if (press.ViaTaskbar || press.Requested == null || seen.State != SkydiveState.Closed) closedSince = null;
                else if (now - (closedSince ??= now) >= 1500) return CheckStart;
                await Wait(60);
                continue;
            }

            if (now >= Until())
                return press.Opened != null && seen.State != SkydiveState.Open ? NotOpened : Reason(StartTimeout);
            if (steady && allowed == true)
            {
                if (seen.State == SkydiveState.Closed && press.Opened == null)
                {
                    // Usually the rest of a session that has just ended. But a running one that cannot be seen for a
                    // moment looks the same, and the request would stop it. The time tells them apart.
                    if (now - steadySince < Limits.Ended && await Ask(SessionLeft, seen, unclear: true)) press.Left++;
                    else
                    {
                        if (await Open(seen, open))
                        {
                            press.Opened = Now();
                            Extend(Limits.Click);
                        }
                        else if (++refused == 3) return NotOpened;
                        before = default;
                    }
                }
                // The second release of a double click must not meet the borrowed pointer. A bar that has just
                // opened gets a moment to finish its animation and to start listening by itself.
                else if (seen.State == SkydiveState.Open && now - began >= 240 &&
                    (press.Opened == null || now - steadySince >= 600))
                {
                    int late = press.Busy;
                    // The Windows key itself is the direct gesture. For an already-open idle bar
                    // use its verified taskbar command instead of moving the mouse. Never restore
                    // twice if this very press just opened the app.
                    press.ViaTaskbar = press.Opened == null && press.IdleCommand != null &&
                        seen is { ProcessId: not 0, Bar: not 0, Taskbar: not 0 };
                    var tap = await Tap(seen, press, press.ViaTaskbar ? press.IdleCommand! : microphone, Until);
                    if (tap == MicTap.Failed) return press.ViaTaskbar ? CheckStart : MicFailed;
                    if (tap == MicTap.FocusLost) return MicFocus;
                    if (tap == MicTap.Sent)
                    {
                        press.Requested = Now();
                        Extend(Limits.Confirm);
                    }
                    else if (tap == MicTap.InUse) press.InUse++;
                    else if (press.Busy == late) press.Hidden++;
                    // Refused only because the time ran out or the deck was late: that says nothing about the microphone.
                    if (tap != MicTap.NotReady || press.Busy == late && Now() < Until()) blocked = tap;
                }
            }
            await Wait(steady ? 60 : 25);
        }
    }

    private async Task<string> Stop(SkydiveWindow displayed, Attempt press, Action<SkydiveWindow> confirmed)
    {
        long deadline = Now() + Limits.Stop;
        long? unreadSince = null, askedAt = null, idleSince = null;
        long lastIdle = 0;
        int idleReads = 0, refused = 0;
        SkydiveWindow before = default;
        while (true)
        {
            var seen = await Look();
            long now = Now();
            if (seen.State == SkydiveState.Unknown)
            {
                press.Unread++;
                unreadSince ??= now;
                before = default;
                if (now >= deadline || askedAt == null && now - unreadSince >= Limits.Unreadable)
                    return askedAt == null ? Unavailable : CheckStop;
                await Wait(60);
                continue;
            }
            unreadSince = null;
            // Never stop, or claim to have stopped, another host than the one on the pressed face.
            if (seen.Working ? !displayed.SameStopTarget(seen)
                : seen.ProcessId != 0 && seen.ProcessId != displayed.ProcessId) return askedAt == null ? Changed : CheckStop;
            // One overlay can disappear several frames before the mic starts. Wait for a short
            // idle span, without delaying the stop request itself or resending it during that gap.
            if (now >= deadline) return CheckStop;
            if (seen.Working) idleSince = null;
            if (!seen.Working)
            {
                // A slow but readable PC must still be able to stop. Only a gap with a missing
                // sample breaks continuity. A single slow read must not count as the entire span.
                if (idleSince == null || before.State == SkydiveState.Unknown && now - lastIdle > 240)
                {
                    idleSince = now;
                    idleReads = 0;
                }
                lastIdle = now;
                if (++idleReads >= 3 && now - idleSince >= 300)
                {
                    confirmed(seen);
                    // It may have ended by itself under the finger. Never answer that with a new start.
                    return askedAt == null ? AlreadyStopped
                        : seen.State == SkydiveState.Open ? "✓ 작업을 종료했어요. Skydive는 입력 대기 중이에요."
                        : "✓ Skydive 작업을 종료했어요.";
                }
            }
            else if (before.Working && askedAt == null)
            {
                // Stopping is safe and was asked for on a verified face: a busy deck does not hold it back.
                if (press.Ask() == false) return KeyChanged;
                var delivered = await Send(() => activate(seen));
                if (delivered != false || ++refused == 3)
                {
                    // The taskbar command is a toggle, so it is never repeated. If it was refused there is
                    // nothing to wait for either.
                    askedAt = delivered == false ? Now() - 650 : Now();
                }
                seen = default;
            }
            else if (before.Working && press.Escapes < 2 && now - askedAt >= (press.Escapes == 0 ? 650 : 1500) &&
                press.Ask() == true && Escape())
            {
                // The documented stop-only gesture, Esc twice within a second outside the input bar.
                await Wait(160);
                var same = await Look();
                if (same.Working && displayed.SameStopTarget(same) && Now() - now < 900 && press.Ask() == true) Escape();
                press.Escapes++;
                askedAt = Now();
                seen = default;
            }
            before = seen;
            await Wait(60);
        }
    }

    // A slow or failed Windows query is one missing reading, not an answer.
    private async Task<SkydiveWindow> Look()
    {
        try { return await Task.Run(read).WaitAsync(TimeSpan.FromMilliseconds(900)); }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or COMException or
            Win32Exception or InvalidOperationException) { return default; }
    }

    // The face had no reading yet, for example right after the deck was opened.
    private async Task<SkydiveWindow> Settle(Attempt press)
    {
        long began = Now();
        SkydiveWindow before = default;
        while (true)
        {
            var seen = await Look();
            if (seen.State == SkydiveState.Unknown) press.Unread++;
            else if (seen == before) return seen;
            if (Now() - began >= 1200 || press.Ask() == false) return default;
            before = seen;
            await Wait(40);
        }
    }

    // true: requested, or it may still take effect. It is never sent a second time.
    private async Task<bool> Open(SkydiveWindow seen, Func<string> open)
    {
        bool resident = seen.Taskbar != 0 && seen.ProcessId != 0;
        return await Send(() => resident ? activate(seen) : open().StartsWith('✓')) != false;
    }

    private static async Task<bool?> Send(Func<bool?> request)
    {
        try { return await Task.Run(request).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (TimeoutException) { return null; }
    }

    private async Task<MicTap> Tap(SkydiveWindow seen, Attempt press, Func<SkydiveWindow, Func<bool>, MicTap> microphone,
        Func<long> until)
    {
        int withdrawn = 0;
        bool Fresh() => Volatile.Read(ref withdrawn) == 0 && Now() < until() && press.Ask() == true &&
            Volatile.Read(ref withdrawn) == 0;
        var click = Task.Run(() => microphone(seen, Fresh));
        try { return await click.WaitAsync(TimeSpan.FromMilliseconds(2500)); }
        catch (TimeoutException) when (!click.IsCompleted) { Volatile.Write(ref withdrawn, 1); }
        // Too slow to trust. The permission is withdrawn, but the click may have gone out just before.
        try { return await click.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (TimeoutException) { return MicTap.Sent; }
    }

    private static async Task<bool> Ask(Func<SkydiveWindow, bool>? question, SkydiveWindow seen, bool unclear)
    {
        if (question == null) return false;
        try { return await Task.Run(() => question(seen)).WaitAsync(TimeSpan.FromMilliseconds(900)); }
        catch (TimeoutException) { return unclear; }
    }

    private bool Escape()
    {
        try { return deckEscape?.Invoke() == true; }
        catch (TimeoutException) { return false; }
    }
}
