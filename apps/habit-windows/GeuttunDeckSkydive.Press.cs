using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ProPig.Habits;

// One press of the Skydive key on the deck or on a hardware key. The face the user pressed decides only the
// intent, start or stop. Everything else is read again, because the official app keeps changing under the
// finger. Looking again is free, but a press never turns a start into a stop or a stop into a start.
//
// The official app runs with UI access. Windows drops every click, key and close request from here on the way
// to it, and still reports the input as sent. Only the command of its own taskbar entry arrives. That command
// opens the closed app. It stops a running session, and it puts an idle input bar away, but nothing makes a bar that
// is already open listen. The app used to listen by itself when it was opened. So a press puts that bar away and opens
// the app again. The first start after signing in needs this too, because a launch only brings up the bar.
// After a long pause the closed app was seen to come up without listening, too, while it fetched the list of its
// models. It listened when it was opened again, so the same press does that once.
// Since 26.1218.6710.0 it does not listen by itself at all. Then a press brings up the bar once, says that its microphone
// has to be clicked, and leaves a bar that is already open alone. GeuttunSkydiveMemory knows the version.
// The app can also be stuck. Twice on record it kept its microphone on after a session. It did not put its bar away any
// more, and once that had been closed by hand, it did not open again. Nothing from here brings it back. The press says so
// as soon as it can tell, sends nothing more and leaves the rest to the user. It never ends the process of the app.
// One press sends at most one launch, two requests to put an idle bar away, two to open the app and one to stop.
internal sealed partial class GeuttunDeckSkydive
{
    // Capture and work alternate within seconds, so this does not name one of them.
    internal const string Started = "✓ Skydive를 시작했어요. 같은 버튼으로 중지해요.";
    internal const string AlreadyWorking = "✓ Skydive가 이미 작업 중이에요. 다시 누르면 중지해요.";
    internal const string AlreadyStopped = "✓ Skydive 음성 작업이 이미 끝났어요.";
    internal const string NotOpened = "! Skydive가 제때 열리지 않았어요. 잠시 뒤 다시 눌러 주세요.";
    internal const string MicHidden = "! Skydive 입력창이 비어 있는지 확인할 수 없어 그대로 두었어요. 입력 중이거나 창이 가려졌는지 확인해 주세요.";
    internal const string MicIgnored = "! 마이크가 아직 대기 중이에요. Skydive 입력창에서 마이크를 눌러 주세요.";
    // The bar is up, and the user has to do the rest. With an app that does not listen by itself this is all there is.
    internal const string BarOnly = "✓ Skydive를 열었어요. 입력창의 마이크를 누르면 듣기 시작해요.";
    internal const string NeverListens = "! 입력창이 이미 열려 있어요. 이 버전의 Skydive는 스스로 듣지 않으니 입력창의 마이크를 눌러 주세요.";
    internal const string MicStays = "! 대화는 끝났지만 공식 앱이 마이크를 끄지 못했어요. 앱을 정상 종료한 뒤 다시 열어 주세요.";
    internal const string AppStuck = "! 공식 Skydive 앱이 반응하지 않아요. 앱을 정상 종료한 뒤 다시 열고, 그래도 안 되면 PC를 다시 시작해 주세요.";
    internal const string DeckLate = "! PC가 바빠 제때 시작하지 못했어요. 잠시 뒤 다시 눌러 주세요.";

    // Milliseconds. Unreadable: no state before anything was sent. Ended: closed for this long means that a
    // session is over, whatever windows it left. Rested: from the moment a bar has gone until the app is opened
    // again. One second is the shortest pause the installed app was seen to accept. Covered: the open bar shows
    // no idle microphone. Settled: a bar that has just come up does not start to listen by itself. Deaf: the app
    // was opened here and its microphone is still idle. The slowest start on record needed 2.5 seconds. Away:
    // from the request to put the bar away to the one that opens the app. Open: from an opening request to the
    // bar. Confirm: from the bar to real capture. The app was seen to show its windows for 8 seconds before it
    // listened. Heard: it has to keep the microphone for so long, because it once let go of it after 77 ms. Brief:
    // nobody can have stopped it sooner. Obeys: from the request to stop to the gesture that is tried after it. The
    // bar needs up to a second to look idle again. Total: a start never waits longer, whatever stage it is in.
    // Ignored: an app that was asked to open and has shown nothing for so long may be stuck. Free: it must also have
    // answered for so long. While it is busy it does not, and right after that its bar can still come up. Stays: the
    // microphone goes off with the session, or a moment later. After so long it will not.
    internal sealed record PressLimits(int Unreadable = 2500, int Ended = 1000, int Rested = 1200, int Covered = 4000,
        int Settled = 1500, int Deaf = 3000, int Away = 6000, int Open = 15000, int Confirm = 10000, int Heard = 250,
        int Brief = 1000, int Obeys = 2000, int Stop = 8000, int Total = 45000, int Ignored = 5000, int Free = 500,
        int Stays = 3000);
    // The hardware keys drop their helper, and with it the press, after 18 seconds without an answer.
    internal static readonly PressLimits DeviceKey = new(Open: 12500, Total: 16500);

    private long nextPress, rested; // rested: a session stopped here has made way for the next one
    private uint ignoring; // this process of the app was asked to open, was not busy, and showed nothing
    internal PressLimits Limits { get; init; } = new();
    internal Func<long> Now { get; init; } = () => Environment.TickCount64;
    internal Func<int, Task> Wait { get; init; } = Task.Delay;
    // The open bar shows its idle microphone: nobody is typing, talking or being asked something there.
    internal Func<SkydiveWindow, bool>? MicIdle { get; init; }
    // Windows of a session are visible although the app reads as closed.
    internal Func<SkydiveWindow, bool>? SessionLeft { get; init; }
    // The app reads as closed or idle, and its microphone is still on.
    internal Func<SkydiveWindow, bool>? MicLeft { get; init; }
    // The pointer is on the input panel, where a click on the microphone starts a session.
    internal Func<SkydiveWindow, bool>? Pointed { get; init; }
    // Whether the installed version listens by itself when it is opened.
    internal GeuttunSkydiveMemory? Memory { get; init; }
    // The app handles what is sent to its taskbar entry. While it is busy, for example with opening, it does not.
    internal Func<SkydiveWindow, bool>? Answers { get; init; }
    // One line per finished press: state codes, times and counts only.
    internal Action<string>? Report { get; init; }

    private sealed class Attempt(Func<bool> current, Func<long> clock)
    {
        private int ended;
        internal readonly long Began = clock();
        internal int Unread, Busy, Left, Hidden, Escapes, Drops;
        internal long Late; // spent on questions the deck did not answer in time
        internal long? Heard; // the microphone came on and stayed on
        // When this press launched the app, put its idle bar away, and opened the app from the taskbar.
        internal long? Launched;
        internal readonly List<long> Away = [], Opened = [];
        internal bool Acted => Launched != null || Away.Count + Opened.Count > 0;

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
    internal async Task<string> Press(SkydiveWindow displayed, Func<bool> current, Func<string> launch,
        Action<SkydiveWindow> confirmed, bool mayStart = true)
    {
        long began = Now(), next = Interlocked.Read(ref nextPress);
        if (began < next || Interlocked.CompareExchange(ref nextPress, long.MaxValue, next) != next) return Busy;
        var press = new Attempt(current, Now);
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
            if (displayed.State != SkydiveState.Closed && displayed.ProcessId == ignoring) ignoring = 0;
            return result = displayed.Working ? await Stop(displayed, press, confirmed)
                : await Start(displayed, press, launch, confirmed);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or
            Win32Exception or InvalidOperationException or TimeoutException or OperationCanceledException)
        { return result = "! Skydive 연결을 확인할 수 없어요. 공식 앱 상태를 확인해 주세요."; }
        finally
        {
            press.End();
            // Also cover the second release of a double click after a fast result.
            Interlocked.Exchange(ref nextPress, Now() + 500);
            string After(List<long> times) => string.Join(',', times.Select(time => time - began));
            Report?.Invoke($"{(displayed.Working ? "stop" : "start")} from={GeuttunSkydiveCommand.Reading(shown)} " +
                $"{Outcome(result)} total={Now() - began} launch={press.Launched - began} away={After(press.Away)} open={After(press.Opened)} " +
                $"heard={press.Heard - began} drop={press.Drops} " +
                $"unread={press.Unread} busy={press.Busy} late={press.Late} left={press.Left} hidden={press.Hidden} esc={press.Escapes}");
        }
    }

    private static string Outcome(string result) => result switch
    {
        AlreadyListening or AlreadyWorking or AlreadyStopped => "already",
        BarOnly => "bar-only",
        _ when result.StartsWith('✓') => "ok",
        CheckStart => "start-unconfirmed", StartTimeout => "start-timeout", CheckStop => "stop-unconfirmed",
        KeyChanged => "key-changed", Changed => "changed", Unavailable => "unreadable", NotOpened => "not-opened", DeckLate => "deck-late",
        MicHidden => "mic-hidden", MicIgnored => "mic-ignored", NeverListens => "never-listens", AppStuck => "app-stuck",
        MicStays => "mic-stays",
        _ => "error"
    };

    private async Task<string> Start(SkydiveWindow displayed, Attempt press, Func<string> launch, Action<SkydiveWindow> confirmed)
    {
        long began = Now(), steadySince = began, latest = press.Began + Limits.Total, deadline = began + Limits.Covered;
        void Extend(int milliseconds) => deadline = Now() + milliseconds;
        // The app does not have to pay for a deck that answers late.
        long Until() => Math.Min(deadline + Math.Min(press.Late, Limits.Covered), latest);
        long? unreadSince = null, workedAt = null, closedSince = null;
        // The microphone in one piece of work: when it came on, when it was gone again, and the last moment before it.
        long? heardSince = null, lostAt = null;
        long quietAt = began;
        int refused = 0;
        uint host = 0;
        nint taskbar = 0, input = 0;
        // shown: the bar or a session was visible since the last request. covered: it showed no idle microphone.
        bool shown = false, covered = false;
        // leaving: the bar was sent away to be opened again. opened: the app was asked to open and has to listen by itself.
        // byHand: the pointer has been on its input panel since then, so the user may have clicked the microphone.
        bool leaving = false, opened = false, byHand = false;
        // ignored: it got that request, and not even its taskbar entry has reacted. freeSince: it has not been busy since.
        bool ignored = false;
        long? freeSince = null;
        // before: the reading just before this one. known: the last state, which a missing reading does not change.
        SkydiveWindow before = default, known = default;
        // Asked only once there is something to decide, and once is enough: a press never moves on to another host.
        (bool? Value, bool Asked) version = default;
        bool? Silent(SkydiveWindow seen) => (version = version.Asked ? version : (Memory?.Silent(seen), true)).Value;
        while (true)
        {
            long looked = Now();
            var seen = await Look();
            // While the app opens or closes, its taskbar entry can pass for the bar for a moment.
            if (seen.Bar != 0 && seen.Bar == taskbar) (seen, ignored) = (default, false);
            long now = Now();
            var allowed = press.Ask();
            if (allowed == false) return KeyChanged;
            bool listening = seen.State == SkydiveState.Listening;
            if (listening) (heardSince, lostAt) = (heardSince ?? now, null);
            else if (seen.State != SkydiveState.Unknown)
            {
                if (heardSince != null) lostAt ??= now;
                if (!seen.Working)
                {
                    // It did not really get to listen, as if it had only shown its bar.
                    if (opened && lostAt - quietAt < Limits.Brief)
                    {
                        press.Drops++;
                        workedAt = null;
                    }
                    heardSince = lostAt = null;
                }
                if (heardSince == null) quietAt = now;
            }
            // Nothing more is sent once the app works, not even if that was visible for a single reading, nor after
            // it was opened. The only exception is the bar that does not listen, see below.
            bool spent = opened || workedAt != null;
            if (seen.State == SkydiveState.Unknown)
            {
                press.Unread++;
                unreadSince ??= now;
                before = default;
                if (now >= Until()) return spent ? CheckStart : covered ? MicHidden : press.Late > 0 ? DeckLate :
                    press.Acted ? CheckStart : Unavailable;
                if (!spent && !press.Acted && now - unreadSince >= Limits.Unreadable) return Unavailable;
                await Wait(60);
                continue;
            }
            unreadSince = null;
            // The face can be stale, but a press never moves on to another host.
            if ((seen.ProcessId != 0 && host != 0 && seen.ProcessId != host) ||
                (seen.Taskbar != 0 && taskbar != 0 && seen.Taskbar != taskbar))
                return spent || press.Acted ? CheckStart : Changed;
            if (seen.ProcessId != 0) host = seen.ProcessId;
            if (seen.Taskbar != 0) taskbar = seen.Taskbar;
            if (!spent && !press.Acted && !seen.Working)
            {
                // Closing the bar by hand, or another one in its place, takes the start back. It is no request to
                // open the app again.
                if (input != 0 && (seen.State != SkydiveState.Open || seen.Bar != input)) return Changed;
                if (seen.State == SkydiveState.Open) input = seen.Bar;
            }
            if (opened && !byHand && !listening && seen.Bar != 0) byHand = await Ask(Pointed, seen, unclear: true);
            // Two readings in a row, so a window that flashes by is not reported as a session. Once this press has
            // acted, only the microphone confirms the start. The app opens its windows before it listens.
            if (before.Working && before.ProcessId == seen.ProcessId &&
                (press.Acted ? listening && now - heardSince >= Limits.Heard : seen.Working))
            {
                press.Heard = heardSince;
                if (opened && listening && !byHand) Memory?.Learn(seen, silent: false);
                confirmed(seen);
                return press.Acted ? Started : listening ? AlreadyListening : AlreadyWorking;
            }
            if (listening || seen.Working && !press.Acted)
            {
                if (workedAt == null) Extend(Limits.Confirm);
                workedAt = now;
                spent = shown = true;
            }

            bool steady = seen == before;
            if (seen != known) steadySince = now;
            before = known = seen;
            if (seen.State != SkydiveState.Closed)
            {
                closedSince = null;
                ignored = false;
                if (host == ignoring) ignoring = 0;
                if (!shown && !leaving)
                {
                    shown = true;
                    if (opened) Extend(Limits.Confirm);
                    else deadline = Math.Max(deadline, now + Limits.Covered);
                }
            }
            // It was there and has gone again without our help.
            else if (shown && now - (closedSince ??= now) >= 1500) return opened ? CheckStart : Changed;
            if (now >= Until()) return await Unfinished(seen);
            // An app that is only slow gets all the time there is. But this one still has the microphone of a session that
            // is over, or it has ignored a request before. A bar that was sent away and is still there has its own windows.
            bool stays = leaving && seen.State == SkydiveState.Open && looked - press.Away[^1] >= Limits.Obeys;
            if (stays || ignored && looked - press.Opened[^1] >= Limits.Ignored)
            {
                bool suspect = host == ignoring || await Ask(MicLeft, seen, unclear: false);
                if (!suspect || !await (stays ? Ask(Answers, seen, unclear: false) : Idles(seen))) freeSince = null;
                else if (looked - (freeSince ??= Now()) >= Limits.Free)
                {
                    ignoring = host;
                    return AppStuck;
                }
            }
            bool deaf = opened && workedAt == null && seen.State == SkydiveState.Open && now - steadySince >= Limits.Deaf;
            // A second round was in vain before. It would only keep the user waiting.
            if (deaf && Silent(seen) != null && await Ask(MicIdle, seen, unclear: false)) return Up(seen, silent: true);
            // It came up and does not listen. One more round, if there is time for it.
            deaf = deaf && Silent(seen) == null && press.Opened.Count == 1 && latest - now >= Limits.Rested + 4000;
            if (spent && !deaf)
            {
                // Only the app can confirm a start. Here it was working for a moment without our help and is idle again.
                if (!press.Acted && now - workedAt >= 1500) return Changed;
                await Wait(60);
                continue;
            }

            if (steady && allowed == true)
            {
                if (seen.State == SkydiveState.Closed && (press.Launched == null || leaving))
                {
                    bool resident = seen is { ProcessId: not 0, Taskbar: not 0 };
                    // The app has only just put its bar away. Give it time to be ready again.
                    if (now < rested || leaving && now - steadySince < Limits.Rested) { }
                    // Usually the rest of a session that has just ended. But a running one that cannot be seen for a
                    // moment looks the same, and the request would stop it. The time tells them apart.
                    else if (!leaving && now - steadySince < Limits.Ended && await Ask(SessionLeft, seen, unclear: true)) press.Left++;
                    // Launched again, an app that ended with its bar would only be back where this press began.
                    else if (resident || !leaving)
                    {
                        // Requested, or it may still take effect. Neither is sent a second time.
                        var delivered = await Send(() => resident ? activate(seen) : launch().StartsWith('✓'));
                        if (delivered != false)
                        {
                            if (resident) press.Opened.Add(Now());
                            else press.Launched = Now();
                            opened = resident;
                            ignored = resident && delivered == true;
                            freeSince = null;
                            leaving = shown = false;
                            Extend(Limits.Open);
                        }
                        else if (++refused == 3) return NotOpened;
                        before = default;
                    }
                }
                // An app that has just come up may still start to listen by itself, and the same command would stop it.
                else if (seen is { State: SkydiveState.Open, Taskbar: not 0 } && !leaving && (deaf || now - steadySince >=
                    (press.Launched != null || displayed.State != SkydiveState.Open ? Limits.Settled : 240)))
                {
                    // What is being typed, said or asked there belongs to the user. Only an empty bar may go.
                    covered = !await Ask(MicIdle, seen, unclear: false);
                    if (covered) press.Hidden++;
                    // This version would only come up the same way again. But if its microphone is still on, the app may be
                    // stuck, and only a request shows that.
                    else if (Silent(seen) == true && !await Ask(MicLeft, seen, unclear: false))
                        return press.Acted ? Up(seen, silent: true) : NeverListens;
                    else if (press.Ask() == true)
                    {
                        if (await Send(() => activate(seen)) != false)
                        {
                            press.Away.Add(Now());
                            leaving = true;
                            opened = shown = false;
                            Extend(Limits.Away);
                        }
                        else if (++refused == 3) return MicIgnored;
                        before = default;
                    }
                }
            }
            await Wait(steady ? 60 : 25);
        }

        // The time is up. Say what the user can do about it.
        async Task<string> Unfinished(SkydiveWindow seen)
        {
            if (workedAt != null) return CheckStart;
            if (seen.State == SkydiveState.Closed && press.Acted)
            {
                if (ignored && await Idles(seen)) ignoring = host;
                return NotOpened;
            }
            if (press.Opened.Count == 0 && !covered && press.Late > 0) return DeckLate;
            if (seen.State == SkydiveState.Closed) return StartTimeout;
            if (seen.Working) return CheckStart; // its windows are there, and it may still begin to listen
            if (!await Ask(MicIdle, seen, unclear: false)) return press.Opened.Count > 0 ? CheckStart : MicHidden;
            if (leaving || !press.Acted) return MicIgnored;
            return Up(seen, silent: press.Opened.Count == 2 && Now() - steadySince >= Limits.Deaf);
        }

        // The bar is up with an idle microphone. silent: it had its chance to listen by itself.
        string Up(SkydiveWindow seen, bool silent)
        {
            if (silent) Memory?.Learn(seen, silent: true);
            confirmed(seen);
            return BarOnly;
        }

        // It is not busy, and nothing of it is on the screen, not even a window that is unknown here.
        async Task<bool> Idles(SkydiveWindow seen) =>
            !await Ask(SessionLeft, seen, unclear: true) && await Ask(Answers, seen, unclear: false);
    }

    private async Task<string> Stop(SkydiveWindow displayed, Attempt press, Action<SkydiveWindow> confirmed)
    {
        long deadline = Now() + Limits.Stop;
        long? unreadSince = null, askedAt = null, idleSince = null;
        long lastIdle = 0;
        int idleReads = 0, refused = 0;
        bool ended = false; // it has, but its microphone was still on
        SkydiveWindow before = default;
        while (true)
        {
            var seen = await Look();
            // Here as well: the taskbar entry that passes for the bar.
            if (seen.Bar != 0 && seen.Bar == displayed.Taskbar) seen = default;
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
            if (now >= deadline && idleSince == null) return CheckStop;
            // What works after the end can be a new session of the user. Nothing more is sent.
            if (ended && seen.Working) return CheckStop;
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
                    // The app was seen to get stuck here: its bar looks idle, and the microphone stays on. Nobody may be
                    // told that this has ended well.
                    bool left = await Ask(MicLeft, seen, unclear: false);
                    if (left && now - idleSince < Limits.Stays && now < deadline)
                    {
                        ended = true;
                        before = seen;
                        await Wait(60);
                        continue;
                    }
                    rested = idleSince.Value + Limits.Rested;
                    confirmed(seen with { MicLeft = left });
                    if (left) return MicStays;
                    // It may have ended by itself under the finger. Never answer that with a new start.
                    return askedAt == null ? AlreadyStopped
                        : seen.State == SkydiveState.Open ? "✓ 작업을 종료했어요. Skydive는 입력 대기 중이에요."
                        : "✓ Skydive 작업을 종료했어요.";
                }
            }
            // Nothing of a session is on the screen, only the microphone is on. It is over, or back in a moment.
            else if (!seen.Visible) { }
            else if (before.Working && askedAt == null)
            {
                // Stopping is safe and was asked for on a verified face: a busy deck does not hold it back.
                if (press.Ask() == false) return KeyChanged;
                var delivered = await Send(() => activate(seen));
                if (delivered != false || ++refused == 3)
                {
                    // The taskbar command is a toggle, so it is never repeated. If it was refused there is
                    // nothing to wait for either.
                    askedAt = delivered == false ? Now() - Limits.Obeys : Now();
                }
                seen = default;
            }
            else if (before.Working && press.Escapes < 2 && now - askedAt >= Limits.Obeys &&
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

    // The face had no reading yet, for example right after the deck was opened. Again, a late deck does not count.
    private async Task<SkydiveWindow> Settle(Attempt press)
    {
        long began = Now();
        SkydiveWindow before = default;
        while (true)
        {
            var seen = await Look();
            if (seen.State == SkydiveState.Unknown) press.Unread++;
            else if (seen == before) return seen;
            if (press.Ask() == false || Now() - began - Math.Min(press.Late, Limits.Covered) >= 1200) return default;
            before = seen;
            await Wait(40);
        }
    }

    // null: it may still take effect. A request that has not even begun in time is withdrawn, so that nothing
    // opens the microphone long after the press.
    private static async Task<bool?> Send(Func<bool?> request)
    {
        int taken = 0;
        var sent = Task.Run(() => Interlocked.Exchange(ref taken, 1) == 0 ? request() : false);
        try { return await sent.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (TimeoutException) { return Interlocked.Exchange(ref taken, 1) == 0 ? false : null; }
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
