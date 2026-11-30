using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed class PcMiraBoxPreferences
{
    public bool SyncDevice { get; set; }
    public string? MonitorId { get; set; }
}

internal sealed class PcMiraBoxPreferenceStore(string directory, string account)
{
    private readonly WidgetSettingsFile<PcMiraBoxPreferences> file = new(Path.Combine(directory,
        $"mirabox-{PublicWidgetView.AccountProfileName(account)}.json"));

    internal PcMiraBoxPreferences Read()
    {
        try { return file.ReadOrUpdate(() => new()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    internal void SetSync(bool enabled) => file.ReadOrUpdate(() => new(), settings => settings.SyncDevice = enabled);
    internal void SetMonitor(string? id) => file.ReadOrUpdate(() => new(), settings => settings.MonitorId = id);
}
