using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed class PcMiraBoxPreferences
{
    public bool SyncDevice { get; set; }
    public string? MonitorId { get; set; }
    public Dictionary<string, PcMiraBoxPin>? PinnedScenes { get; set; }
}

internal sealed record PcMiraBoxPin(string Profile, string Page, Guid Revision, bool Virtual = false);

internal sealed class PcMiraBoxPreferenceStore(string directory, string account, MiraBoxFamily family = MiraBoxFamily.XL)
{
    private readonly WidgetSettingsFile<PcMiraBoxPreferences> file = new(Path.Combine(directory,
        $"{(family == MiraBoxFamily.N4 ? "mirabox-n4" : "mirabox")}-{PublicWidgetView.AccountProfileName(account)}.json"));

    internal PcMiraBoxPreferences Read()
    {
        try { return file.ReadOrUpdate(() => new()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    internal void SetSync(bool enabled) => file.ReadOrUpdate(() => new(), settings => settings.SyncDevice = enabled);
    internal void SetMonitor(string? id) => file.ReadOrUpdate(() => new(), settings => settings.MonitorId = id);

    internal void SetPin(string device, PcMiraBoxPin pin) => file.ReadOrUpdate(() => new(), settings =>
        (settings.PinnedScenes ??= new())[device] = pin);

    internal void ClearPin(string device, PcMiraBoxPin? expected = null) => file.ReadOrUpdate(() => new(), settings =>
    {
        if (settings.PinnedScenes is { } pins && (expected == null || pins.GetValueOrDefault(device) == expected))
            pins.Remove(device);
    });
}
