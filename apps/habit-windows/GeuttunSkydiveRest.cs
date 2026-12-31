using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ProPig.Habits;

// What the official app draws on its bar: neither, its input panel, or that panel with the text field.
internal enum SkydiveView { None, Panel, Field }

// The window of a task and an open microphone used to be there only while Skydive worked. Since the official app
// 26.1218.6710.0 an idle bar can have both: the window stays open under a bar that shows its text field, and the
// microphone stays on if the app got stuck while it stopped. Read as work, such a bar turned every press of the key
// into a stop: the bar closed, and nothing listened.
// So what the app draws decides. While it waits for input, its panel shows the idle microphone. During a session it
// draws a small figure in place of the panel or, with the text field switched on, something else in place of the
// microphone. The frame around the screen says nothing, because it stays for almost 20 seconds after a session.
internal sealed class SkydiveRest(Func<SkydiveWindow, SkydiveView> look, Func<SkydiveWindow, bool?> icon, Func<long> clock)
{
    // Milliseconds. Moved: the bar follows the pointer to another screen and needs about a second to be complete
    // there. Alone: a new panel without its text field. The app is about to listen, which took it up to 8 seconds,
    // or its text field does not look like the one that is known here. Quiet: idle for so long with its microphone
    // on, the app keeps it on. Ended: the same after the bar has gone. Until then it can be a session that is not
    // visible for a moment. Stays: normally the microphone goes off with the session. After so long it is worth a word.
    internal const int Moved = 2000, Alone = 10_000, Quiet = 500, Ended = 1000, Stays = 3000;
    private enum Phase { Opening, Idle, Session }
    private enum Sign { None, Idle, Closed, Work }
    private readonly object gate = new();
    private uint host;
    private Phase phase;
    private (SkydiveView, bool?)? shows;
    private long since; // it has shown this
    private bool kept; // the microphone is on without a session
    private long? left; // since when it is on without one
    private Sign sign; // what the app looked like with its microphone on
    private long turned; // since when

    // windows: the state without the microphone. capture: whether that is on, null if Windows cannot tell.
    internal SkydiveWindow Read(SkydiveWindow windows, bool? capture)
    {
        var seen = windows.ProcessId == 0 ? windows : windows.WithCapture(capture);
        if (seen.State == SkydiveState.Unknown) return seen;
        var view = seen is { Working: true, Bar: not 0 } ? look(windows) : SkydiveView.None;
        // true: the idle microphone. false: something else in its place. null: another program lies over it.
        bool? idle = view switch { SkydiveView.Field => true, SkydiveView.Panel => icon(windows), _ => false };
        lock (gate)
        {
            long now = clock();
            bool first = seen.ProcessId != host;
            if (first) (host, phase, shows, kept, sign, left) = (seen.ProcessId, Phase.Opening, null, false, Sign.None, null);
            if (seen.State != SkydiveState.Listening) (kept, sign, left) = (false, Sign.None, null);
            else if (Kept(windows, idle, first, now))
            {
                seen = windows with { MicLeft = now - (left ??= now) >= Stays };
                // An app that is about to listen turns its microphone on together with another picture in that place. So
                // whoever finds it like this, for example a helper that has just been started, need not wait for more.
                if (first && idle == true) phase = Phase.Idle;
            }
            else
            {
                (phase, shows, left) = (Phase.Session, null, null);
                return seen;
            }
            if (!seen.Working) (phase, shows) = (Phase.Opening, null);
            if (seen.State != SkydiveState.Task) return seen;
            if ((view, idle) != shows) (shows, since) = ((view, idle), now);
            long lasts = now - since;
            phase = view switch
            {
                SkydiveView.Field => Phase.Idle,
                // A session is over as soon as the idle microphone is back.
                SkydiveView.Panel when idle == true && phase == Phase.Session || idle != false && lasts >= Alone => Phase.Idle,
                SkydiveView.Panel when idle != false => phase,
                _ => lasts >= Moved ? Phase.Session : phase
            };
            // Exactly what the same bar reads as without its text field, so the window of the task may come and go.
            return phase == Phase.Idle && seen.Bar != 0 ? seen with { State = SkydiveState.Open, Handle = seen.Bar } : seen;
        }
    }

    // The microphone is on. Is that all there is, or does a session need it? An app that has looked idle, or was closed,
    // with its microphone on needs some time to look busy: its bar is not complete while it opens or moves.
    private bool Kept(SkydiveWindow windows, bool? idle, bool first, long now)
    {
        var shown = windows.State == SkydiveState.Closed ? Sign.Closed : idle == true ? Sign.Idle : Sign.Work;
        bool rested = sign == Sign.Idle;
        if (idle == null)
        {
            turned = now;
            return kept || rested;
        }
        if (shown != sign) (sign, turned) = (shown, now);
        kept = shown switch
        {
            Sign.Idle => kept || first || now - turned >= Quiet,
            Sign.Closed => kept || rested || now - turned >= Ended,
            _ => kept && now - turned < Moved
        };
        return kept || shown == Sign.Idle;
    }
}

internal partial class WindowsLaunchMonitor
{
    private static readonly SkydiveRest Rest = new(SkydiveLook, SkydiveIcon, () => Environment.TickCount64);

    private static SkydiveView SkydiveLook(SkydiveWindow w)
    {
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            return GetWindowRect(w.Bar, out var bar) && Overlays(w) is { } overlays
                ? SkydiveLook(overlays, bar.Area, GetDpiForWindow(w.Bar) / 96d) : SkydiveView.None;
        }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
    }

    // The text field lies on the panel and is wider. Only the frame around the screen is higher than the bar.
    internal static SkydiveView SkydiveLook(IReadOnlyList<Rectangle> overlays, Rectangle bar, double scale) =>
        InputPanel(overlays, bar, scale) is not { } panel ? SkydiveView.None
            : overlays.Any(area => area.Width > panel.Width && area.Height <= bar.Height && area.IntersectsWith(panel))
                ? SkydiveView.Field : SkydiveView.Panel;

    // Only the few pixels of the icon are looked at, and nothing of them is kept.
    private static bool? SkydiveIcon(SkydiveWindow w)
    {
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            w = w with { State = SkydiveState.Open, Handle = w.Bar };
            if (IdleSite(w) is { } site) return IdleMicShape(SampleMic(site));
            if (MicPoint(w) is not { } spot) return null;
            // What the app itself puts there belongs to a session. A window of another program says nothing.
            int r = (int)Math.Round(10 * GetDpiForWindow(w.Bar) / 96d);
            foreach (var (x, y) in new[] { (0, 0), (-r, -r), (-r, r), (r, -r), (r, r) })
            {
                GetWindowThreadProcessId(WindowFromPoint(new(spot.X + x, spot.Y + y)), out uint owner);
                if (owner != w.ProcessId) return null;
            }
            return false;
        }
        catch (Exception e) when (e is Win32Exception or ExternalException or ArgumentException) { return null; }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
    }
}
