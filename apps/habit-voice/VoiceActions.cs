using System.Diagnostics;

// Accessed from the UI context only. A stop supersedes a start, never the reverse.
internal sealed class VoiceActions(Func<int, Task<int>> send, Action showDesk, Action<string> feedback,
    Action? readyCue = null)
{
    int current;
    long last;
    int lastCode;
    bool stopPending;

    internal bool CanContinue => current == 1 && !stopPending;

    public async Task Submit(int code)
    {
        bool direct = code == Command.Call;
        if (direct) code = 1;
        if (code is not (1 or 2)) return;
        if (current != 0)
        {
            if (code == 2 && current == 1)
            {
                stopPending = true;
                feedback("진행 중인 호출을 취소하고 있어요.");
            }
            return;
        }
        if (lastCode == code && Environment.TickCount64 - last < 1600) return;
        try
        {
            do
            {
                current = code;
                stopPending = false;
                feedback(code == 1 ? "Skydive 시작 확인 중" : "Skydive 중지 확인 중");
                int result;
                try { result = await send(direct && code == 1 ? Command.Call : code); }
                catch (Exception) { result = 4; }
                lastCode = code;
                last = Environment.TickCount64;
                if (stopPending) { code = 2; continue; }
                feedback(result switch
                {
                    0 when code == 1 => "듣고 있어요. 원하는 작업을 말하세요.",
                    11 => "이미 듣고 있어요. 바로 말하세요.",
                    0 => "Skydive 음성 작업이 멈췄어요.",
                    3 => "다른 명령을 처리 중이에요. 잠시 후 다시 말씀하세요.",
                    12 => "이미 진행 중인 Skydive 작업이 있어요.",
                    15 => "입력창을 열지 못했어요. Skydive 상태를 확인하세요.",
                    16 => "시작이 취소됐어요. 마이크와 대기 상태를 확인하세요.",
                    17 => "마이크 버튼을 찾지 못했어요. 입력창을 확인하세요.",
                    18 => "버튼을 눌렀지만 듣기를 확인하지 못했어요.",
                    19 => "입력창이나 대기 상태가 바뀌어 중단했어요.",
                    20 => "마우스를 사용 중이거나 이동할 수 없어 화면 작업을 멈췄어요.",
                    21 => "Windows가 클릭을 전달하지 못했어요. Skydive 마이크를 확인하세요.",
                    22 => "클릭 종료를 확인하지 못했어요. Skydive 상태를 확인하세요.",
                    2 when code == 2 => "중지 미확인 · Skydive 상단의 정지를 확인하세요.",
                    2 => "시작 미확인 · Skydive의 마이크를 확인하세요.",
                    _ => "연결 실패 · Windows 잠금과 그뚠뎃 연결을 확인하세요."
                });
                if (direct && code == 1 && result == 0) readyCue?.Invoke();
                if (!direct && code == 1 && result == 0)
                {
                    try { showDesk(); }
                    catch (Exception) { feedback("Skydive 듣는 중 · 제논엣지 창을 열 수 없어요."); }
                }
                break;
            } while (stopPending);
        }
        finally { current = 0; }
    }

    public static Task<int> Send(string root, int code, Func<bool> current) =>
        Exchange(root, code, current, false);

    internal static Task<int> Probe(string root) => Exchange(root, 0, () => true, true);

    private static async Task<int> Exchange(string root, int code, Func<bool> current, bool probe)
    {
        var exe = Path.GetFullPath(Path.Combine(root, "..", "VoiceBridge", "ProPig.Habits.exe"));
        bool direct = probe || code == Command.Call;
        if (direct && !current()) return 4;
        long deadline = Environment.TickCount64 + 14800;
        string verb = probe ? "--skydive-probe" : code switch
        {
            Command.Call => "--skydive-voice",
            1 => "--skydive-start", 2 => "--skydive-stop", _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
        using var p = Process.Start(new ProcessStartInfo(exe, verb) { UseShellExecute = false,
            RedirectStandardInput = direct, RedirectStandardOutput = direct, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe)! }) ?? throw new IOException();
        if (direct)
        {
            // One short-lived request on this child process's pipes. No network,
            // no audio, no user text. Closing the panel revokes an outstanding call.
            using var writer = p.StandardInput;
            writer.AutoFlush = true;
            await writer.WriteLineAsync(probe ? "probe" : "call");
            await AnswerGesture(p.StandardOutput.ReadLineAsync(), writer, current, deadline, probe);
        }
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(code == 2 ? 17 : 10));
        return p.ExitCode;
    }

    internal static async Task AnswerGesture(Task<string?> question, TextWriter writer,
        Func<bool> current, long deadline, bool probe = false)
    {
        while (!question.IsCompleted)
        {
            await Task.WhenAny(question, Task.Delay(180));
            if (question.IsCompleted) break;
            if (Environment.TickCount64 < deadline && current()) continue;
            await writer.WriteLineAsync("no");
            return;
        }
        if (await question == (probe ? "probe?" : "mic?"))
            await writer.WriteLineAsync(Environment.TickCount64 < deadline && current() ?
                (probe ? "present" : "yes") : "no");
    }

    public static void ShowDesk()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XeneonPage56", "Dashboard", "Run", "XeneonDashboard.exe");
        if (File.Exists(path))
        {
            using var hub = Process.Start(new ProcessStartInfo(path, "--roomdesk") { UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(path)! });
        }
    }
}
