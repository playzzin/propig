using System.IO;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace ProPig.Habits;

internal sealed class PcDeviceLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Share { get; set; }
    public bool Removing { get; set; }
    public bool RemovalCompleted { get; set; }
    public PcProvider? ManualGemini { get; set; }
    public PcFlow? Flow { get; set; }
}

internal sealed class PcWidgetHub(Func<string?> activeAccount, Func<string, Guid, PcSnapshot?, CancellationToken, Task> writeSnapshot,
    Func<Dictionary<string, PcDeviceLink>> devices,
    Func<string, Action<PcDeviceLink>, PcDeviceLink> updateDevice, Action<string> openPanel, CancellationToken lifetime,
    TimeProvider? clock = null) : IDisposable
{
    internal PcWidgetHub(FirebaseHabits firebase, Func<Dictionary<string, PcDeviceLink>> devices,
        Func<string, Action<PcDeviceLink>, PcDeviceLink> updateDevice, Action<string> openPanel, CancellationToken lifetime)
        : this(() => firebase.Uid, firebase.WritePcSnapshotAsync, devices, updateDevice, openPanel, lifetime) { }

    private readonly Lazy<PcWidgetSampler> sampler = new(() => new PcWidgetSampler());
    private readonly SemaphoreSlim transfer = new(1, 1);
    private (string Account, Guid Device, bool Removing)? lastTransfer;
    private DateTime lastAttempt;
    private readonly Dictionary<(string Account, Guid Device), string> deletions = new();
    private (string Account, Guid Device, string Status)? upload;

    internal string? DeletionStatus(string account, PcDeviceLink? link)
    {
        if (link == null || link.Share) return null;
        if (link.Removing)
            return deletions.GetValueOrDefault((account, link.Id), "pending");
        return link.RemovalCompleted ? "complete" : null;
    }

    internal object Read(string account, bool includeHardware)
    {
        var link = devices().GetValueOrDefault(account);
        return new { sample = WithNotes(link, includeHardware), sharing = link?.Share == true,
            removing = link?.Removing == true, deletionStatus = DeletionStatus(account, link),
            cloudStatus = link?.Share == true && upload is { } state && state.Account == account && state.Device == link.Id
                ? state.Status : null };
    }

    private PcSnapshot WithNotes(PcDeviceLink? link, bool includeHardware = false)
    {
        var sample = sampler.Value.Sample(includeHardware);
        if (link == null || sample.Usage is not { } usage) return sample;
        var rows = usage.Providers;
        if (link.ManualGemini is { } note && !rows.Any(p => p.Id == "antigravity" && p.Status == "OK"))
            rows = [.. rows.Where(p => p.Id != "antigravity"), note];
        return sample with { Usage = usage with { Providers = rows, Flow = link.Flow ?? usage.Flow } };
    }

    internal async Task<string> Execute(string? action, Window? owner, string account)
    {
        if (activeAccount() != account) return "기존 계정으로 다시 연결해 주세요.";
        if (action?.Split('/') is ["statusline", var provider, var operation] && provider is "claude" or "antigravity" && operation is "connect" or "remove")
            return PcAiUsage.ConfigureStatusLine(provider, operation == "remove");
        if (action?.Split('/') is ["note", var type, var first, var second])
        {
            if (type is not ("antigravity" or "flow")) return "기록 종류를 확인해 주세요.";
            var clear = first == "-" && second == "-";
            static bool Amount(string raw, double limit, out double? result)
            {
                result = null;
                if (raw == "-") return true;
                if (raw.Length > 18 || !double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
                    !double.IsFinite(value) || value < 0 || value > limit) return false;
                result = value;
                return true;
            }
            PcDeviceLink settings;
            if (type == "antigravity")
            {
                if (!Amount(first, 100, out var shortValue) || !Amount(second, 100, out var weekly)) return "잔여량은 0~100 사이로 입력해 주세요.";
                settings = updateDevice(account, link => link.ManualGemini = clear ? null :
                    new("antigravity", "MANUAL", shortValue, weekly, null, null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            }
            else
            {
                if (!Amount(first, 1e12, out var balance) || (!clear && balance == null) ||
                    (second != "-" && !DateOnly.TryParseExact(second, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                    return "크레딧 잔액과 리셋 날짜를 확인해 주세요.";
                settings = updateDevice(account, link => link.Flow = clear ? null :
                    new(balance, second == "-" ? null : second, DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            }
            if (settings.Share) await RefreshAccount(account, force: true);
            return clear ? "직접 입력한 기록을 지웠습니다." : "직접 입력한 기록을 저장했습니다.";
        }
        return PcWidgetActions.Execute(action, owner, openPanel);
    }

    internal string ChangeSharing(string account, string action)
    {
        if (activeAccount() != account) return "기존 계정으로 다시 연결해 주세요.";
        var current = devices().GetValueOrDefault(account);
        if (action == "share-delete-retry")
        {
            if (current?.Removing == true && DeletionStatus(account, current) != "deleting")
                _ = RefreshAccount(account, force: true);
            return "";
        }
        var share = action == "share-on";
        if (share && current?.Removing == true) return "웹에서 측정값을 삭제한 뒤 다시 공유할 수 있습니다.";
        if ((current?.Share == true) == share) return "";
        var updated = updateDevice(account, link =>
        {
            link.Share = share;
            link.Removing = !share;
            link.RemovalCompleted = false;
        });
        deletions.Remove((account, updated.Id));
        upload = null;
        _ = RefreshAccount(account, force: true);
        return share ? "웹 공유를 켰습니다." : "";
    }

    internal string PressKey(Window? owner, string account, long layout, int index, string? device = null)
    {
        bool SameDevice() => activeAccount() == account && (device == null || devices().TryGetValue(account,out var link)
            && link.Share && link.Id.ToString("N") == device);
        PcSlot? CurrentSlot()
        {
            var mira = PcMiraBoxDevice.Read();
            if (mira?.LayoutId != layout || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - mira.UpdatedAt > 15000) return null;
            return mira.Slots.FirstOrDefault(s => s.Index == index && s.Runnable);
        }
        if (!SameDevice()) return "웹에서 선택한 PC와 계정을 이 Windows 앱에서 열어 주세요.";
        if (CurrentSlot() is not PcSlot slot) return "키 배치가 변경되었거나 최신 측정값이 없습니다. 현재 페이지를 확인해 주세요.";
        if (!ConfirmKey(owner, index, slot.Label))
            return "키 실행을 취소했습니다.";
        if (!SameDevice() || CurrentSlot() == null) return "키 배치 또는 계정이 변경되어 요청을 취소했습니다.";
        return PcMiraBoxDevice.Press(layout,index);
    }

    internal Task<string> PressLocalMiraKey(PcMiraBoxDevice.Reader reader, Window? owner, long layout, int index, Func<bool> connected,
        PcMiraBoxMonitor monitor, string? monitorId) =>
        reader.PressLocalOnMonitor(layout, index, connected, label => ConfirmKey(owner, index, label), monitor, monitorId);

    private static bool ConfirmKey(Window? owner, int index, string label)
    {
        var prompt = $"이 PC의 MiraBox {index + 1}번 키({label})에 등록된 동작을 실행할까요?";
        return owner != null && MessageBox.Show(owner, prompt, "ProPig · MiraBox", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    internal Task Refresh() => RefreshAccount(activeAccount(), force: false);

    private async Task RefreshAccount(string? account, bool force)
    {
        if (account == null) return;
        try
        {
            await transfer.WaitAsync(lifetime);
            try
            {
                if (activeAccount() != account || !devices().TryGetValue(account, out var link) ||
                    (!link.Share && !link.Removing)) return;
                var device = link.Id;
                var removing = !link.Share;
                var key = (account, device, removing);
                var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
                if (!force && key == lastTransfer && now - lastAttempt < TimeSpan.FromMinutes(1)) return;
                lastTransfer = key;
                lastAttempt = now;
                bool CurrentTransfer() => activeAccount() == account && devices().TryGetValue(account, out var current) &&
                    current.Id == device && (removing ? !current.Share && current.Removing : current.Share);
                var deletionKey = (account, device);
                if (removing) deletions[deletionKey] = "deleting";
                try
                {
                    await writeSnapshot(account, device, removing ? null : WithNotes(link), lifetime);
                    if (!CurrentTransfer()) return;
                    if (removing) updateDevice(account, current =>
                    {
                        if (current.Id != device || current.Share || !current.Removing) return;
                        current.Removing = false;
                        current.RemovalCompleted = true;
                    });
                    else upload = (account, device, "웹에 측정값을 보냈습니다.");
                }
                catch (Exception e) when (!lifetime.IsCancellationRequested &&
                    e is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or OperationCanceledException)
                {
                    if (!CurrentTransfer()) return;
                    if (removing) deletions[deletionKey] = "failed";
                    else upload = (account, device, "웹과 연결하지 못했습니다. 앱이 다시 시도합니다.");
                }
                finally
                {
                    if (removing && deletions.GetValueOrDefault(deletionKey) == "deleting") deletions.Remove(deletionKey);
                }
            }
            finally { transfer.Release(); }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }
    public void Dispose()
    {
        if (sampler.IsValueCreated) sampler.Value.Dispose();
    }
}
