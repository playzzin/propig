using System.IO;

namespace ProPig.Habits;

// What the voice companion and the helper it has started say to each other, on the standard streams of that helper only.
// The official app listens by itself once it is open, so a request to open it is what shares the screen and the voice.
// The helper asks "mic?" before every such request, and only a prompt "yes" lets it go on. "no", a late answer, any
// other word or a closed stream ends the call for good. "probe" has words of its own, so a check of the connection can
// never be taken for a call. Both programs contain this file. They have to be installed together.
internal sealed class GeuttunVoiceCall(Func<string?> receive, Action<string> send, Func<bool> ready, Func<long> clock,
    int patience = GeuttunVoiceCall.Patience, int prompt = GeuttunVoiceCall.Prompt)
{
    internal const string Call = "call", Probe = "probe";
    private const string Question = "mic?", Yes = "yes", No = "no", Check = "probe?", Present = "present";
    // Milliseconds. Patience: longer than the longest press and the looks before it, so the press itself says why nothing
    // started. Prompt: the answer and the request after it have to fit into the two seconds that a press gives to one request.
    internal const int Patience = 20_500, Prompt = 1200;

    private readonly long deadline = clock() + patience;
    // Always one line ahead. Whatever arrives without a question, also the end of the stream, takes the call back.
    private volatile Task<string?> next = Next(receive);
    private volatile string? over;

    internal int Asked { get; private set; }
    // Why the call does not stand any more.
    internal string? Over => over;

    internal bool Stands()
    {
        over ??= next.IsCompleted ? "taken-back" : clock() >= deadline ? "expired" : !ready() ? "standby" : null;
        return over == null;
    }

    internal bool Confirm() => Ask(Question, Yes);
    internal bool Reachable() => Ask(Check, Present);

    private bool Ask(string question, string expected)
    {
        if (!Stands()) return false;
        Asked++;
        var reply = next;
        send(question);
        if (!reply.Wait(prompt)) over = "no-answer";
        else if (reply.Result != expected) over = "refused";
        else next = Next(receive);
        return Stands();
    }

    private static Task<string?> Next(Func<string?> receive) => Task.Run(() =>
    {
        try { return receive(); }
        catch (IOException) { return null; }
    });

    // The end of the companion. current: the call still stands. That is asked all the time and not only with a question,
    // so a call is taken back at once. The stream stays open until the helper has ended.
    // allowed: comes right before each yes. Nothing of this call can be open before the first one. Whoever forgets to
    // pass it on would leave a call that was taken back without its stop, so it has no default.
    internal static async Task Answer(TextReader questions, TextWriter answers, Func<bool> current, bool probe, Action? allowed,
        int patience = Patience + 1500)
    {
        long deadline = Environment.TickCount64 + patience;
        bool Stands() => Environment.TickCount64 < deadline && current();
        async Task Say(string word)
        {
            try { await answers.WriteLineAsync(word); }
            catch (IOException) { } // the helper has just ended, and its exit code says how
        }
        while (true)
        {
            var question = questions.ReadLineAsync();
            while (await Task.WhenAny(question, Task.Delay(180)) != question)
            {
                if (Stands()) continue;
                await Say(No);
                return;
            }
            if (await question is not { } asked) return;
            if (asked != (probe ? Check : Question) || !Stands())
            {
                await Say(No);
                return;
            }
            allowed?.Invoke();
            await Say(probe ? Present : Yes);
        }
    }
}
