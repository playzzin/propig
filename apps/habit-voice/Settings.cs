using Microsoft.Win32;
using System.Text.Json;
using NAudio.CoreAudioApi;

internal sealed record InputSource(string Id, string Name)
{
    public override string ToString() => Name;

    public static List<InputSource> List()
    {
        var list = new List<InputSource>();
        try
        {
            using var api = new MMDeviceEnumerator();
            foreach (var d in api.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (d) list.Add(new(d.ID, d.FriendlyName));
            }
            if (list.Count > 1)
            {
                using var selected = api.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
                int index = list.FindIndex(d => d.Id == selected.ID);
                if (index > 0) (list[index], list[0]) = (list[0], list[index]);
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        return list;
    }

    internal enum Status { Missing, Different, Muted, Live }

    // Metadata only. Do not open any capture streams while the deck is muted.
    internal static Status Check(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Status.Missing;
        try
        {
            using var api = new MMDeviceEnumerator();
            using var device = api.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            if (!string.Equals(device.ID, id, StringComparison.OrdinalIgnoreCase)) return Status.Different;
            if (device.State != DeviceState.Active) return Status.Missing;
            return device.AudioEndpointVolume.Mute ? Status.Muted : Status.Live;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or
            InvalidOperationException or UnauthorizedAccessException) { return Status.Missing; }
    }

    public static InputSource? Pick(List<InputSource> devices, string? id) =>
        id is null ? devices.FirstOrDefault() : devices.Find(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
}

internal sealed record Settings(string? Device = null, bool Resume = false, bool Armed = false, bool FollowMic = false,
    bool DirectVoice = false, bool LocalJarvis = false)
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Label = "GeuttunVoiceWake";
    static string LoginCommand => $"\"{Environment.ProcessPath}\" --login";
    public static string FileAt(string root) => Path.Combine(root, "voice-settings.json");

    public static Settings Load(string root)
    {
        try
        {
            if (new FileInfo(FileAt(root)) is { Exists: true, Length: > 0 and < 4096 })
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileAt(root))) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    // Older profiles reserved the short name for local use. Removing that mode
    // must never turn the same utterance into consent to share the screen.
    internal string StartPhrase => LocalJarvis ? "스카이다이브 시작" : "자비스";
    internal string StopPhrase => LocalJarvis ? "스카이다이브 종료" : "자비스 그만";
    internal int Route(int recognized) => recognized switch
    {
        2 => 2,
        Command.Call when LocalJarvis => 0,
        Command.Call => DirectVoice ? Command.Call : 1,
        1 => LocalJarvis && DirectVoice ? Command.Call : 1,
        _ => 0
    };
    // What the helper is asked for. Once sharing is allowed, it is allowed for every spoken start, and only the call
    // asks back before the app opens and also starts from an input bar that is already there.
    internal int Request(int route) => route == 1 && DirectVoice ? Command.Call : route;

    public bool Auto => Resume && Armed && !string.IsNullOrWhiteSpace(Device);
    public bool CanListen(InputSource.Status status) =>
        !string.IsNullOrWhiteSpace(Device) && (!FollowMic || status == InputSource.Status.Live);

    public void Save(string root, bool updateLogin = true)
    {
        var path = FileAt(root);
        var tmp = path + ".new";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this));
        File.Move(tmp, path, true);
        if (!updateLogin) return;
        using var run = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (Auto) run.SetValue(Label, LoginCommand, RegistryValueKind.String);
        else if (string.Equals(run.GetValue(Label) as string, LoginCommand, StringComparison.OrdinalIgnoreCase))
            run.DeleteValue(Label, false);
    }
}
