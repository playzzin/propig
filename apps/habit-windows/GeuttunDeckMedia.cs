using System.Runtime.InteropServices;

namespace ProPig.Habits;

// Playback and volume keys. Windows delivers them to the current media session or the default output,
// so they need neither a focused window nor an account.
internal sealed record GeuttunDeckMedia(string Id, string Name, string Title, string Glyph, ushort Key)
{
    internal static IReadOnlyList<GeuttunDeckMedia> All { get; } =
    [
        new("play-pause", "재생 · 일시정지", "재생/정지", "\uE768", 0xB3),
        new("next", "다음 곡", "다음 곡", "\uE893", 0xB0),
        new("previous", "이전 곡", "이전 곡", "\uE892", 0xB1),
        new("volume-up", "음량 올리기", "음량 +", "\uE995", 0xAF),
        new("volume-down", "음량 내리기", "음량 −", "\uE993", 0xAE)
    ];

    internal static GeuttunDeckMedia? Find(string? id) => All.FirstOrDefault(media => media.Id == id);

    internal GeuttunDeckKey ToKey() => new(Title, GeuttunDeckActions.Media, Id, "#75BCFF", "music");

    // A key that keeps the default music symbol shows what it does instead.
    internal static string? Face(GeuttunDeckKey key) =>
        key is { Action: GeuttunDeckActions.Media, Icon: "music", Image: null } ? Find(key.Target)?.Glyph : null;

    internal static string Run(string id, Func<bool> current)
    {
        if (Find(id) is not { } media) return "! 재생·음량 항목을 다시 선택해 주세요.";
        if (!current()) return "! 계정, 페이지 또는 키가 바뀌어 실행을 취소했습니다.";
        Input[] input = [new(media.Key, up: false), new(media.Key, up: true)];
        var sent = SendInput((uint)input.Length, input, Marshal.SizeOf<Input>());
        if (sent == 1) SendInput(1, [input[1]], Marshal.SizeOf<Input>());
        return sent == input.Length ? $"✓ {media.Name}" : "! Windows가 재생·음량 요청을 받지 못했습니다.";
    }

    // The native union is as large as MOUSEINPUT. Keep that size for the keyboard member.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Input(ushort key, bool up)
    {
        private readonly uint type = 1;
        private readonly Keyboard keyboard = new(key, up);
        private readonly uint padding1 = 0, padding2 = 0;
    }
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Keyboard(ushort key, bool up)
    {
        private readonly ushort virtualKey = key, scan = 0;
        private readonly uint flags = up ? 3u : 1u, time = 0;
        private readonly nuint extra = 0;
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
