using System.Drawing;

namespace ProPig.Habits;

// What the official app draws on its bar: neither, its input panel, or that panel with the text field.
internal enum SkydiveView { None, Panel, Field }

// The window of a task used to be there only while Skydive worked. Since the official app 26.1218.6710.0 it also
// stays open under an idle bar that shows a text field. Read as work, such a bar turned every press of the key into
// a stop: the bar closed, and nothing listened.
// The input panel tells them apart. The app draws it while it waits for input, and during a session it draws a small
// figure in its place. The frame around the screen says nothing, because it stays for almost 20 seconds after a session.
internal sealed class SkydiveRest(Func<SkydiveWindow, SkydiveView> look, Func<long> clock)
{
    // Milliseconds. Moved: the bar follows the pointer to another screen and needs about a second to be complete
    // there. Alone: a new panel without its text field. The app is about to listen, which took it up to 8 seconds,
    // or its text field does not look like the one that is known here.
    internal const int Moved = 2000, Alone = 10_000;
    private enum Phase { Opening, Idle, Session }
    private readonly object gate = new();
    private Phase phase;
    private uint host;
    private SkydiveView? shows;
    private long since; // it has shown this

    internal SkydiveWindow Read(SkydiveWindow seen)
    {
        if (seen.State == SkydiveState.Unknown) return seen;
        var view = seen is { State: SkydiveState.Task, Bar: not 0 } ? look(seen) : SkydiveView.None;
        lock (gate)
        {
            long now = clock();
            if (!seen.Working || seen.ProcessId != host) (host, phase, shows) = (seen.ProcessId, Phase.Opening, null);
            if (seen.State == SkydiveState.Listening) (phase, shows) = (Phase.Session, null);
            if (seen.State != SkydiveState.Task) return seen;
            if (view != shows) (shows, since) = (view, now);
            phase = view switch
            {
                SkydiveView.Field => Phase.Idle,
                SkydiveView.Panel => phase != Phase.Opening || now - since >= Alone ? Phase.Idle : phase,
                _ => now - since >= Moved ? Phase.Session : phase
            };
            // Exactly what the same bar reads as without its text field, so the window of the task may come and go.
            return phase == Phase.Idle && seen.Bar != 0 ? seen with { State = SkydiveState.Open, Handle = seen.Bar } : seen;
        }
    }
}

internal partial class WindowsLaunchMonitor
{
    private static readonly SkydiveRest Rest = new(SkydiveLook, () => Environment.TickCount64);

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
}
