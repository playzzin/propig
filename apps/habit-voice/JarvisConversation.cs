using System.Runtime.InteropServices;

// All transitions run on the panel's UI thread, apart from adding input frames.
internal sealed class JarvisConversation(Control panel, string root, Func<bool> available,
    Action<string?, string> show) : IDisposable
{
    readonly JarvisWorker worker = new(root);
    readonly object sync = new();
    JarvisTurn? turn;
    dynamic? speaker;
    int generation;
    int rounds;
    long echoUntil;
    bool disposed;
    public bool Active { get; private set; }
    public bool Speaking => Environment.TickCount64 < echoUntil;

    public async void Warm()
    {
        if (disposed) return;
        try { await worker.Request(); }
        catch (Exception) { if (!disposed && !Active) show(null, "로컬 대화 연결을 확인하세요."); }
    }

    bool Valid(int id) => !disposed && Active && id == generation && available();

    // Only final recognition of an explicit local call can open a listening turn.
    public async void Wake()
    {
        if (!available() || disposed || Speaking) return;
        Stop();
        Active = true;
        int id = generation;
        rounds = 0;
        show("자비스 · 로컬 대화", "네, 말씀하세요.");
        await Speak("네.", id);
        if (Valid(id)) Listen();
    }

    void Listen()
    {
        lock (sync) turn = new JarvisTurn();
        show("자비스 · 듣는 중", "말씀하세요. 8초 동안 말이 없으면 대기로 돌아가요.");
    }

    public void Add(byte[] pcm, int size)
    {
        byte[]? question;
        int id;
        lock (sync)
        {
            if (turn == null) return;
            question = turn.Add(pcm.AsSpan(0, size));
            if (!turn.Finished) return;
            turn = null;
            id = generation;
        }
        try { panel.BeginInvoke(() => Answer(question, id)); }
        catch (InvalidOperationException) { if (question != null) Array.Clear(question); }
    }

    async void Answer(byte[]? question, int id)
    {
        try
        {
            if (!Valid(id)) return;
            if (question == null) { Stop(); return; }
            show("자비스 · 생각 중", "이 PC에서 질문을 처리하고 있어요.");
            var data = new { pcm = Convert.ToBase64String(question), reset = rounds == 0 };
            Array.Clear(question);
            var reply = await worker.Request(data);
            if (!Valid(id)) return;
            if (reply.State != "ok" || string.IsNullOrWhiteSpace(reply.Answer))
            {
                Stop(reply.State == "unclear" ? "말을 구분하기 어려워요. ‘자비스’로 다시 불러 주세요." :
                    "답을 완성하지 못했어요. 짧게 다시 질문해 주세요.");
                return;
            }
            rounds++;
            show("자비스 · 답변 중", reply.Answer);
            await Speak(ForPlayback(reply.Answer), id);
            if (!Valid(id)) return;
            if (rounds < 4) Listen();
            else Stop();
        }
        catch (Exception)
        {
            if (!disposed && generation == id) Stop("OpenJarvis 연결을 확인하세요.");
        }
        finally { if (question != null) Array.Clear(question); }
    }

    // Do not read wake or handoff commands into the same room as the microphone.
    internal static string ForPlayback(string value)
    {
        string compact = new(value.Where(char.IsLetterOrDigit).ToArray());
        return compact.Contains("스카이", StringComparison.Ordinal) ||
               compact.Contains("skydive", StringComparison.OrdinalIgnoreCase) ||
               compact.Contains("자비스", StringComparison.Ordinal) ||
               compact.Contains("jarvis", StringComparison.OrdinalIgnoreCase)
            ? "호출 명령이 포함된 답변은 대기 창에서 확인해 주세요."
            : value;
    }

    internal static dynamic KoreanVoice()
    {
        var type = Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new InvalidOperationException();
        dynamic s = Activator.CreateInstance(type)!;
        dynamic voices = s.GetVoices("Language=412");
        if (voices.Count < 1) throw new InvalidOperationException();
        s.Voice = voices.Item(0);
        return s;
    }

    async Task Speak(string value, int id)
    {
        try
        {
            if (speaker == null)
            {
                speaker = KoreanVoice();
            }
            // Speak plain text only. Model output never becomes an action or SSML.
            echoUntil = long.MaxValue;
            speaker!.Speak(value, 1 | 2 | 16);
            long end = Environment.TickCount64 + 25000;
            while (Valid(id) && Environment.TickCount64 < end && !speaker.WaitUntilDone(0))
                await Task.Delay(50);
            if (generation != id || disposed) return;
            if (Environment.TickCount64 >= end) speaker.Speak("", 3);
            echoUntil = Environment.TickCount64 + 900;
            await Task.Delay(200);
        }
        catch (Exception)
        {
            echoUntil = 0;
            if (Valid(id)) Stop("한국어 음성 출력이 없어요. Windows 한국어 음성을 확인하세요.");
        }
    }

    public void Stop(string message = "“자비스”라고 부르면 다시 대화해요.")
    {
        lock (sync)
        {
            generation++;
            turn?.Dispose();
            turn = null;
        }
        if (!Active) return;
        Active = false;
        if (!disposed) worker.Forget();
        if (speaker != null && Speaking)
        {
            try { speaker!.Speak("", 3); }
            catch (COMException) { }
            echoUntil = Environment.TickCount64 + 650;
        }
        if (!disposed) show(null, message);
    }

    public void Dispose()
    {
        disposed = true;
        Stop();
        worker.Dispose();
        if (speaker != null && Marshal.IsComObject(speaker)) Marshal.ReleaseComObject(speaker);
        speaker = null;
    }
}
