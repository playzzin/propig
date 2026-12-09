using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private sealed record RegisterAt(string Profile, string Page, int Revision, int Slot,
        Dictionary<int, GeuttunDeckKey> Keys, GeuttunDeckBatchKind Kind);
    private sealed record Confirmation(RegisterAt At, GeuttunDeckSlotChange[] Changes, bool ExistingBinding);
    public static readonly DependencyProperty DropHintProperty = DependencyProperty.RegisterAttached(
        "DropHint", typeof(string), typeof(GeuttunDeckView));
    public static void SetDropHint(DependencyObject element, string? value) => element.SetValue(DropHintProperty, value);
    public static string? GetDropHint(DependencyObject element) => element.GetValue(DropHintProperty) as string;

    private readonly Func<IDataObject?> readClipboard;
    private CancellationTokenSource? resolving;
    private Confirmation? confirmation;
    private Button? dropOver;
    private bool RegistrationInProgress => resolving != null || confirmation != null;
    private const string ClipboardHint = "파일·폴더·링크나 Ctrl+C 같은 단축키를 복사한 다음 등록할 키에서 Ctrl+V를 누르세요.";

    private void ConfigureRegistration()
    {
        ReplaceKey.Click += (_, _) =>
        {
            if (confirmation is not { } pending) return;
            HideConfirmation();
            CommitRegistration(pending.At, pending.Changes, pending.ExistingBinding);
            if (IsLoaded && current()) buttons[pending.At.Slot].Focus();
        };
        KeepKey.Click += (_, _) => CancelConfirmation();
        UndoRegistration.Click += (_, _) =>
        {
            ApplyLayoutHistory(redo: false);
            if (IsLoaded && current()) Focus();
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
                e.CanExecute = CanUseLayoutHistory() && store.HistoryLabel(state!, redo) != null;
                e.Handled = true;
            }));
        }
        BindHistory(ApplicationCommands.Undo, redo: false);
        BindHistory(ApplicationCommands.Redo, redo: true);
    }

    private void AddRegistrationMenu(ContextMenu menu, int slot)
    {
        var add = new MenuItem { Header = "직접 등록" };
        foreach (var (title, action) in new[] { ("파일 등록…", "file"), ("폴더 등록…", "folder"),
            ("앱·바로가기 등록…", "app"), ("웹 링크 등록…", "web") })
        {
            var item = new MenuItem { Header = title };
            AutomationProperties.SetName(item, title.TrimEnd('…'));
            item.Click += (_, _) => EditSlot(slot, action);
            add.Items.Add(item);
        }
        menu.Items.Add(add);
        AddMenuItem(menu, "키보드 단축키 기록…", () => EditSlot(slot, "hotkey"));
        if (Page?.Keys.ContainsKey(slot) == true)
            AddMenuItem(menu, "키 복사 (Ctrl+C)", () => CopyBinding(slot));
        AddMenuItem(menu, "붙여넣어 등록 (Ctrl+V)", () => _ = RegisterFrom(slot, readClipboard));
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
        if (ReferenceEquals(focus, this) || focus is Button button && buttons.Contains(button)) return true;
        var source = focus as DependencyObject;
        return InspectorOwnsInput(source) && InputAncestor<TextBox>(source) is not { IsReadOnly: false } &&
            InputAncestor<GeuttunDeckShortcutField>(source) == null;
    }

    private bool CanUseLayoutHistory() => IsLoaded && current() && state != null && !editorDialogOpen &&
        !launching && !RegistrationInProgress && dragging == null;

    private void WireRegistration(Button button, int slot)
    {
        bool Focused() => current() && IsLoaded && ReferenceEquals(Keyboard.FocusedElement, button);
        button.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) =>
        {
            if (Focused()) CopyBinding(slot);
            e.Handled = true;
        }, (_, e) => { e.CanExecute = Focused() && !launching && !RegistrationInProgress && Page?.Keys.ContainsKey(slot) == true; e.Handled = true; }));
        button.CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (_, e) =>
        {
            if (Focused()) _ = RegisterFrom(slot, readClipboard);
            e.Handled = true;
        }, (_, e) => { e.CanExecute = Focused() && !launching && !RegistrationInProgress; e.Handled = true; }));
        DragDropEffects Inspect(IDataObject data, DragDropEffects allowed, out bool swap)
        {
            swap = false;
            if (!current() || !IsLoaded || launching || RegistrationInProgress || Page == null) return DragDropEffects.None;
            try
            {
                if (data.GetDataPresent(DragFormat, false))
                {
                    swap = editing && dragging is { } item && item.PageId == Page.Id && state != null &&
                        item.Profile == store.ActiveProfile(state) && (allowed & DragDropEffects.Move) != 0;
                    return swap ? DragDropEffects.Move : DragDropEffects.None;
                }
                if (!GeuttunDeckDropData.Advertised(data)) return DragDropEffects.None;
                // External sources must never remove their original files on a successful registration.
                return (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;
            }
            catch (Exception error) when (RegistrationError(error)) { return DragDropEffects.None; }
        }
        void Over(object sender, DragEventArgs e)
        {
            e.Effects = Inspect(e.Data, e.AllowedEffects, out var swap);
            e.Handled = true;
            if (e.Effects == DragDropEffects.None) { ClearDropHint(); return; }
            var hint = swap ? "swap" : Page!.Keys.ContainsKey(slot) ? "occupied" : "add";
            if (ReferenceEquals(dropOver, button) && GetDropHint(button) == hint) return;
            ClearDropHint(); dropOver = button;
            SetDropHint(button, hint);
            AutomationProperties.SetItemStatus(button, swap ? "키 자리 바꾸기" : "여기에 놓아 등록");
        }
        button.PreviewDragEnter += Over;
        button.PreviewDragOver += Over;
        button.PreviewDragLeave += (_, _) => { if (ReferenceEquals(dropOver, button)) ClearDropHint(); };
        button.PreviewDrop += (_, e) =>
        {
            e.Effects = Inspect(e.Data, e.AllowedEffects, out var swap);
            e.Handled = true;
            ClearDropHint();
            if (e.Effects == DragDropEffects.None) return;
            if (swap && dragging is { } source)
            {
                var generation = revision;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (generation == revision) Swap(source, slot);
                }, DispatcherPriority.Background);
            }
            else _ = RegisterFrom(slot, () => e.Data, GeuttunDeckBatchKind.Registration); // Capture strings before OLE Drop returns.
        };
    }

    private void ClearDropHint()
    {
        if (dropOver != null) { SetDropHint(dropOver, null); AutomationProperties.SetItemStatus(dropOver, ""); dropOver = null; }
    }

    private bool SameRegistration(RegisterAt at) => IsLoaded && current() && state != null &&
        at.Revision == revision && store.ActiveProfile(state) == at.Profile && Page?.Id == at.Page;

    internal async Task RegisterFrom(int slot, Func<IDataObject?> source, GeuttunDeckBatchKind kind = GeuttunDeckBatchKind.Paste)
    {
        if (!IsLoaded || !current() || Page is not { } page || state == null || slot < 0 || slot >= buttons.Count) return;
        if (launching || RegistrationInProgress)
        {
            Say(confirmation != null ? "! 교체 또는 취소를 먼저 선택하세요." : "! 진행 중인 작업을 마친 뒤 다시 놓아 주세요.", warning: true);
            return;
        }
        var at = new RegisterAt(store.ActiveProfile(state), page.Id, revision, slot, new(page.Keys), kind);
        using var pending = new CancellationTokenSource();
        resolving = pending;
        try
        {
            var data = source();
            if (data == null) throw new ArgumentException(ClipboardHint);
            if (data.GetDataPresent(BindingFormat, false))
            {
                OfferCopiedBinding(at, data);
                return;
            }
            var entries = GeuttunDeckDropData.Capture(data);
            if (!SameRegistration(at)) return;
            Say("… 등록할 키 확인 중");
            var keys = await ResolveEntries(entries, pending.Token);
            if (!SameRegistration(at) || pending.IsCancellationRequested) return;
            var changes = GeuttunDeckDropData.Plan(keys, entries.Length > 1, slot, buttons.Count, at.Keys);
            OfferRegistration(at, changes);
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

    private void OfferRegistration(RegisterAt at, GeuttunDeckSlotChange[] changes, bool existingBinding = false)
    {
        if (!SameRegistration(at)) return;
        if (changes is [{ Expected: { } old, Value: { } replacement }])
        {
            if (old == replacement) { Say("이미 같은 키가 등록되어 있습니다."); return; }
            confirmation = new(at, changes, existingBinding);
            var purpose = replacement.Action == "reveal" ? " (파일 위치 열기)" : "";
            ReplacementText.Text = $"{SlotName(at.Slot)}를 교체할까요?  ‘{old.Title}’ → ‘{replacement.Title}’{purpose}";
            RegistrationPrompt.Visibility = Visibility.Visible;
            AutomationProperties.SetName(ReplacementText, ReplacementText.Text);
            UIElementAutomationPeer.FromElement(ReplacementText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            KeepKey.Focus(); // Enter cannot inadvertently confirm a replacement.
            Say("기존 키는 교체를 선택할 때까지 유지됩니다.");
            return;
        }
        CommitRegistration(at, changes, existingBinding);
    }

    private void CommitRegistration(RegisterAt at, GeuttunDeckSlotChange[] changes, bool existingBinding)
    {
        if (!SameRegistration(at)) return;
        try
        {
            state = store.ApplySlotChanges(at.Profile, at.Page, changes, restoring: existingBinding, kind: at.Kind);
            Display();
            var locations = changes.Count(c => c.Value?.Action == "reveal");
            var feedback = changes.Length == 1 ? $"✓ {SlotName(changes[0].Slot)}에 ‘{changes[0].Value!.Title}’ 등록" : $"✓ 빈 키 {changes.Length}개에 등록했습니다.";
            if (locations > 0) feedback += changes.Length == 1 ? " · 파일 위치 열기" : $" · 파일 위치 열기 {locations}개";
            Say(feedback);
        }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
    }

    private void ApplyLayoutHistory(bool redo)
    {
        if (!CanUseLayoutHistory() || store.HistoryLabel(state!, redo) == null) return;
        var panelHadFocus = InspectorHost.IsKeyboardFocusWithin;
        if (!ResolveUnsavedDraft() || !CanUseLayoutHistory()) return;
        if (store.HistoryLabel(state!, redo) == null)
        {
            if (redo) Say("새 변경을 저장했습니다. 다시 실행할 작업이 없습니다.");
            return;
        }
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

    private void HideConfirmation() { confirmation = null; RegistrationPrompt.Visibility = Visibility.Collapsed; }
    private void CancelConfirmation()
    {
        var at = confirmation?.At;
        HideConfirmation();
        if (at != null && SameRegistration(at)) { Say("기존 키를 유지했습니다."); buttons[at.Slot].Focus(); }
    }

    private void RefreshRegistration()
    {
        if (copiedBinding != null && (state == null || copiedBinding.Profile != store.ActiveProfile(state))) copiedBinding = null;
        ClearDropHint(); resolving?.Cancel(); resolving = null; HideConfirmation();
        var label = state == null ? null : store.HistoryLabel(state, registrationOnly: true);
        UndoRegistration.Visibility = label != null ? Visibility.Visible : Visibility.Collapsed;
        UndoRegistration.ToolTip = label == null ? null : $"등록 취소 (Ctrl+Z) · {label}";
        AutomationProperties.SetHelpText(UndoRegistration, label ?? "");
        PaintHistoryButton(InspectorUndo, redo: false, "실행 취소 (Ctrl+Z)");
        PaintHistoryButton(InspectorRedo, redo: true, "다시 실행 (Ctrl+Y)");
        if (IsLoaded && current() && store.TakeSnapshotWarning())
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (IsLoaded && current()) Say("! 자동 배치 백업을 만들 수 없습니다.", warning: true);
            });
    }

    private void PaintHistoryButton(Button button, bool redo, string shortcut)
    {
        var label = state == null ? null : store.HistoryLabel(state, redo);
        button.IsEnabled = label != null;
        button.ToolTip = label == null ? null : $"{shortcut} · {label}";
        AutomationProperties.SetHelpText(button, label ?? "");
    }

    private void EndRegistrationSession() { copiedBinding = null; RefreshRegistration(); }
}
