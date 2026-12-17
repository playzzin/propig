using System.Security.Cryptography;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherStore
{
    // Each image is account-local, contains no UI objects and never leaves the
    // view. Revisions alone cannot detect a file swapped back by a backup tool.
    internal sealed record EditProof(long Revision, WindowsLaunchTarget.FileIdentity? File, string? Digest);
    internal sealed record EditImage(byte[] Bytes, EditProof Proof, WindowsLaunchTarget.FileIdentity? DeckFile);

    private static EditProof Proof(ProfilesFile data, WindowsLaunchTarget.FileIdentity? identity, byte[]? bytes = null)
    {
        if (identity is { Changed: not 0 }) return new(data.Revision, identity, null);
        return new(data.Revision, null, Convert.ToHexString(SHA256.HashData(bytes ?? JsonSerializer.SerializeToUtf8Bytes(data))));
    }

    private EditImage ImageOf(ProfilesFile data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        return new(bytes, Proof(data, WindowsLaunchTarget.ReadFileIdentity(FilePath), bytes),
            WindowsLaunchTarget.ReadFileIdentity(LinkedDeck.FilePath));
    }

    internal sealed class HistoryConflict() : InvalidOperationException("다른 창에서 변경된 내용이 있어요. 최신 배치를 다시 확인해 주세요.");

    // Record once, under the same mutex as the synchronous edit. A concurrent
    // automatic profile switch must never become the inverse of a user edit.
    [ThreadStatic] private static (QuickLauncherStore Owner, Action<ProfilesFile> Capture)? recording;
    internal (LauncherState Saved, EditImage? Before) RecordEdit(Func<LauncherState> write, EditProof? expected)
    {
        var previous = recording;
        EditImage? before = null;
        try
        {
            recording = (this, data =>
            {
                recording = null;
                before = ImageOf(data);
                if (expected is { } tip && tip != before.Proof) throw new HistoryConflict();
            });
            return (write(), before);
        }
        finally { recording = previous; }
    }

    // Linking an existing button to the deck does not bump the launcher's revision.
    // When the deck has changed since the edit, inspect only addresses that would
    // disappear. Never nest the two stores' locks, even during legacy migration.
    private void CheckReplayLinks(ProfilesFile restored, long revision)
    {
        static IEnumerable<string> Addresses(ProfilesFile file) => file.Profiles!.SelectMany(profile =>
            profile.Groups.Where(g => g.Items.Count != 0).Select(g => profile.Id + "/" + g.Id));
        ProfilesAccess(inspect: current =>
        {
            if (current.Revision != revision) throw new HistoryConflict();
            var profiles = current.Profiles!.Select(p => p.Id).Except(restored.Profiles!.Select(p => p.Id))
                .ToHashSet(StringComparer.Ordinal);
            var groups = Addresses(current).Except(Addresses(restored)).ToHashSet(StringComparer.Ordinal);
            if ((groups.Count > 0 || profiles.Count > 0) && LinkedDeck.UsesAnyLauncherGroup(groups, profiles))
                throw new InvalidOperationException("그뚠뎃에서 새로 연결한 항목이 있어요. 연결을 해제한 뒤 다시 시도해 주세요.");
        });
    }

    internal (LauncherState State, EditImage Inverse) ReplayEdit(EditProof expected, EditImage target)
    {
        EditImage? inverse = null;
        var before = JsonSerializer.Deserialize<ProfilesFile>(target.Bytes) ?? throw BadProfiles();
        var deck = WindowsLaunchTarget.ReadFileIdentity(LinkedDeck.FilePath);
        if (deck is not { Changed: not 0 } || deck != target.DeckFile)
            CheckReplayLinks(before, expected.Revision);
        var result = ProfilesAccess(expected.Revision, data =>
        {
            inverse = ImageOf(data);
            if (inverse.Proof != expected)
                throw new HistoryConflict();
            if (inverse.DeckFile != deck)
                throw new InvalidOperationException("그뚠뎃 연결이 바뀌었어요. 확인한 뒤 다시 시도해 주세요.");
            data.Profiles = before.Profiles;
            data.ActiveProfileId = before.ActiveProfileId;
            data.ManualProfileId = before.ManualProfileId;
            data.AppSwitchPaused = before.AppSwitchPaused;
            return true;
        }, forceBackup: true, verifyDeck: () => VerifyDeckStamp(deck));
        return (result, inverse!);
    }
}

internal sealed partial class QuickLauncherView
{
    // Adaptive rows change on a short display. Anchor to a shortcut, not the saved page size.
    private sealed record EditStep(QuickLauncherStore.EditImage Image, string Description, int FirstSlot);
    private readonly List<EditStep> undoSteps = [], redoSteps = [];
    private QuickLauncherStore.EditProof? editTip;
    private LastEdit? redoEdit;

    private void ForgetEdits()
    {
        lastEdit = null;
        ClearEditSteps();
    }

    private void ClearEditSteps()
    {
        redoEdit = null;
        editTip = null;
        undoSteps.Clear();
        redoSteps.Clear();
    }

    private void UpdateHistory(LauncherState current)
    {
        var revision = current.Revision;
        // Preserve one usable undo even for an image-heavy profile. For normal
        // profiles the complete history is capped at 20 steps and 12 MiB.
        if (current.SourceProof is not { } proof || proof.Revision != revision)
        {
            ForgetEdits();
            return;
        }
        editTip = proof;
        long bytes = undoSteps.Concat(redoSteps).Sum(step => step.Image.Bytes.LongLength);
        while (undoSteps.Count + redoSteps.Count > 1 &&
               (undoSteps.Count + redoSteps.Count > 20 || bytes > 12 * 1024 * 1024))
        {
            var trim = undoSteps.Count >= redoSteps.Count ? undoSteps : redoSteps;
            bytes -= trim[0].Image.Bytes.LongLength;
            trim.RemoveAt(0);
        }
        LastEdit? CommandFor(List<EditStep> steps, List<EditStep> opposite)
        {
            if (steps.Count == 0) return null;
            var top = steps[^1];
            return new(revision, () =>
            {
                if (proof != editTip || steps.Count == 0 || !ReferenceEquals(steps[^1], top))
                    throw new InvalidOperationException("이미 바뀐 기록이에요. 현재 배치를 확인해 주세요.");
                var (saved, inverse) = store.ReplayEdit(proof, top.Image);
                steps.RemoveAt(steps.Count - 1);
                opposite.Add(new(inverse, top.Description, dockPage * CountPerPage));
                if (shownProfile == saved.ActiveProfileId)
                {
                    previousCount = QuickLauncherArrangement.VisibleCount(saved, dockRoom, touchNavigation);
                    dockPage = top.FirstSlot / previousCount;
                }
                else rememberedPages[saved.ActiveProfileId] = top.FirstSlot;
                UpdateHistory(saved);
                return saved;
            }, top.Description);
        }
        lastEdit = CommandFor(undoSteps, redoSteps);
        redoEdit = CommandFor(redoSteps, undoSteps);
    }

    private LauncherState RememberEdit(At at, Func<LauncherState> write, string description)
    {
        var (next, before) = store.RecordEdit(write, at.SourceProof);
        if (next.Revision == at.Revision + 1 && before != null)
        {
            if (editTip != before.Proof) ForgetEdits();
            redoSteps.Clear();
            undoSteps.Add(new(before, description, dockPage * CountPerPage));
            UpdateHistory(next);
        }
        return next;
    }

    private void UndoEdit(At at, bool redo = false)
    {
        var edit = redo ? redoEdit : lastEdit;
        if (!Valid(at) || busy || edit == null || edit.Revision != at.Revision) return;
        StopNotice();
        var profile = InProfiles;
        ChangeConfiguration(at, edit.Restore, redo ? "변경을 다시 적용했어요." : "마지막 변경을 되돌렸어요.",
            showingConfiguration, focusId: profile ? "QuickLauncherConfigProfile" : "QuickLauncherTab-Buttons");
    }
}
