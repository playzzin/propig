using System.Diagnostics;

internal sealed class SkydiveStatus(string root) : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();

    internal static string Describe(int code) => code switch
    {
        10 => "스카이다이브 꺼짐",
        13 => "스카이다이브 입력 대기",
        11 => "스카이다이브 듣는 중",
        12 or 14 => "스카이다이브 작업 중",
        _ => "스카이다이브 확인 중"
    };

    // Keep one read-only connection. No polling via per-tick process spawns,
    // UI automation or activation. No transcripts or microphone data on it.
    internal async Task Observe(Action<int> update)
    {
        var token = lifetime.Token;
        int previous = -1;
        void Publish(int value)
        {
            if (token.IsCancellationRequested || previous == value) return;
            previous = value;
            update(value);
        }
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    string exe = Path.GetFullPath(Path.Combine(root, "..", "VoiceBridge", "ProPig.Habits.exe"));
                    using var helper = Process.Start(new ProcessStartInfo(exe, "--skydive-watch")
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                        RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(exe)!
                    }) ?? throw new IOException();
                    using var writer = helper.StandardInput;
                    using var reader = helper.StandardOutput;
                    writer.AutoFlush = true;
                    while (!token.IsCancellationRequested)
                    {
                        await writer.WriteAsync('?');
                        string? line = await reader.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(3), token);
                        if (!int.TryParse(line, out int code)) throw new IOException();
                        Publish(code);
                        await Task.Delay(750, token);
                    }
                }
                catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException or
                    System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    Publish(4);
                    await Task.Delay(TimeSpan.FromSeconds(15), token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { lifetime.Dispose(); }
    }

    public void Dispose() => lifetime.Cancel();
}
