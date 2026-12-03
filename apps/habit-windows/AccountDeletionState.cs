using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ProPig.Habits;

internal sealed record LocalCleanup(Guid Id, string Uid, DateTimeOffset? ResetAt, bool Keep)
{
    internal bool WholeAccount => ResetAt == null;
}

internal sealed class DeviceDeletionStatus
{
    public bool Seen { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public bool? Kept { get; set; }
    public string? AccountLabel { get; set; }
    public DateTimeOffset? ResetAt { get; set; }
    public DateTimeOffset? Applied { get; set; }
    public bool RegistrationPaused { get; set; }
    public DateTimeOffset? RetainedReset { get; set; }
    public List<LocalCleanup> Cleanup { get; set; } = [];
    internal bool ResetPending => ResetAt is { } reset && (Applied == null || reset > Applied);
}

internal sealed class AccountDeletionState(string root)
{
    private readonly WidgetSettingsFile<Dictionary<string, DeviceDeletionStatus>> file =
        new(Path.Combine(root, "account-deletion-device.json"));

    internal Dictionary<string, DeviceDeletionStatus> Read() => file.ReadOrUpdate(() => new());
    internal DeviceDeletionStatus Read(string uid) => Read().GetValueOrDefault(uid) ?? new();

    internal void Track(string uid) => Update(uid, state => !state.Seen && (state.Seen = true));

    internal void InAccount(string uid, Action operation)
    {
        var address = Path.GetFullPath(root).ToUpperInvariant() + "|" + uid;
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)));
        using var gate = new Mutex(false, "ProPig.LocalCleanup." + id,
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try { if (!gate.WaitOne(0)) return; }
        catch (AbandonedMutexException) { }
        try { operation(); }
        finally { gate.ReleaseMutex(); }
    }

    internal void ResumeRegistration(string uid) => Update(uid, state =>
    {
        if (state.ResetPending || !state.RegistrationPaused) return false;
        state.RegistrationPaused = false;
        return true;
    });

    internal void RecordEmptyReset(string uid, DateTimeOffset reset) => Update(uid, state =>
    {
        if (state.DeletedAt != null || state.ResetAt != reset || !state.ResetPending || state.Cleanup.Count != 0) return false;
        state.Applied = reset;
        return true;
    });

    private bool Update(string uid, Func<DeviceDeletionStatus, bool> change)
    {
        var changed = false;
        file.ReadOrUpdate(() => new(), rows =>
        {
            if (!rows.TryGetValue(uid, out var state)) rows[uid] = state = new();
            changed = change(state);
        }, shouldWrite: () => changed);
        return changed;
    }

    internal bool ObserveReset(string uid, DateTimeOffset at) => Update(uid, state =>
    {
        if (state.DeletedAt != null || state.ResetAt >= at) return false;
        state.ResetAt = at;
        return true;
    });

    internal void ObserveDeletion(string uid, string? accountLabel = null) => Update(uid, state =>
    {
        if (state.DeletedAt != null) return false;
        state.DeletedAt = DateTimeOffset.UtcNow;
        state.AccountLabel = accountLabel;
        return true;
    });

    internal bool Decide(string uid, DateTimeOffset? resetAt, bool keep, bool clearKept = false) => Update(uid, state =>
    {
        if (resetAt == null ? state.DeletedAt == null || (clearKept ? state.Kept != true || keep : state.Kept != null) :
            state.DeletedAt != null || state.ResetAt != resetAt || !state.ResetPending) return false;
        if (state.Cleanup.Any(job => job.ResetAt == resetAt)) return false;
        state.Cleanup.Add(new(Guid.NewGuid(), uid, resetAt, keep));
        return true;
    });

    internal bool Complete(LocalCleanup job) => Update(job.Uid, state =>
    {
        if (!state.Cleanup.Remove(job)) return false;
        if (job.WholeAccount)
        {
            state.Kept = job.Keep;
            if (!job.Keep) state.AccountLabel = null;
        }
        else if (state.Applied == null || state.Applied < job.ResetAt)
        {
            state.Applied = job.ResetAt;
            state.RegistrationPaused = job.Keep;
            state.RetainedReset = job.Keep ? job.ResetAt : null;
        }
        return true;
    });
}
