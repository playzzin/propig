namespace ProPig.Habits;

// A start that was asked for by voice. It is a press of the key in GeuttunDeckSkydive.Press.cs and sends the same few
// requests, because Windows drops a click on the microphone of the official app. Nobody looks at a face here, so it only
// ever means start: whatever already works is left alone.
// stands: the voice companion has not taken the call back. confirm: asks it once more, before a request that opens the app.
internal sealed class GeuttunSkydiveVoice(Func<bool> stands, Func<bool> confirm)
{
    private volatile bool opening; // the app was asked to open, and only the app can tell what comes of it
    private volatile bool withheld; // the press wanted to go on, and the call did not stand any more

    // The requests of the key, as far as the call allows them.
    internal Func<SkydiveWindow, bool?> Guard(Func<SkydiveWindow, bool?> activate) => seen =>
    {
        bool opens = seen.State == SkydiveState.Closed;
        if (withheld = !(opens ? confirm() : stands())) return false;
        var sent = activate(seen);
        if (sent != false) opening = opens;
        return sent;
    };

    // seen: the last reading. The result is the exit code of the helper, and the companion has a sentence for each.
    internal async Task<int> Start(SkydiveWindow seen, GeuttunDeckSkydive key, Func<string> launch)
    {
        var face = seen.State == SkydiveState.Open ? seen : new SkydiveWindow(SkydiveState.Closed);
        // An app that is opening cannot be called back. If the call is, the press sends nothing more but goes on until the
        // app listens or stays idle. A stop that was asked for meanwhile would otherwise come before the session.
        var result = await key.Press(face, () => opening || stands(), () =>
        {
            if (withheld = !confirm()) return GeuttunDeckSkydive.CheckStart;
            var sent = launch();
            opening = sent.StartsWith('✓');
            return sent;
        }, _ => { });
        return result switch
        {
            GeuttunDeckSkydive.Started => 0,
            GeuttunDeckSkydive.AlreadyListening => 11,
            GeuttunDeckSkydive.AlreadyWorking => 12,
            // Nothing listens, and nothing will. Any other result is what became of the last request, also of a call that
            // was taken back after it.
            GeuttunDeckSkydive.KeyChanged => 16,
            _ when withheld => 16,
            GeuttunDeckSkydive.NotOpened or GeuttunDeckSkydive.StartTimeout => 15,
            GeuttunDeckSkydive.MicHidden => 17,
            GeuttunDeckSkydive.CheckStart => 18,
            GeuttunDeckSkydive.Changed => 19,
            GeuttunDeckSkydive.BarOnly or GeuttunDeckSkydive.MicIgnored => 23,
            GeuttunDeckSkydive.AppStuck => 24,
            _ => 4
        };
    }
}
