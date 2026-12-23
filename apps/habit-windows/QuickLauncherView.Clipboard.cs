using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private const string TicketFormat = ProgramTransfer.LauncherFormat;
    private ProgramTransfer? transfer;
    private sealed record LauncherClip(byte[] Ticket, QuickLauncherStore.ProfileCopy? Profile = null,
        QuickLauncherStore.ButtonCopy? Button = null, string? Reorder = null);
    private sealed record LastEdit(long Revision, Func<LauncherState> Restore, string Description);
    private readonly Action<IDataObject> writeClipboard;
    private LauncherClip? clip;
    private bool showingButtonCopy;
    private LastEdit? lastEdit;
    private bool profileActionPending;
    private bool InProfiles => showingConfiguration && launcherTab == LauncherTab.Profiles;

    private void Publish(At at, LauncherClip next, string message, string? focusProfile = null)
    {
        var data = new DataObject();
        data.SetData(TicketFormat, new MemoryStream(next.Ticket, writable: false), false);
        writeClipboard(data);
        if (!Valid(at)) return;
        clip = next;
        PaintCutMark();
        transfer = next.Button is { Move: false } copied
            ? new(store, new Guid(next.Ticket), () => ReferenceEquals(clip, next) && Valid(at) &&
                state?.ActiveProfileId == copied.Profile && store.Read().Revision == at.Revision,
                key: () => ProgramTransfer.AsKey(copied.Profile, copied.Group)) : null;
        if (InProfiles) DrawConfiguration("", message, "QuickLauncherProfileSelect-" + focusProfile);
        else
        {
            Say(message);
            // Keep any backup warning added by Say. Only the ordinary
            // clipboard hint becomes redundant in the destination picker.
            showingButtonCopy = next.Button != null && status.Text == message;
        }
    }

    private void CopyProfile(At at, string id, bool move = false)
    {
        if (!Valid(at) || busy || profileActionPending || state == null) return;
        try
        {
            var source = state.Profiles.First(p => p.Id == id);
            if (move)
            {
                if (state.Profiles.Count < 2) { Say("다른 프로필이 있어야 순서를 바꿀 수 있어요."); return; }
                Publish(at, new(Guid.NewGuid().ToByteArray(), Reorder: id), $"목적지 프로필에서 붙여넣으면 그 앞에 ‘{source.Name}’이 와요.", id);
                return;
            }
            var snapshot = store.CaptureProfile(at.Revision, id, accountAppearance.Mascot);
            Publish(at, new(Guid.NewGuid().ToByteArray(), Profile: snapshot),
                $"‘{snapshot.Name}’ 복사됨 · 붙여넣으면 새 프로필로 등록돼요.", id);
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
    }

    private static QuickLauncherStore.ButtonCopy CopyOf(LauncherState source, LauncherGroup group, bool move) =>
        new(source.ActiveProfileId, group with { Items = [.. group.Items] }, move);

    private void PublishButton(At at, QuickLauncherStore.ButtonCopy copy) =>
        Publish(at, new(Guid.NewGuid().ToByteArray(), Button: copy),
            $"‘{copy.Group.Name}’ {(copy.Move ? "이동 준비" : "복사됨")} · 빈칸에서 Ctrl+V");

    // The caller checks Ctrl. Text inputs own their native copy, cut, paste and undo shortcuts.
    internal bool HandleTransferKey(Key key, DependencyObject? source, bool repeat = false)
    {
        if (key is not (Key.C or Key.X or Key.V or Key.Z or Key.Y) || source is TextBox ||
            input?.IsKeyboardFocusWithin == true || Position() is not { } at || state == null) return false;
        if (GroupNamePending) return false;
        if (profileActionPending) return true;
        if (key is Key.Z or Key.Y)
        {
            if ((key == Key.Y ? redoEdit : lastEdit)?.Revision != at.Revision ||
                !showingConfiguration && (formFrame.IsVisible ||
                    ManagerWindow != null && (sheetHistory.Content == null || !sheetHistory.IsVisible))) return false;
            if (!repeat) UndoEdit(at, redo: key == Key.Y);
            return true;
        }
        if (formFrame.IsVisible && !InProfiles) return true;
        if (repeat) return true;
        if (InProfiles || source != null && ReferenceEquals(source, profileName) && !stripActive)
        {
            string id = source is Button { Tag: string tag } && state.Profiles.Any(p => p.Id == tag) ? tag : state.ActiveProfileId;
            if (key == Key.V) Paste(at, null, profile: id);
            else CopyProfile(at, id, key == Key.X);
            return true;
        }
        if (key == Key.V)
        {
            string? id = source == null ? null : CardUnder(source);
            int slot = id == null ? SlotUnder(source) : -1;
            Paste(at, id, slot >= 0 ? slot : compact && id == null ? FirstFreeInView() : null);
            return true;
        }
        if (source == null || CardUnder(source) is not { } groupId ||
            state.Groups.FirstOrDefault(g => g.Id == groupId) is not { } group) return false;
        try
        {
            PublishButton(at, CopyOf(state, group, key == Key.X));
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
        return true;
    }

    private void Paste(At at, string? groupId, int? emptySlot = null, string? profile = null, bool slotOnly = false, IDataObject? payload = null)
    {
        if (busy || !Valid(at) || state == null || profileActionPending) return;
        try
        {
            var data = payload ?? readClipboard();
            if (!Valid(at) || busy) return;
            if (data?.GetDataPresent(TicketFormat, false) == true)
            {
                if (clip is not { } saved || data.GetData(TicketFormat, false) is not MemoryStream ticket ||
                    !ticket.ToArray().AsSpan().SequenceEqual(saved.Ticket))
                { Say("복사한 항목을 이 런처에서 다시 선택해 주세요.", true); return; }
                if (!Valid(at)) return;
                if (saved.Button is { } button)
                {
                    if (profile != null && compact) { ChooseDestination(at, button, profile); return; }
                    if (groupId != null || emptySlot == null)
                    { Say("비어 있는 칸을 선택해 주세요. 기존 버튼은 유지됩니다.", true); return; }
                    PlaceButton(at, button, state.ActiveProfileId, emptySlot.Value);
                }
                else if (slotOnly) Say("프로필 탭에서 새 프로필로 붙여넣어 주세요.", true);
                else if (saved.Profile is { } snapshot)
                {
                    ChangeProfile(at, () => snapshot.Paste(at.Revision, profile ?? state.ActiveProfileId),
                        $"‘{snapshot.Name}’을 새 프로필로 등록했어요.");
                }
                else if (saved.Reorder is { } from)
                {
                    var profiles = state.Profiles.ToList();
                    int old = profiles.FindIndex(p => p.Id == from);
                    int target = profiles.FindIndex(p => p.Id == (profile ?? state.ActiveProfileId));
                    if (old < 0 || target < 0) { Say("이동할 프로필을 다시 선택해 주세요.", true); return; }
                    int delta = target - old - (old < target ? 1 : 0);
                    if (delta == 0) { Say("이미 그 위치에 있어요."); return; }
                    ChangeProfile(at, () => store.MoveProfile(at.Revision, from, delta),
                        "프로필 순서를 변경했어요.", "QuickLauncherProfileSelect-" + from);
                    if (state?.Revision == at.Revision + 1 && lastEdit?.Revision == state.Revision) clip = null;
                }
                return;
            }
            if (compact && !slotOnly && groupId == null && data?.GetDataPresent(DataFormats.FileDrop, false) == true &&
                data.GetData(DataFormats.FileDrop, false) is string[] { Length: 1 } files &&
                files[0].EndsWith(QuickLauncherStore.ProfileExtension, StringComparison.OrdinalIgnoreCase))
            {
                if (!Valid(at)) return;
                if (!InProfiles) ShowLauncherConfiguration(LauncherTab.Profiles);
                _ = TransferProfile(at, false, files[0]);
                return;
            }
            if (profile != null && InProfiles)
            {
                Say("런처 프로필 또는 내보낸 .geuttun-launcher.json 파일을 복사해 주세요.", true);
                return;
            }
            if (data?.GetDataPresent(ProgramTransfer.DeckFormat, false) == true)
            {
                if (groupId != null || emptySlot == null)
                    throw new ArgumentException("런처의 빈칸을 선택하고 Ctrl+V를 눌러 주세요.");
                var source = ProgramTransfer.Resolve(data, ProgramTransfer.DeckFormat, store);
                RegisterDeckButtons(at, emptySlot.Value, source.Buttons());
                return;
            }
            Capture(at, groupId, () => data, emptySlot: emptySlot, directSlot: emptySlot.HasValue);
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
    }

    private void RegisterDeckButtons(At at, int slot, LauncherItem[] copied)
    {
        var entries = copied.Select(item => new GeuttunDeckDropData.Entry(item.Action != "web", item.Target)).ToArray();
        _ = Register(at, null, entries, emptySlot: slot, directSlot: true, copied: copied);
    }

    // Clicking a vacant slot focuses the path field. Keep native text paste, but route non-text
    // button tickets and Explorer file lists to that exact slot while the form is still blank.
    private bool PasteIntoBlank(At at, int slot)
    {
        if (busy || !Valid(at)) return false;
        try
        {
            var data = readClipboard();
            if (data == null || !data.GetDataPresent(TicketFormat, false) && !data.GetDataPresent(ProgramTransfer.DeckFormat, false) &&
                !data.GetDataPresent(DataFormats.FileDrop, false))
                return false;
            Paste(at, null, slot, slotOnly: true, payload: data);
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
        return true;
    }

    private void ChangeProfile(At at, Func<LauncherState> write, string message, string focus = "QuickLauncherConfigProfile") =>
        ChangeConfiguration(at, () => RememberEdit(at, write, message), message, InProfiles, focusId: focus);
}
