using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CatalogActionId = ProPig.Habits.GeuttunDeckCatalogDrag.ActionId;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private sealed record RegisterAt(string Profile, string Page, int Revision, int Slot,
        Dictionary<int, GeuttunDeckKey> Keys, GeuttunDeckBatchKind Kind);
    private sealed record CatalogDrag(RegisterAt At, CatalogActionId Id)
    {
        internal RegisterAt? Destination { get; set; }
    }

    private enum DropSource { External, Swap, Catalog, Launcher }

    public static readonly DependencyProperty DropCaptionProperty = DependencyProperty.RegisterAttached(
        "DropCaption", typeof(string), typeof(GeuttunDeckView));
    public static string? GetDropCaption(DependencyObject element) => element.GetValue(DropCaptionProperty) as string;
    public static void SetDropCaption(DependencyObject element, string? value) => element.SetValue(DropCaptionProperty, value);

    public static readonly DependencyProperty DropHintProperty = DependencyProperty.RegisterAttached(
        "DropHint", typeof(string), typeof(GeuttunDeckView));
    public static void SetDropHint(DependencyObject element, string? value) => element.SetValue(DropHintProperty, value);
    public static string? GetDropHint(DependencyObject element) => element.GetValue(DropHintProperty) as string;

    public static readonly DependencyProperty InsertionLineProperty = DependencyProperty.RegisterAttached(
        "InsertionLine", typeof(Thickness), typeof(GeuttunDeckView), new PropertyMetadata(new Thickness(2)));
    public static Thickness GetInsertionLine(DependencyObject element) => (Thickness)element.GetValue(InsertionLineProperty);

    private readonly Func<IDataObject?> readClipboard;
    private CancellationTokenSource? resolving;
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private GeuttunDeckHistory.Entry? noticeEntry;
    private Button? dropOver;
    private CatalogDrag? catalogDrag;
    private bool RegistrationInProgress => resolving != null;
    private const string ClipboardHint = "파일·폴더·링크나 Ctrl+C 같은 단축키를 복사한 다음 등록할 키에서 Ctrl+V를 누르세요.";

    private void ConfigureRegistration()
    {
        noticeTimer.Tick += (_, _) => HideLayoutNotice();
        UndoNotice.Click += (_, _) =>
        {
            if (widgetNotice != null)
            {
                if (!InWidgetSettings || !ReferenceEquals(widgetUndo.LastOrDefault(), widgetNotice)) HideLayoutNotice();
                else ApplyWidgetHistory(redo: false);
                if (InWidgetSettings) FocusInspectorDeck();
                return;
            }
            if (!FlushInspectorEdit() || state == null || noticeEntry == null ||
                !ReferenceEquals(store.HistoryEntry(state), noticeEntry)) { HideLayoutNotice(); return; }
            ApplyLayoutHistory(redo: false);
            if (IsLoaded && current()) FocusInspectorDeck();
        };

        Focusable = true;
        IsTabStop = false;
        void BindHistory(RoutedCommand command, bool redo)
        {
            CommandBindings.Add(new CommandBinding(command, (_, e) =>
            {
                if (!HistoryKeyFocus()) return;
                ApplyLayoutHistory(redo);
                e.Handled = true;
            }, (_, e) =>
            {
                if (!HistoryKeyFocus()) return;
                e.CanExecute = CanUseLayoutHistory() && EditHistoryLabel(redo) != null;
                e.Handled = true;
            }));
        }
        BindHistory(ApplicationCommands.Undo, redo: false);
        BindHistory(ApplicationCommands.Redo, redo: true);
    }

    private void AddRegistrationMenu(ContextMenu menu, int slot)
    {
        var add = new MenuItem { Header = "직접 등록", Icon = WidgetFlyout.Icon("\uE710") };
        foreach (var (title, action) in new[] { ("파일 등록…", "file"), ("폴더 등록…", "folder"),
            ("앱 열기", "app"), ("웹 열기", "web") })
        {
            var item = new MenuItem { Header = title };
            AutomationProperties.SetName(item, title.TrimEnd('…'));
            item.Click += (_, _) => EditSlot(slot, action);
            add.Items.Add(item);
        }
        menu.Items.Add(add);
        AddMenuItem(menu, "단축키", () => EditSlot(slot, "hotkey"), icon: "\uE765");
        if (Page?.Keys.ContainsKey(slot) == true)
            AddMenuItem(menu, "키 복사 (Ctrl+C)", () => CopyBinding(slot), icon: "\uE8C8");
        AddMenuItem(menu, "붙여넣어 등록 (Ctrl+V)", () => _ = RegisterFrom(slot, readClipboard), icon: "\uE77F");
        menu.Items.Add(new Separator());
    }

    private bool HandleLayoutHistoryKey(KeyEventArgs e)
    {
        var ime = e.Key == Key.ImeProcessed;
        var key = ime ? e.ImeProcessedKey : e.Key;
        var mods = Keyboard.Modifiers;
        var redo = key == Key.Y && mods == ModifierKeys.Control ||
            key == Key.Z && mods == (ModifierKeys.Control | ModifierKeys.Shift);
        if ((!redo && (key != Key.Z || mods != ModifierKeys.Control)) || !HistoryKeyFocus()) return false;
        e.Handled = true;
        if (!ime) ApplyLayoutHistory(redo);
        return true;
    }

    private bool HistoryKeyFocus()
    {
        var focus = Keyboard.FocusedElement;
        // Following a key to another page and returning via a tab should not lose the last
        // edit. Open pickers and text inputs retain their own keyboard handling.
        if (XlPager.IsKeyboardFocusWithin && !IsXLDropDownOpen && !InWidgetSettings &&
            (PageChips.IsKeyboardFocusWithin || focus == Previous || focus == Next || focus == Pages)) return true;
        if (ReferenceEquals(focus, this) || ProfileTools.IsKeyboardFocusWithin || ProfileChips.IsKeyboardFocusWithin ||
            EditActions.IsKeyboardFocusWithin || focus is Button button && buttons.Contains(button)) return true;
        var source = focus as DependencyObject;
        if (InWidgetSettings && (WidgetCatalog.IsKeyboardFocusWithin || WidgetMode.IsKeyboardFocused) && !WidgetChoices.IsDropDownOpen) return true;
        return InspectorOwnsInput(source) && InputAncestor<TextBox>(source) is not { IsReadOnly: false, IsUndoEnabled: true } &&
            InputAncestor<GeuttunDeckShortcutField>(source) == null;
    }

    private bool CanUseLayoutHistory() => IsLoaded && current() && state != null && !editorDialogOpen &&
        !launching && !RegistrationInProgress && dragging == null;

    private void WireRegistration(Button button, int slot)
    {
        // WPF does not focus a button on a right click. Esc must not leave Delete
        // targeting a previously focused shortcut when the menu is dismissed.
        button.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (!e.Handled && !editing && !InWidgetSettings && CanUseLayoutHistory()) button.Focus();
        };
        bool Focused() => current() && IsLoaded && ReferenceEquals(Keyboard.FocusedElement, button);
        // WPF's default Copy and Paste gestures don't match Key.ImeProcessed.
        // Never reinterpret composition events from a text field or shortcut recorder.
        button.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || !Focused() || e.Key != Key.ImeProcessed || Keyboard.Modifiers != ModifierKeys.Control ||
                e.ImeProcessedKey is not (Key.C or Key.V)) return;
            var command = e.ImeProcessedKey == Key.C ? ApplicationCommands.Copy : ApplicationCommands.Paste;
            e.Handled = true;
            if (!e.IsRepeat && command.CanExecute(null, button)) command.Execute(null, button);
        };
        button.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) =>
        {
            if (Focused()) CopyBinding(slot);
            e.Handled = true;
        }, (_, e) => { e.CanExecute = Focused() && !launching && !RegistrationInProgress && Page?.Keys.ContainsKey(slot) == true; e.Handled = true; }));
        button.CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (_, e) =>
        {
            if (Focused()) _ = RegisterFrom(slot, readClipboard);
            e.Handled = true;
        }, (_, e) => { e.CanExecute = Focused() && !launching && !RegistrationInProgress && !IsBackSlot(slot); e.Handled = true; }));
        DragDropEffects Inspect(IDataObject data, DragDropEffects allowed, DragDropKeyStates modifiers, out DropSource source)
        {
            source = DropSource.External;
            if (!current() || !IsLoaded || launching || RegistrationInProgress || Page == null || IsBackSlot(slot)) return DragDropEffects.None;
            try
            {
                if (data.GetDataPresent(DragFormat, false))
                {
                    source = DropSource.Swap;
                    if (!CanDropKey(data, slot)) return DragDropEffects.None;
                    if (modifiers.HasFlag(DragDropKeyStates.ControlKey))
                        return !Page.Keys.ContainsKey(slot) && dragging?.Origin.Key.Action != "group"
                            ? allowed & DragDropEffects.Copy : DragDropEffects.None;
                    return allowed & DragDropEffects.Move;
                }
                if (catalogDrag is { } catalog && data.GetDataPresent(GeuttunDeckCatalogDrag.Format, false))
                {
                    source = DropSource.Catalog;
                    return CanPlaceCatalogAction() && SameRegistration(catalog.At) &&
                        (catalog.Id.Action != "group" || Page is { IsGroup: false } && Page.Keys.GetValueOrDefault(slot)?.Action != "group") &&
                        GeuttunDeckCatalogDrag.Matches(data, catalog.Id)
                        ? allowed & DragDropEffects.Copy : DragDropEffects.None;
                }
                if (!InWidgetSettings && !editorDialogOpen && !Page.Keys.ContainsKey(slot) &&
                    ProgramDrag<GeuttunDeckKey>.Match(data, store.LinkedLauncher))
                {
                    source = DropSource.Launcher;
                    return allowed & DragDropEffects.Copy;
                }
                if (!GeuttunDeckDropData.Advertised(data)) return DragDropEffects.None;
                // External sources must never remove their original files on a successful registration.
                return (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;
            }
            catch (Exception error) when (RegistrationError(error)) { return DragDropEffects.None; }
        }
        void Over(object sender, DragEventArgs e)
        {
            e.Effects = Inspect(e.Data, e.AllowedEffects, e.KeyStates, out var source);
            e.Handled = true;
            if (e.Effects == DragDropEffects.None) { CancelKeyHover(); ClearDropHint(); return; }
            if (source == DropSource.Swap)
            {
                if (e.Effects == DragDropEffects.Copy)
                {
                    CancelKeyHover();
                    PaintDropHint(button, "add", $"{slot + 1}번 복사", $"{slot + 1}번 복사");
                    return;
                }
                if (!editing) { PreviewRunDrop(button, slot, e); return; }
                ConsiderKeyHover(button, slot);
                if (ReadyToGroup(slot)) PaintDropHint(button, "group", "놓으면 키 폴더 만들기");
                else if (dragging?.Group == Page?.Id) PaintDropHint(button, "add", "키 폴더에 놓기");
                else PaintDropHint(button, "swap", "키 자리 바꾸기");
                return;
            }
            bool occupied = Page!.Keys.ContainsKey(slot);
            if (source == DropSource.Launcher) PaintDropHint(button, "add", "런처에서 복사", $"{slot + 1}번 복사");
            else if (source == DropSource.External)
            {
                var label = occupied ? $"{slot + 1}번 교체" : $"{slot + 1}번 등록";
                PaintDropHint(button, occupied ? "occupied" : "add", label, label);
            }
            else if (occupied) PaintDropHint(button, "occupied", "놓으면 키 변경");
            else PaintDropHint(button, "add", "여기에 놓아 등록");
        }
        button.PreviewDragEnter += Over;
        button.PreviewDragOver += Over;
        button.PreviewDragLeave += (_, _) =>
        {
            if (keyHover?.Slot == slot && keyHover.Page == Page?.Id) CancelKeyHover();
            if (ReferenceEquals(dropOver, button)) ClearDropHint();
        };
        button.PreviewDrop += (_, e) =>
        {
            e.Effects = Inspect(e.Data, e.AllowedEffects, e.KeyStates, out var kind);
            e.Handled = true;
            ClearDropHint();
            if (e.Effects == DragDropEffects.None) return;
            if (kind == DropSource.Swap && dragging is { } source)
                source.Drop = new(RegistrationAt(slot, GeuttunDeckBatchKind.Edit), Page!.Keys.GetValueOrDefault(slot),
                    ReadyToGroup(slot), e.Effects == DragDropEffects.Copy, InsertionEdge(button, slot, e));
            else if (kind == DropSource.Catalog && catalogDrag is { } catalog)
                catalog.Destination = catalog.At with { Slot = slot };
            else if (kind == DropSource.Launcher)
            {
                var at = RegistrationAt(slot, GeuttunDeckBatchKind.Paste);
                try
                {
                    if (!ProgramDrag<GeuttunDeckKey>.Match(e.Data, store.LinkedLauncher, key =>
                    {
                        if (!CanUseLayoutHistory() || !SameRegistration(at) || !FlushInspectorEdit() || !SameRegistration(at)) return;
                        if (OfferRegistration(at, [new(slot, null, key)], label: "런처에서 복사")) FollowPlacedKey(slot);
                    })) e.Effects = DragDropEffects.None;
                }
                catch (Exception error) when (RegistrationError(error)) { e.Effects = DragDropEffects.None; }
            }
            else
            {
                // Capture strings before OLE Drop returns. One photo on a vacant key may also be saved for reuse.
                try
                {
                    if (!OfferDroppedPicture(slot, e.Data))
                        _ = RegisterFrom(slot, () => e.Data, GeuttunDeckBatchKind.Registration);
                }
                catch (Exception error) when (RegistrationError(error)) { e.Effects = DragDropEffects.None; }
            }
        };
    }

    private void PaintDropHint(Button button, string hint, string message, string? caption = null)
    {
        caption ??= hint == "occupied" ? "↳" : "+";
        if (ReferenceEquals(dropOver, button) && GetDropHint(button) == hint && GetDropCaption(button) == caption) return;
        ClearDropHint();
        dropOver = button;
        SetDropCaption(button, caption);
        SetDropHint(button, hint);
        AutomationProperties.SetItemStatus(button, message);
    }

    private void ClearDropHint()
    {
        if (dropOver == null) return;
        SetDropHint(dropOver, null);
        dropOver.ClearValue(InsertionLineProperty);
        dropOver.ClearValue(DropCaptionProperty);
        AutomationProperties.SetItemStatus(dropOver, "");
        dropOver = null;
    }

    private bool SameRegistrationLocation(RegisterAt at) => IsLoaded && current() && state != null &&
        store.ActiveProfile(state) == at.Profile && Page?.Id == at.Page;

    private bool SameRegistration(RegisterAt at) => at.Revision == revision && SameRegistrationLocation(at);

    internal static GeuttunDeckView? CatalogInspectorFor(DependencyObject source) => InputAncestor<GeuttunDeckView>(source);

    internal bool CanPlaceCatalogAction() => editing && IsLoaded && current() && state != null && Page != null &&
        !launching && !RegistrationInProgress && dragging == null && !editorDialogOpen;

    private RegisterAt RegistrationAt(int slot, GeuttunDeckBatchKind kind) =>
        new(store.ActiveProfile(state!), Page!.Id, revision, slot, new(Page.Keys), kind);

    internal void DragCatalogAction(CatalogActionId id, Func<IDataObject, DragDropEffects> drag)
    {
        if (catalogDrag != null || !CanPlaceCatalogAction() || !FlushInspectorEdit()) return;
        var session = new CatalogDrag(RegistrationAt(0, GeuttunDeckBatchKind.Registration), id);
        var data = GeuttunDeckCatalogDrag.CreateData(id);
        catalogDrag = session;
        try
        {
            // Apply only after OLE finishes delivering the drop.
            if (drag(data) == DragDropEffects.Copy && session.Destination is { } at) QueueCatalogPlacement(at, id);
        }
        catch (Exception error) when (RegistrationError(error))
        {
            if (SameRegistration(session.At)) Say("! " + ErrorText(error), warning: true);
        }
        finally
        {
            catalogDrag = null;
            ClearDropHint();
        }
    }

    internal void ApplyCatalogToSelection(CatalogActionId id)
    {
        if (catalogDrag != null || !CanPlaceCatalogAction() || !FlushInspectorEdit()) return;
        if (SelectedInspectorKey()?.Tag is int slot)
            QueueCatalogPlacement(RegistrationAt(slot, GeuttunDeckBatchKind.Registration), id);
    }

    private void QueueCatalogPlacement(RegisterAt at, CatalogActionId id) =>
        _ = Dispatcher.InvokeAsync(() => PlaceCatalogAction(at, id), DispatcherPriority.Background);

    private void PlaceCatalogAction(RegisterAt at, CatalogActionId id)
    {
        if (!CanPlaceCatalogAction() || !SameRegistration(at)) return;
        try
        {
            var latest = store.Read();
            var expected = at.Keys.GetValueOrDefault(at.Slot);
            if (store.ActiveProfile(latest) != at.Profile || latest.ActivePageId != at.Page ||
                latest.Pages.Single(page => page.Id == at.Page).Keys.GetValueOrDefault(at.Slot) != expected)
                throw new InvalidOperationException("현재 배치가 바뀌었습니다. 놓을 키를 다시 선택해 주세요.");

            if (id is { Action: "group", Target: null })
            {
                if (expected?.Action != "group") CreateGroupAt(at.Slot);
                return;
            }
            var placement = GeuttunDeckEditor.FindCatalogPlacement(id, latest.Pages);
            if (placement == null)
            {
                state = latest;
                Display();
                Say("이 동작의 대상이 없습니다. 목록을 새로 고쳤습니다.", warning: true);
            }
            else if (placement.Key is { } key) OfferRegistration(at, [new(at.Slot, expected, key)]);
            else EditSlot(at.Slot, id.Action, focusName: true, replaceExisting: true);
        }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
    }

    internal async Task RegisterFrom(int slot, Func<IDataObject?> source, GeuttunDeckBatchKind kind = GeuttunDeckBatchKind.Paste)
    {
        if (!IsLoaded || !current() || Page == null || state == null || slot < 0 || slot >= buttons.Count || editorDialogOpen || IsBackSlot(slot)) return;
        if (launching || RegistrationInProgress)
        {
            Say("! 진행 중인 작업을 마친 뒤 다시 놓아 주세요.", warning: true);
            return;
        }
        if (!FlushInspectorEdit() || state == null || Page == null) return;
        var at = RegistrationAt(slot, kind);
        using var pending = new CancellationTokenSource();
        resolving = pending;
        try
        {
            var data = source();
            if (data == null) throw new ArgumentException(ClipboardHint);
            if (data.GetDataPresent(ProfileFormat, false))
            {
                resolving = null;
                PasteProfiles(data);
                return;
            }
            if (data.GetDataPresent(BindingFormat, false))
            {
                OfferCopiedBinding(at, data);
                return;
            }
            if (data.GetDataPresent(ProgramTransfer.LauncherFormat, false))
            {
                if (at.Keys.ContainsKey(slot)) throw new ArgumentException("비어 있는 키에 붙여넣어 주세요.");
                var key = ProgramTransfer.Resolve(data, ProgramTransfer.LauncherFormat, store.LinkedLauncher).Key();
                if (SameRegistration(at)) OfferRegistration(at, [new(slot, null, key)], label: "런처에서 복사");
                return;
            }
            var entries = GeuttunDeckDropData.Capture(data, buttons.Count);
            if (!SameRegistration(at)) return;
            Say("… 등록할 키 확인 중");
            var keys = await ResolveEntries(entries, pending.Token);
            if (!SameRegistration(at) || pending.IsCancellationRequested) return;
            var changes = GeuttunDeckDropData.Plan(keys, entries.Length > 1, slot, buttons.Count, at.Keys, Page?.Unavailable ?? 0);
            if (OfferRegistration(at, changes) && kind == GeuttunDeckBatchKind.Registration)
                FollowPlacedKey(changes[0].Slot);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception error) when (RegistrationError(error))
        {
            if (SameRegistration(at))
                Say("! " + (error is ExternalException ? "드롭 또는 클립보드 데이터를 읽지 못했습니다. 다시 복사해 주세요." : ErrorText(error)), warning: true);
        }
        finally { if (ReferenceEquals(resolving, pending)) resolving = null; }
    }

    private static Task<GeuttunDeckKey[]> ResolveEntries(GeuttunDeckDropData.Entry[] entries, CancellationToken cancel)
    {
        // Shell links may require an STA. No WPF or clipboard object is passed to this short-lived worker.
        var result = new TaskCompletionSource<GeuttunDeckKey[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                var keys = new List<GeuttunDeckKey>(entries.Length);
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var urls = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entries)
                {
                    cancel.ThrowIfCancellationRequested();
                    var key = entry.IsPath ? GeuttunDeckDropTargets.FromPath(entry.Value) : GeuttunDeckDropTargets.FromText(entry.Value);
                    var fresh = key.Action == "web" ? urls.Add(new Uri(key.Target).AbsoluteUri) : paths.Add(key.Action + "\n" + key.Target);
                    if (fresh) keys.Add(key);
                }
                result.TrySetResult(keys.ToArray());
            }
            catch (OperationCanceledException) { result.TrySetCanceled(cancel); }
            catch (Exception error) { result.TrySetException(error); }
        }) { IsBackground = true, Name = "XL key registration" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return result.Task;
    }

    private bool OfferRegistration(RegisterAt at, GeuttunDeckSlotChange[] changes, bool existingBinding = false, string? label = null,
        IReadOnlyList<GeuttunDeckPage>? addedGroups = null)
    {
        if (!SameRegistration(at)) return false;
        if (changes.All(change => change.Expected == change.Value))
        {
            Say("이미 같은 키가 등록되어 있습니다.");
            return false;
        }
        var before = state;
        if (!CommitSlotChanges(at, changes, restoring: existingBinding, label: label, addedGroups: addedGroups)) return false;
        if (at.Kind == GeuttunDeckBatchKind.Paste && editing && (pickingKeys || selectedSlots.Count > 0))
        {
            // Never leave Delete targeting the original checked keys after pasting elsewhere.
            pickingKeys = false;
            FollowPlacedKey(changes[0].Slot);
        }
        var locations = changes.Count(c => c.Value?.Action == "reveal");
        var feedback = changes.Length == 1
            ? $"{SlotName(changes[0].Slot)}를 {(changes[0].Expected == null ? "등록했어요" : "바꿨어요")}"
            : $"키 {changes.Length}개를 {(at.Kind == GeuttunDeckBatchKind.Paste ? "붙여넣었어요" : "등록했어요")}";
        if (locations > 0) feedback += changes.Length == 1 ? " · 파일 위치 열기" : $" · 파일 위치 열기 {locations}개";
        ShowLayoutNotice(RemovedGroupsNotice(before, state) ?? feedback);
        return true;
    }

    private bool CommitSlotChanges(RegisterAt at, GeuttunDeckSlotChange[] changes, bool restoring, string? label = null,
        IReadOnlyList<GeuttunDeckPage>? addedGroups = null)
    {
        if (!SameRegistration(at)) return false;
        try
        {
            state = store.ApplySlotChanges(at.Profile, at.Page, changes, restoring, at.Kind, label, addedGroups: addedGroups);
            if (!restoring && at.Kind is GeuttunDeckBatchKind.Registration or GeuttunDeckBatchKind.Paste)
                foreach (var change in changes) WebLogos?.Register(change.Value, change.Expected);
            moving = null;
            Display();
            if (!changes.Any(change => Page!.Keys.GetValueOrDefault(change.Slot) != change.Expected)) return false;
            Say("", announce: false);
            return true;
        }
        catch (Exception error) when (RegistrationError(error))
        {
            moving = null;
            RefreshAfterConflict(error);
            return false;
        }
    }

    private void ApplyLayoutHistory(bool redo)
    {
        if (!CanUseLayoutHistory()) return;
        if (InWidgetSettings)
        {
            ApplyWidgetHistory(redo);
            return;
        }
        var panelHadFocus = InspectorHost.IsKeyboardFocusWithin;
        if (!FlushInspectorEdit() || !CanUseLayoutHistory() || store.HistoryLabel(state!, redo) == null) return;
        try
        {
            if (store.ApplyHistory(redo, state) is not { } change) return;
            state = change.State;
            moving = null;
            Display();
            Say($"✓ {change.Label} · {(redo ? "다시 실행했습니다." : "되돌렸습니다.")}");
            if (panelHadFocus && !InspectorHost.IsKeyboardFocusWithin && !InspectorHost.Focus()) FocusInspectorDeck();
        }
        catch (Exception error) when (RegistrationError(error))
        {
            moving = null;
            RefreshAfterConflict(error);
        }
    }

    private void RefreshAfterConflict(Exception error)
    {
        try { state = store.Read(); Display(); }
        catch (Exception readError) when (RegistrationError(readError)) { state = null; Display(); }
        Say("! " + ErrorText(error), warning: true);
    }

    private static bool RegistrationError(Exception error) => ExpectedError(error) || error is ExternalException or System.Security.SecurityException;

    private void ShowLayoutNotice(string message)
    {
        if (state == null || store.HistoryEntry(state) is not { } entry) return;
        noticeEntry = entry;
        ShowUndoNotice(message, entry.Label);
    }

    private void ShowUndoNotice(string message, string label)
    {
        (Window.GetWindow(this) as ProPigWindow)?.ReactToEdit(false);
        LayoutNoticeText.Text = message + " ·";
        LayoutNoticeText.ToolTip = message;
        UndoNotice.ToolTip = $"실행 취소 (Ctrl+Z) · {label}";
        AutomationProperties.SetHelpText(UndoNotice, label);
        LayoutNotice.Visibility = Visibility.Visible;
        SyncFooter();
        UIElementAutomationPeer.CreatePeerForElement(LayoutNoticeText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    private void HideLayoutNotice()
    {
        noticeTimer.Stop();
        noticeEntry = null;
        widgetNotice = null;
        LayoutNotice.Visibility = Visibility.Collapsed;
        SyncFooter();
    }

    private void RefreshRegistration()
    {
        if (state == null || copiedBinding is { } source && !store.Profiles(state).Any(p => p.Id == source.Profile) ||
            copiedBinding?.Cut is { } cut && !store.SourceKeyMatches(state, cut.Profile, cut.PageId, cut.Slot, cut.Key))
            copiedBinding = null;
        ClearDropHint();
        resolving?.Cancel();
        resolving = null;
        if (noticeEntry != null && (state == null || !ReferenceEquals(noticeEntry, store.HistoryEntry(state)))) HideLayoutNotice();
        SyncHistoryButtons();
        if (IsLoaded && current() && store.TakeSnapshotWarning())
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (IsLoaded && current()) Say("! 자동 배치 백업을 만들 수 없습니다.", warning: true);
            });
    }

    private void SyncHistoryButtons()
    {
        PaintHistoryButton(InspectorUndo, redo: false, "실행 취소 (Ctrl+Z)");
        PaintHistoryButton(InspectorRedo, redo: true, "다시 실행 (Ctrl+Y)");
    }

    private string? EditHistoryLabel(bool redo) => InWidgetSettings
        ? (redo ? widgetRedo : widgetUndo).LastOrDefault()?.Message
        : state == null ? null : store.HistoryLabel(state, redo);

    private void PaintHistoryButton(Button button, bool redo, string shortcut)
    {
        var label = EditHistoryLabel(redo);
        button.IsEnabled = label != null;
        button.ToolTip = label == null ? shortcut : $"{shortcut} · {label}";
        AutomationProperties.SetHelpText(button, label ?? "");
    }

    private void EndRegistrationSession()
    {
        copiedProfiles = null;
        copiedBinding = null;
        HideLayoutNotice();
        RefreshRegistration();
    }
}
