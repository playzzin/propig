using System.Diagnostics;
using ProPig.Habits;

// Accessed from the UI context only. A stop supersedes a start, never the reverse.
// send: 1 is a start, 2 a stop. cue: true for a new start, false for whatever went wrong. The window is minimized most
// of the time, so nobody would read it there.
internal sealed class VoiceActions(Func<int, Task<int>> send, Action showDesk, Action<string> feedback,
    Action<bool>? cue = null)
{
    int current;
    long last;
    int lastCode;
    bool stopPending;
    long lateUntil; // the last start could not tell whether the app still comes up

    internal bool Starting => current == 1;
    internal bool Stopping => current == 2;
    internal bool CanContinue => Starting && !stopPending;

    public async Task Submit(int code)
    {
        if (code == Settings.NotAllowed && current == 0)
        {
            feedback("공유를 허용해야 말로 시작할 수 있어요. 대기를 끄고 위의 공유 항목을 켜 주세요.");
            cue?.Invoke(false);
        }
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
            // It is not kept for later. After a stop only a new word opens the microphone. No sound here: a low one would
            // say that the stop has failed.
            else if (code == 1 && !CanContinue) feedback("중지를 확인하고 있어요. 끝나면 다시 말씀하세요.");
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
                try { result = await send(code); }
                catch (Exception) { result = 4; }
                lastCode = code;
                last = Environment.TickCount64;
                if (code == 1) lateUntil = result is 4 or 15 or 18 or 23 ? last + 60_000 : 0;
                if (stopPending) { code = 2; continue; }
                bool unsure = result == 0 && last < lateUntil;
                feedback(result switch
                {
                    0 when code == 1 => "듣고 있어요. 원하는 작업을 말하세요.",
                    11 => "이미 듣고 있어요. 바로 말하세요.",
                    0 when unsure => "지금은 듣고 있지 않아요. 앱이 늦게 열리면 한 번 더 멈춰 주세요.",
                    0 => "Skydive 음성 작업이 멈췄어요.",
                    3 => "다른 명령을 처리 중이에요. 잠시 후 다시 말씀하세요.",
                    12 => "이미 진행 중인 Skydive 작업이 있어요.",
                    15 => "공식 앱이 제때 열리지 않았어요. 잠시 뒤 다시 말씀하세요.",
                    16 => "시작이 취소됐어요. 마이크와 대기 상태를 확인하세요.",
                    17 => "입력창에 쓰던 글이 있거나 창에 가려져 그대로 두었어요.",
                    18 => "듣기 시작을 확인하지 못했어요. Skydive 상태를 확인하세요.",
                    19 => "입력창이나 대기 상태가 바뀌어 중단했어요.",
                    23 => "입력창만 열렸어요. Skydive의 마이크를 눌러 주세요.",
                    24 => "공식 앱이 반응하지 않아요. 앱을 정상 종료한 뒤 다시 여세요.",
                    25 => "대화는 끝났지만 마이크가 켜져 있어요. 공식 앱을 종료한 뒤 다시 여세요.",
                    2 => "중지 미확인 · Skydive 상단의 정지를 확인하세요.",
                    _ => "연결 실패 · Windows 잠금과 그뚠뎃 연결을 확인하세요."
                });
                if (result == 0 && code == 1) cue?.Invoke(true);
                else if (unsure || result is not (0 or 11)) cue?.Invoke(false);
                if (!direct && code == 1 && result is 0 or 11)
                {
                    try { showDesk(); }
                    catch (Exception) { feedback("Skydive 듣는 중 · 제논엣지 창을 열 수 없어요."); }
                }
                break;
            } while (stopPending);
        }
        finally { current = 0; }
    }

    internal static Task<int> Probe(string root) => Send(root, 0, () => true);

    // A stop that is left behind. It waits for as long as a start can take.
    internal const int StopAfter = 4;

    // The helper also has a verb that opens the app without asking back. It belongs to the paired phone.
    internal static string Verb(int code) => code switch
    {
        0 => "--skydive-probe", 1 => "--skydive-voice", 2 => "--skydive-stop", StopAfter => "--skydive-stop-after",
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };

    // current: the call still stands. allowed: see GeuttunVoiceCall.Answer. A stop needs no permission and has neither.
    internal static async Task<int> Send(string root, int code, Func<bool>? current = null, Action? allowed = null)
    {
        var exe = Path.GetFullPath(Path.Combine(root, "..", "VoiceBridge", "ProPig.Habits.exe"));
        bool asks = current != null, probe = code == 0;
        if (current?.Invoke() == false) return 16;
        using var p = Process.Start(new ProcessStartInfo(exe, Verb(code)) { UseShellExecute = false,
            RedirectStandardInput = asks, RedirectStandardOutput = asks, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe)! }) ?? throw new IOException();
        if (current != null)
        {
            // One short-lived request on this child process's pipes. No network,
            // no audio, no user text. Closing the panel revokes an outstanding call.
            using var writer = p.StandardInput;
            writer.AutoFlush = true;
            await writer.WriteLineAsync(probe ? GeuttunVoiceCall.Probe : GeuttunVoiceCall.Call);
            await GeuttunVoiceCall.Answer(p.StandardOutput, writer, current, probe, allowed: allowed);
        }
        // An app that is already opening cannot be called back. A stop that came meanwhile waits until it listens.
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(17));
        return p.ExitCode;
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
