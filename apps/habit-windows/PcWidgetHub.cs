using System.IO;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace ProPig.Habits;

internal sealed class PcDeviceLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public HashSet<string> TrustedViews { get; set; } = new();
    public bool Share { get; set; }
    public bool Removing { get; set; }
    public bool RemovalCompleted { get; set; }
    public string? Alias { get; set; }
    public PcShareItems? ShareItems { get; set; }
    public string[]? HiddenDock { get; set; }
    public string[]? DockOrder { get; set; }
    public PcDockCustom[]? CustomDock { get; set; }
    public PcProvider? ManualGemini { get; set; }
}

internal sealed partial class PcWidgetHub(Func<string?> activeAccount, Func<string, Guid, PcSnapshot?, CancellationToken, Task> writeSnapshot,
    Func<Dictionary<string, PcDeviceLink>> devices,
    Func<string, Action<PcDeviceLink>, PcDeviceLink> updateDevice, Action<string> openPanel, CancellationToken lifetime,
    TimeProvider? clock = null, Func<Window?, int, string, bool>? confirmMiraKey = null,
    Func<string, Action>? accountSession = null, Func<PcUsage>? sampleUsage = null,
    Func<string, bool, string>? configureStatusLine = null, Func<string, bool>? canPublish = null,
    Func<bool, string>? configureClaudeAuto = null) : IDisposable
{
    internal PcWidgetHub(FirebaseHabits firebase, Func<Dictionary<string, PcDeviceLink>> devices,
        Func<string, Action<PcDeviceLink>, PcDeviceLink> updateDevice, Action<string> openPanel, CancellationToken lifetime)
        : this(() => firebase.Uid, firebase.WritePcSnapshotAsync, devices, updateDevice, openPanel, lifetime,
            accountSession: firebase.MemoSessionGuard, canPublish: firebase.CanRegister) { }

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

    internal object Read(string account, bool includeHardware, bool includeDock = false, bool includeUsage = true)
    {
        var link = devices().GetValueOrDefault(account);
        return new { sample = WithNotes(link, includeHardware, includeUsage), sharing = link?.Share == true,
            removing = link?.Removing == true, deletionStatus = DeletionStatus(account, link),
            personalization = new { alias = link?.Alias, shareItems = link?.ShareItems ?? PcShareItems.All, dock = includeDock ? Dock(account) : null },
            cloudStatus = link?.Share == true && upload is { } state && state.Account == account && state.Device == link.Id
                ? state.Status : null };
    }

    internal PcDockItem[] Dock(string account) => PcDockLayout.Read(activeAccount() == account ? devices().GetValueOrDefault(account) : null)
        .Where(row => row.Visible).Select(row => row.Item).ToArray();

    internal async Task<string> ExecuteDock(string id, Window? owner, string account, Func<bool> current, bool localOnly)
    {
        bool Allowed() => activeAccount() == account && current();
        if (!Allowed()) return "기존 계정으로 다시 연결해 주세요.";
        var row = PcDockLayout.Read(devices().GetValueOrDefault(account)).FirstOrDefault(item => item.Item.Id == id && item.Visible);
        if (row == null) return "저장한 바로가기를 찾을 수 없습니다.";
        if (localOnly && !row.Item.Offline) return "이 바로가기는 온라인 화면에서 열 수 있습니다.";
        return row.Custom is { } custom ? PcDockLayout.Launch(custom, Allowed) : await Execute(id, owner, account, Allowed);
    }

    internal string EditDock(string account, Window? owner, Func<bool> current)
    {
        bool Allowed() => activeAccount() == account && current();
        if (owner == null || !Allowed()) return "이 PC의 바로가기 독에서 다시 시도해 주세요.";
        var edited = PcDockEditor.Edit(owner, PcDockLayout.Read(devices().GetValueOrDefault(account)));
        if (edited == null) return "";
        if (!Allowed()) return "계정 또는 위젯 연결이 변경되어 편집을 취소했습니다.";
        updateDevice(account, link =>
        {
            link.DockOrder = edited.Order;
            link.HiddenDock = edited.Hidden;
            link.CustomDock = edited.Custom;
        });
        return "바로가기 독을 저장했습니다.";
    }

    private PcSnapshot WithNotes(PcDeviceLink? link, bool includeHardware = false, bool includeUsage = true)
    {
        var sample = sampler.Value.Sample(includeHardware, includeUsage: false);
        return includeUsage ? sample with { Usage = WithManualUsage(SampleUsage(), link?.ManualGemini) } : sample;
    }

    internal (PcUsage Usage, PcProvider? Manual)? ReadNativeUsage(string account, Func<bool> current)
    {
        if (activeAccount() != account || !current()) return null;
        var usage = SampleUsage();
        if (activeAccount() != account || !current()) return null;
        var manual = devices().GetValueOrDefault(account)?.ManualGemini;
        return (WithManualUsage(usage, manual), manual);
    }

    private PcUsage SampleUsage() => sampleUsage?.Invoke() ?? sampler.Value.SampleUsage();

    private bool RefreshUsage() => sampleUsage != null || sampler.Value.RefreshUsage();

    private static PcUsage WithManualUsage(PcUsage usage, PcProvider? manual) =>
        manual is { } note && !usage.Providers.Any(provider => provider.Id == "antigravity" && provider.Status == "OK")
            ? usage with { Providers = [.. usage.Providers.Where(provider => provider.Id != "antigravity"), note] }
            : usage;

    internal static bool TryUsageAmount(string raw, out double? result)
    {
        result = null;
        if (raw == "-") return true;
        if (raw.Length > 18 || !double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value) || value < 0 || value > 100) return false;
        result = value;
        return true;
    }

    internal async Task<string> Execute(string? action, Window? owner, string account, Func<bool>? current = null)
    {
        bool SameAccount() => activeAccount() == account && current?.Invoke() != false;
        if (!SameAccount()) return "기존 계정으로 다시 연결해 주세요.";
        if (action?.Split('/') is ["pc-personalize", var mask, var encodedAlias])
        {
            var alias = Uri.UnescapeDataString(encodedAlias).Trim();
            if (!ValidAlias(alias) || mask.Length != 3 || mask.Any(ch => ch is not ('0' or '1')))
                return "PC 별칭과 공유 항목을 확인해 주세요.";
            SavePersonalization(account, link =>
            {
                link.Alias = alias.Length == 0 ? null : alias;
                link.ShareItems = new(mask[0] == '1', mask[1] == '1', mask[2] == '1');
            });
            return "PC 별칭과 공유 항목을 저장했습니다.";
        }
        if (action?.Split('/') is ["statusline", var provider, var operation] && provider is "claude" or "antigravity" && operation is "connect" or "remove")
            return (configureStatusLine ?? PcAiUsage.ConfigureStatusLine)(provider, operation == "remove");
        if (action?.Split('/') is ["claude-auto", var choice] && choice is "on" or "off")
        {
            var message = (configureClaudeAuto ?? (enabled => PcClaudeLimits.SetConsent(enabled)))(choice == "on");
            RefreshUsage();
            return message;
        }
        if (action == "usage-refresh")
            return RefreshUsage() ? "사용량을 다시 확인합니다." : "방금 확인했습니다. 잠시 뒤 다시 눌러 주세요.";
        if (action?.Split('/') is ["note", "antigravity", var first, var second])
        {
            var clear = first == "-" && second == "-";
            if (!TryUsageAmount(first, out var shortValue) || !TryUsageAmount(second, out var weekly))
                return "잔여량은 0~100 사이로 입력해 주세요.";
            var settings = updateDevice(account, link => link.ManualGemini = clear ? null :
                new("antigravity", "MANUAL", shortValue, weekly, null, null, (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds()));
            if (settings.Share) await RefreshAccount(account, force: true);
            return clear ? "직접 입력한 기록을 지웠습니다." : "직접 입력한 기록을 저장했습니다.";
        }
        return PcWidgetActions.Execute(action, owner, openPanel, SameAccount);
    }

    private static bool ValidAlias(string alias) => alias.Length <= 32 && !alias.Any(ch => char.IsControl(ch) ||
        char.GetUnicodeCategory(ch) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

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

    internal string PressKey(Window? owner, string account, long layout, int index, string? device = null, Func<bool>? connected = null,
        MiraBoxFamily family = MiraBoxFamily.XL)
    {
        bool SameDevice() => connected?.Invoke() != false && activeAccount() == account && (device == null || devices().TryGetValue(account,out var link)
            && link.Share && link.ShareItems?.Mirabox != false && link.Id.ToString("N") == device);
        if (!SameDevice()) return "웹에서 선택한 PC와 계정을 이 Windows 앱에서 열어 주세요.";
        if (PcMiraBoxDevice.Read(family)?.LayoutId != layout)
            return "키 배치가 변경되었거나 최신 측정값이 없습니다. 현재 페이지를 확인해 주세요.";
        return PcMiraBoxDevice.PressConfirmed(family, layout, index, SameDevice, label => ConfirmKey(owner, index, label));
    }

    internal Task<string> PressLocalMiraKey(PcMiraBoxDevice.Reader reader, Window? owner, long layout, int index, Func<bool> connected,
        PcMiraBoxMonitor monitor, string? monitorId, bool localOnly = false) =>
        reader.PressLocalOnMonitor(layout, index, connected, label => (confirmMiraKey ?? ConfirmKey)(owner, index, label), monitor, monitorId, localOnly,
            owner == null ? 0 : ProPigWindow.GetMonitor(owner));

    private static bool ConfirmKey(Window? owner, int index, string label)
    {
        var prompt = $"이 PC의 MiraBox {index + 1}번 키({label})에 등록된 동작을 실행할까요?";
        return owner != null && MessageBox.Show(owner, prompt, "ProPig · MiraBox", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    internal Task Refresh() => RefreshAccount(activeAccount(), force: false);

    private async Task RefreshAccount(string? account, bool force)
    {
        if (account == null || canPublish?.Invoke(account) == false) return;
        var session = accountSession?.Invoke(account);
        bool SameSession()
        {
            if (activeAccount() != account || canPublish?.Invoke(account) == false) return false;
            try { session?.Invoke(); return true; }
            catch (OperationCanceledException) { return false; }
        }
        try
        {
            await transfer.WaitAsync(lifetime);
            try
            {
                if (!SameSession() || !devices().TryGetValue(account, out var link) ||
                    (!link.Share && !link.Removing)) return;
                var device = link.Id;
                var removing = !link.Share;
                var items = link.ShareItems ?? PcShareItems.All;
                var alias = link.Alias;
                var key = (account, device, removing);
                var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
                if (!force && key == lastTransfer && now - lastAttempt < TimeSpan.FromMinutes(1)) return;
                lastTransfer = key;
                lastAttempt = now;
                bool CurrentTransfer() => SameSession() && devices().TryGetValue(account, out var current) &&
                    current.Id == device && (removing ? !current.Share && current.Removing :
                        current.Share && (current.ShareItems ?? PcShareItems.All) == items && current.Alias == alias);
                var deletionKey = (account, device);
                if (removing) { deletions[deletionKey] = "deleting"; NotifyConnectionChanged(account); }
                try
                {
                    await writeSnapshot(account, device, removing ? null : WithNotes(link, includeUsage: items.Usage).ForSharing(alias, items), lifetime);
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
                    if (SameSession()) NotifyConnectionChanged(account);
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
