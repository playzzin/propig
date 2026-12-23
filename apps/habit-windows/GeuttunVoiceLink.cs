using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

// The deck can report real readiness without opening a second microphone.
// This link is optional and must be selected in the local voice panel.
internal static class GeuttunVoiceLink
{
    internal const string ReadyName = @"Local\Geuttun.Voice.Ready";
    internal const string EnableName = @"Local\Geuttun.Voice.MicOn";

    internal static bool? Ready()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ReadyName, out var e)) return null;
            using (e) return e.WaitOne(0);
        }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal static bool Enabled(string path)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: > 0 and < 4096 }) return false;
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("FollowMic", out var follow) && follow.ValueKind == JsonValueKind.True &&
                root.TryGetProperty("Device", out var device) && device.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(device.GetString());
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return false; }
    }

    // Only called after a successful, explicit unmute on the PC mic key.
    // The companion independently requires the exact configured default input.
    internal static void OnUnmute()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HomeAssistant-9950X", "PC-Power", "VoiceWake");
        if (!Enabled(Path.Combine(root, "voice-settings.json"))) return;
        try
        {
            if (EventWaitHandle.TryOpenExisting(EnableName, out var signal))
            {
                using (signal) signal.Set();
                return;
            }
            string exe = Path.Combine(root, "Run", "GeuttunVoice.exe");
            if (!File.Exists(exe)) return;
            using var launch = Process.Start(new ProcessStartInfo(exe, "--deck-mic")
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or
            InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
