using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace ProPig.Habits;

internal static class PcMiraBoxVideoSeek
{
    internal const int Slot = PcMiraBoxModel.N4Keys + 2;
    internal const int Seconds = 5;
    internal const string Backward = "mira-video-backward";
    internal const string Forward = "mira-video-forward";

    internal static async Task<string> Move(bool forward, Func<bool> current)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(timeout.Token);
            var session = manager.GetCurrentSession();
            if (session == null) return "먼저 탐색할 영상을 재생해 주세요.";
            var playback = session.GetPlaybackInfo();
            if (!playback.Controls.IsPlaybackPositionEnabled) return "이 재생 앱은 Windows 영상 탐색을 지원하지 않습니다.";
            var timeline = session.GetTimelineProperties();
            var min = timeline.MinSeekTime;
            var max = timeline.MaxSeekTime;
            if (min == TimeSpan.Zero && max == TimeSpan.Zero)
            {
                min = timeline.StartTime;
                max = timeline.EndTime;
            }
            var elapsed = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                timeline.LastUpdatedTime != default ? DateTimeOffset.UtcNow - timeline.LastUpdatedTime : TimeSpan.Zero;
            var position = TargetTicks(timeline.Position, min, max, elapsed, playback.PlaybackRate ?? 1, forward);
            if (position == null) return "이 영상의 탐색 범위를 확인할 수 없습니다.";
            if (!current()) return "계정 또는 창이 변경되었습니다.";
            return await session.TryChangePlaybackPositionAsync(position.Value).AsTask(timeout.Token)
                ? $"{Seconds}초 {(forward ? "앞으로" : "뒤로")}" : "재생 위치를 옮기지 못했습니다.";
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            return "Windows에서 재생 위치를 확인하지 못했습니다.";
        }
    }

    internal static long? TargetTicks(TimeSpan position, TimeSpan min, TimeSpan max, TimeSpan elapsed, double rate, bool forward)
    {
        if (max <= min) return null;
        var playhead = (double)position.Ticks;
        if (elapsed > TimeSpan.Zero && double.IsFinite(rate)) playhead += elapsed.Ticks * rate;
        var target = playhead + (forward ? 1 : -1) * Seconds * TimeSpan.TicksPerSecond;
        if (target <= min.Ticks) return min.Ticks;
        if (target >= max.Ticks) return max.Ticks;
        return (long)target;
    }
}
