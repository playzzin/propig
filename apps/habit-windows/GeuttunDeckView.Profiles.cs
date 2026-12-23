using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const string ProfileFormat = "ProPig.Deck.ProfileReference.v1";
    private sealed record CopiedProfiles(Guid Token, GeuttunDeckStore.ProfileBundle Bundle);
    private CopiedProfiles? copiedProfiles;
    private bool pickingKeys;

    private void ConfigureOrganization()
    {
        ProfileCopy.Click += (_, _) => CopyCurrentProfile();
        ProfilePaste.Click += (_, _) => PasteProfiles();
        ProfileBatch.Click += (_, _) => WithFeedback(() =>
        {
            if (SingleProfile) ShowProfileMenu(ProfileBatch);
            else ShowProfileBatch();
        });
        PickKeys.Click += (_, _) =>
        {
            if (!CanSelectKeys || !FlushInspectorEdit()) return;
            pickingKeys = !pickingKeys;
            if (!pickingKeys) SelectKeys([], null, null);
            PaintOrganization();
        };
        MovePicked.Click += (_, _) => ShowMoveKeys(MovePicked);
        CopyPicked.Click += (_, _) => CopySelection();
        ClearPicked.Click += (_, _) => ClearSelection();
        base.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || InWidgetSettings || editorDialogOpen || IsXLDropDownOpen ||
                e.OriginalSource is not DependencyObject origin || InputAncestor<TextBox>(origin) != null ||
                InputAncestor<GeuttunDeckShortcutField>(origin) != null || InputComboBox(origin) != null) return;
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.Escape && pickingKeys && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (!SelectKeys([], null, null)) return;
                pickingKeys = false;
                PaintOrganization();
                e.Handled = true;
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.Control || state == null || !current()) return;
            var chip = InputAncestor<Button>(origin);
            if (key == Key.V && e.IsRepeat && chip is SlotButton)
            {
                e.Handled = true;
                return;
            }
            bool profileFocus = ProfileTools.IsKeyboardFocusWithin || ProfileRail.IsKeyboardFocusWithin ||
                chip?.Parent == ProfileChips || ReferenceEquals(origin, this) && !HasMultiSelection;
            if (key == Key.C && profileFocus)
            {
                e.Handled = true;
                if (!e.IsRepeat) CopyCurrentProfile(chip?.Parent == ProfileChips ? chip.Tag as string : null);
            }
            else if (key == Key.V && (copiedProfiles != null || profileFocus) && !InspectorOwnsInput(origin))
            {
                // The grid already dispatches both key and profile formats through RegisterFrom.
                // Read the clipboard at most once per gesture, even after a previous profile copy.
                if (chip is SlotButton) return;
                try
                {
                    var data = readClipboard();
                    if (!profileFocus && data?.GetDataPresent(ProfileFormat, false) != true) return;
                    e.Handled = true;
                    if (!e.IsRepeat) PasteProfiles(data);
                }
                catch (Exception error) when (RegistrationError(error)) { e.Handled = true; ClipboardBusy(); }
            }
            else if (key == Key.M && CanSelectKeys && selectedSlots.Count > 0 && IsSelectionInput(origin))
            {
                e.Handled = true;
                if (!e.IsRepeat) ShowMoveKeys(chip ?? PickKeys);
            }
        };
    }

    private void PaintOrganization()
    {
        var count = Page == null ? 0 : selectedSlots.Count(Page.Keys.ContainsKey);
        PickKeys.Content = pickingKeys ? $"✓ 선택 중 · {count}" : "여러 키 선택";
        AutomationProperties.SetItemStatus(PickKeys, pickingKeys ? "선택됨" : "");
        MovePicked.Visibility = CopyPicked.Visibility = ClearPicked.Visibility = count > 0 && UsesCheckedKeys
            ? Visibility.Visible : Visibility.Collapsed;
        ClearPicked.Content = count > 1 ? $"{count}개 삭제" : "삭제";
        AutomationProperties.SetName(ClearPicked, $"선택한 키 {count}개 삭제");
        ProfileBatch.Content = SingleProfile ? "프로필 관리" : "프로필 정리";
        ProfileBatch.ToolTip = SingleProfile ? "프로필 추가 · 이름 변경 · 자동 전환 · 복원" : "여러 프로필 복사 · 페이지 이동 · 삭제";
        ProfileTools.Visibility = pickingKeys || HasMultiSelection ? Visibility.Collapsed : Visibility.Visible;
        InspectorTransfer.Visibility = inspector != null && !UsesCheckedKeys && !InWidgetSettings
            ? Visibility.Visible : Visibility.Collapsed;
        ProfileCopy.ToolTip = state == null ? "프로필 복사" :
            $"‘{store.Profiles(state).First(p => p.Id == store.ActiveProfile(state)).Name}’ 전체 복사 (Ctrl+C)";
    }

    private void AddProfileTransfers(ContextMenu menu, string id)
    {
        var copy = AddMenuItem(menu, "프로필 복사", () => CopyCurrentProfile(id), icon: "\uE8C8");
        copy.InputGestureText = "Ctrl+C";
        var paste = AddMenuItem(menu, "프로필 붙여넣기", () => PasteProfiles(), icon: "\uE77F");
        paste.InputGestureText = "Ctrl+V";
        menu.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.C or Key.V)) return;
            e.Handled = true;
            menu.IsOpen = false;
            if (e.Key == Key.C) CopyCurrentProfile(id);
            else PasteProfiles();
        };
    }

    private void ShowProfileCommands(Button anchor, string id)
    {
        if (!current() || !IsLoaded || anchor.Parent != ProfileChips) return;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        AddProfileTransfers(menu, id);
        WidgetFlyout.Attach(menu);
        menu.IsOpen = true;
    }

    private void ClipboardBusy() => Say("! 클립보드가 사용 중입니다. 다시 시도해 주세요.", warning: true);

    private void CopyCurrentProfile(string? id = null)
    {
        if (state != null) CopyProfileSet([id ?? store.ActiveProfile(state)]);
    }

    private void CopyProfileSet(HashSet<string> ids)
    {
        if (!CanUseLayoutHistory() || !FlushInspectorEdit()) return;
        try
        {
            var saved = store.CopyProfiles(ids);
            var copy = new CopiedProfiles(Guid.NewGuid(), saved);
            var data = new DataObject();
            data.SetData(ProfileFormat, new MemoryStream(copy.Token.ToByteArray(), false), false);
            writeClipboard(data);
            if (!IsLoaded || !current()) return;
            copiedBinding = null;
            RefreshDragSource();
            copiedProfiles = copy;
            var label = ids.Count == 1 ? $"‘{saved.Profiles[0].Name}’" : $"프로필 {ids.Count}개";
            Say($"✓ {label} 복사됨 · Ctrl+V로 새 프로필 만들기");
        }
        catch (ExternalException) { ClipboardBusy(); }
        catch (Exception e) when (RegistrationError(e)) { Say("! " + ErrorText(e), warning: true); }
    }

    private void PasteProfiles(IDataObject? data = null)
    {
        if (!CanUseLayoutHistory() || !FlushInspectorEdit()) return;
        try
        {
            data ??= readClipboard();
            if (copiedProfiles is not { } copy || data == null ||
                !data.TryGetData<MemoryStream>(ProfileFormat, false, out var token) || token?.Length != 16 ||
                new Guid(token.ToArray()) != copy.Token)
            {
                Say("! 이 창에서 ‘프로필 복사’를 먼저 눌러 주세요.", warning: true);
                return;
            }
            FinishOrganization(store.PasteProfiles(copy.Bundle, store.ProfileRevision),
                $"프로필 {copy.Bundle.Profiles.Length}개를 추가했어요");
        }
        catch (ExternalException) { ClipboardBusy(); }
        catch (Exception e) when (RegistrationError(e)) { Say("! " + ErrorText(e), warning: true); }
    }

    private void FinishOrganization(GeuttunDeckState result, string message)
    {
        moving = null;
        pickingKeys = false;
        ResetKeySelection();
        CloseInspector();
        state = result;
        Display();
        Say("");
        ShowLayoutNotice(message);
    }

    private void ShowMoveKeys(Button anchor) => WithFeedback(() => OpenKeyDestinations(anchor));

    private void OpenKeyDestinations(Button anchor)
    {
        if (!CanSelectKeys || !FlushInspectorEdit() || state == null || Page is not { } source) return;
        var expected = source.Keys.Where(p => selectedSlots.Contains(p.Key)).ToDictionary();
        if (expected.Count == 0) return;
        var profile = store.ActiveProfile(state);
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        AddMenuItem(menu, $"키 {expected.Count}개를 빈칸으로 이동", () => {}, false);
        foreach (var page in store.MoveTargets(profile, source.Id))
        {
            var space = page.Slots.Length;
            var item = AddMenuItem(menu, $"{page.Name}  ·  빈칸 {space}개", () =>
            {
                if (!CanSelectKeys || Page?.Id != source.Id || !FlushInspectorEdit() ||
                    !selectedSlots.Where(source.Keys.ContainsKey).ToHashSet().SetEquals(expected.Keys)) return;
                WithFeedback(() => FinishOrganization(store.MoveKeys(profile, source.Id, page.Id, expected, page),
                    $"키 {expected.Count}개를 ‘{page.Name}’로 옮겼어요"));
            }, space >= expected.Count);
            item.ToolTip = space < expected.Count ? $"빈칸 {expected.Count - space}개가 더 필요해요."
                : $"왼쪽 위부터 {string.Join(", ", page.Slots.Take(expected.Count).Select(i => i + 1))}번 칸에 배치합니다.";
            ToolTipService.SetShowOnDisabled(item, true);
            AutomationProperties.SetAutomationId(item, "MoveTo-" + page.Id);
        }
        if (menu.Items.Count == 1) { Say("페이지 메뉴에서 이동할 페이지를 먼저 추가해 주세요."); return; }
        WidgetFlyout.Attach(menu);
        if (anchor is not SlotButton) anchor.ContextMenu = menu;
        menu.Closed += (_, _) => { if (anchor.ContextMenu == menu) anchor.ClearValue(ContextMenuProperty); };
        menu.IsOpen = true;
    }

    private void ConfirmProfileChanges(Window owner, IReadOnlyList<(string Id, string Name)> profiles,
        HashSet<string> selected, string? target, GeuttunDeckHistory.FileRevision? expected)
    {
        if (selected.Count == 0 || !CanUseLayoutHistory() || state == null) return;
        if (!store.Profiles(state).SequenceEqual(profiles))
        {
            Say("! 프로필이 바뀌었어요. 목록을 다시 열어 주세요.", warning: true);
            return;
        }
        var names = string.Join(", ", profiles.Where(p => selected.Contains(p.Id)).Select(p => p.Name));
        var pages = (state.Profiles ?? []).Where(p => selected.Contains(p.Id))
            .SelectMany(p => p.Pages ?? state.Pages).ToArray();
        var counts = $"페이지 {pages.Count(p => !p.IsGroup)}개 · 키 {pages.Sum(p => p.Keys.Count)}개";
        var prompt = target == null
            ? $"‘{names}’ 프로필을 삭제할까요?\n{counts}\n이 프로필로 전환하는 키는 다시 지정해야 합니다."
            : $"‘{names}’의 페이지를 ‘{profiles.First(p => p.Id == target).Name}’에 추가할까요?\n{counts}\n원래 프로필에는 빈 홈 페이지만 남고 앱 연결은 유지됩니다.";
        if (!ShowEditorDialog(() => MessageBox.Show(owner, prompt, "그뚠뎃 · 프로필 정리",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) ||
            !CanUseLayoutHistory()) return;
        WithFeedback(() => FinishOrganization(store.OrganizeProfiles(selected, target, expected),
            target == null ? $"프로필 {selected.Count}개를 삭제했어요" : $"프로필 {selected.Count}개의 페이지를 옮겼어요"));
    }

    private void ShowProfileBatch()
    {
        if (!CanSelectKeys || !FlushInspectorEdit() || state == null || Window.GetWindow(this) is not { } owner) return;
        var profiles = store.Profiles(state);
        var revision = store.ProfileRevision;
        var menu = new ContextMenu { PlacementTarget = ProfileBatch, Placement = PlacementMode.Bottom };
        HashSet<string> selected = [];
        var title = AddMenuItem(menu, "정리할 프로필 선택", () => {}, false);
        var lines = new List<MenuItem>();
        foreach (var (id, name) in profiles)
        {
            var item = new MenuItem { Header = name, IsCheckable = true, StaysOpenOnClick = true, Tag = id };
            AutomationProperties.SetAutomationId(item, "BatchProfile-" + id);
            menu.Items.Add(item);
            lines.Add(item);
        }
        menu.Items.Add(new Separator());
        var copy = AddMenuItem(menu, "선택 복사", () => CopyProfileSet(selected), icon: "\uE8C8");
        copy.InputGestureText = "Ctrl+C";
        var move = new MenuItem { Header = "페이지 이동", Icon = WidgetFlyout.Icon("\uE8AB") };
        menu.Items.Add(move);
        var delete = AddMenuItem(menu, "선택 삭제…", () => Commit(null), icon: "\uE74D");
        delete.InputGestureText = "Delete";
        foreach (var line in lines) line.Click += (_, _) => RefreshActions();
        void RefreshActions()
        {
            selected = lines.Where(item => item.IsChecked).Select(item => (string)item.Tag).ToHashSet();
            title.Header = selected.Count == 0 ? "정리할 프로필 선택" : $"{selected.Count}개 선택";
            copy.IsEnabled = selected.Count > 0;
            move.IsEnabled = delete.IsEnabled = selected.Count > 0 && selected.Count < profiles.Count;
            move.Items.Clear();
            foreach (var (id, name) in profiles.Where(p => !selected.Contains(p.Id)))
            {
                var destination = new MenuItem { Header = name };
                destination.Click += (_, _) => Commit(id);
                move.Items.Add(destination);
            }
        }
        void Commit(string? target)
        {
            if (CanSelectKeys) ConfirmProfileChanges(owner, profiles, selected, target, revision);
        }
        menu.PreviewKeyDown += (_, e) =>
        {
            bool remove = e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None && delete.IsEnabled;
            if (!remove && !(e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && copy.IsEnabled)) return;
            e.Handled = true;
            menu.IsOpen = false;
            if (remove) Commit(null);
            else CopyProfileSet(selected);
        };
        RefreshActions();
        WidgetFlyout.Attach(menu);
        ProfileBatch.ContextMenu = menu;
        menu.Closed += (_, _) => ProfileBatch.ClearValue(ContextMenuProperty);
        menu.IsOpen = true;
    }
}
