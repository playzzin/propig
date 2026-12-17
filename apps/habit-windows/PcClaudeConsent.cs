using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

// Only the desktop settings screen may change the opt-in.
internal sealed partial class PcClaudeLimits
{
    // The widget's "자동 확인 켜기" consent. It never changes Claude Code's own settings.
    internal static string SetConsent(bool enabled, string? dataDirectory = null)
    {
        var directory = dataDirectory ?? PcAiUsage.DataDirectory;
        var file = Path.Combine(directory, ConsentFile);
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(file, JsonSerializer.Serialize(new
                {
                    enabled = true, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                }));
                return "Claude Code 한도 자동 확인을 켰습니다. 이 PC의 Claude Code 로그인으로 Anthropic에서 한도를 읽습니다.";
            }
            if (File.Exists(file)) File.Delete(file);
            return "Claude Code 한도 자동 확인을 껐습니다.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "설정을 저장하지 못했습니다. 다시 시도해 주세요.";
        }
    }
}
