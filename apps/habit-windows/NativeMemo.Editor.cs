using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class NativeMemo
{
    private static readonly TimeSpan EditSaveDelay = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan CompositionCheckpointDelay = TimeSpan.FromMilliseconds(350);
    private readonly DispatcherTimer saveTimer = new();
    private readonly TextBox editor = Input("메모 내용");
    private readonly WrapPanel recoveryButtons = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel compositionRecovery = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock saveStatus = Label("");
    private readonly TextBlock errorStatus = Label("", "HabitText");
    private LocalMemo? previous, draft;
    private MemoComposition? savedComposition, reviewComposition;
    private ComboBox? palette;
    private Border? editorFrame;
    private Button? archiveButton, recoveryToggle;
    private bool composing, completingComposition, creating, confirming, failed, recoveryOpen, refreshingEditor;
    private bool accountPending, accountHasCopy, accountReadOnly, accountMissing, accountRetained;
    private int compositionRevision;
    internal bool InputInProgress => composing || completingComposition;

    private void BuildEditor(LocalMemo? note, MemoComposition? recovery)
    {
        if (note is { IsChecklist: true, NeedsReview: false } ||
            note?.IsArchived == true && account == null || note == null && target?.Creation != true && recovery == null)
        {
            ShowEditorMessage(note?.IsChecklist == true ? "체크리스트는 메모장 전체에서 편집할 수 있어요." :
                note?.IsArchived == true ? "메모를 보관했어요." : "이 PC에 이 메모의 사본이 없습니다.");
            if (note != null) PublishState(Split(note.Content).Title, note.NeedsReview);
            return;
        }

        creating = note == null;
        previous = draft = note ?? NewMemo(target!.Id);
        savedComposition = reviewComposition = recovery;
        accountReadOnly = account != null && (note?.IsArchived == true || note?.IsChecklist == true || accountRetained);
        var panel = new DockPanel();
        var header = new WrapPanel { Children = { ActionButton("목록", openList) } };
        var colors = new ComboBox { MinWidth = 75, Margin = new Thickness(0, 0, 4, 3) };
        colors.SetResourceReference(StyleProperty, "WidgetAppearancePicker");
        AutomationProperties.SetName(colors, "메모 색상");
        // Colours are categories: show their current names, keep the colour as the value.
        foreach (var (id, (label, _)) in Colors)
            colors.Items.Add(new ComboBoxItem { Content = categories.NameOf(id), Tag = id, ToolTip = label });
        colors.SelectedItem = colors.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, draft.Color));
        colors.SelectionChanged += (_, _) =>
        {
            if (draft == null || colors.SelectedItem is not ComboBoxItem { Tag: string color } || color == draft.Color) return;
            draft = draft with { Color = color };
            if (editorFrame != null) editorFrame.BorderBrush = Swatch(color);
            QueueSave();
        };
        palette = colors;
        categories.Changed -= OnCategoriesChanged;
        categories.Changed += OnCategoriesChanged;
        header.Children.Add(colors);
        var confirm = new StackPanel { Visibility = Visibility.Collapsed };
        archiveButton = ActionButton("보관", () =>
        {
            confirming = true;
            confirm.Visibility = Visibility.Visible;
            editor.IsReadOnly = true;
            confirm.Children.OfType<WrapPanel>().Single().Children[0].Focus();
        });
        header.Children.Add(archiveButton);
        confirm.Children.Add(Label("이 메모를 보관함으로 옮길까요?", "HabitText"));
        void EndConfirmation()
        {
            confirming = false;
            confirm.Visibility = Visibility.Collapsed;
            editor.IsReadOnly = accountReadOnly;
            editor.Focus();
        }
        confirm.Children.Add(new WrapPanel { Children = { ActionButton("취소", EndConfirmation),
            ActionButton("보관 확인", () =>
            {
                EndConfirmation();
                draft = draft! with { IsArchived = true };
                if (SavePending() && account == null) ShowEditorMessage("메모를 보관했어요.");
            }, primary: true) } });
        SetDock(header, Dock.Top);
        SetDock(confirm, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(confirm);

        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.Text = draft.Content;
        editor.IsReadOnly = recovery != null || accountReadOnly;
        editor.MaxLength = Math.Max(GuestMemoStore.MaxContentLength, draft.Content.Length);
        editor.CaretIndex = editor.Text.Length;
        AutomationProperties.SetHelpText(editor, "첫 줄에 제목을 쓰고 아래에 내용을 적으세요.");
        editor.TextChanged += (_, _) =>
        {
            if (refreshingEditor) return;
            if (!InputInProgress) draft = draft! with { Content = editor.Text };
            QueueSave();
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(editor, (_, _) => BeginComposition());
        TextCompositionManager.AddPreviewTextInputUpdateHandler(editor, (_, args) =>
        {
            if (args.TextComposition.CompositionText.Length == 0) CompleteComposition();
            else BeginComposition();
        });
        TextCompositionManager.AddPreviewTextInputHandler(editor, (_, _) => CompleteComposition());
        editor.LostKeyboardFocus += (_, _) => PreserveCompositionOnFocusLoss();
        saveTimer.Tick += (_, _) => SavePending();
        AutomationProperties.SetLiveSetting(saveStatus, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(saveStatus, "MemoSaveStatus");
        AutomationProperties.SetLiveSetting(errorStatus, AutomationLiveSetting.Polite);
        recoveryButtons.Children.Add(ActionButton("다시 저장", RetrySave));
        recoveryButtons.Children.Add(ActionButton("새 메모로 저장", SaveCopy));
        recoveryButtons.Children.Add(ActionButton("내용 복사", CopyText));
        var discard = ActionButton("저장 확인 없이 닫기…", () =>
        {
            if (MessageBox.Show(owner, "저장하지 않은 변경을 닫을까요?", "그뚠뎃 · 메모",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                CloseMemoWithoutSaving?.Invoke();
        });
        recoveryButtons.Children.Add(discard);
        compositionRecovery.Children.Add(Label("이전 입력에서 확정하지 못한 내용이 있어요."));
        compositionRecovery.Children.Add(new WrapPanel { Children = {
            ActionButton("조합 중 입력 복구", () => ResolveCompositionRecovery(restore: true)),
            ActionButton("조합 중 입력 버리기", () => ResolveCompositionRecovery(restore: false)),
            ActionButton("조합 중 입력 복사", CopyText)
        } });
        recoveryToggle = ActionButton("저장·복구", ToggleRecovery);
        recoveryToggle.Padding = new Thickness(6, 1, 6, 1);
        recoveryToggle.MinHeight = 24;
        recoveryToggle.ToolTip = "저장 상태와 복구 방법 보기";
        AutomationProperties.SetName(recoveryToggle, "저장 상태와 복구");
        AutomationProperties.SetAutomationId(recoveryToggle, "MemoRecoveryToggle");
        var receipt = new DockPanel();
        SetDock(recoveryToggle, Dock.Right);
        receipt.Children.Add(recoveryToggle);
        saveStatus.VerticalAlignment = VerticalAlignment.Center;
        receipt.Children.Add(saveStatus);
        var recoveryContent = new StackPanel { Children = { errorStatus, recoveryButtons, compositionRecovery } };
        if (account != null)
        {
            AddAccountActions(recoveryButtons);
            recoveryContent.Children.Add(connectionStatus);
        }
        var recoveryDetails = new ScrollViewer
        {
            Content = recoveryContent,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        recoveryDetails.SetResourceReference(StyleProperty, "HabitScrollViewer");
        void FitRecovery() => recoveryDetails.MaxHeight = Math.Clamp(ActualHeight * .31, 46, 180);
        FitRecovery();
        SizeChanged += (_, _) => FitRecovery();
        var footer = new StackPanel { Margin = new Thickness(0, 4, 0, 0), Children = { receipt, recoveryDetails } };
        SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        editorFrame = new Border { BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = Swatch(draft.Color), Child = editor };
        panel.Children.Add(editorFrame);
        content.Content = panel;
        ApplyEditorPresentation();
        if (owner.IsActive) editor.Focus();
    }

    private void ShowEditorMessage(string message)
    {
        var controls = new WrapPanel { Children = { ActionButton("목록", openList) } };
        AddAccountActions(controls);
        var panel = new StackPanel { Children = { controls, Label(message) } };
        if (account != null)
        {
            if (connectionStatus.Parent is Panel prior) prior.Children.Remove(connectionStatus);
            connectionStatus.Visibility = Visibility.Visible;
            panel.Children.Add(connectionStatus);
        }
        content.Content = panel;
    }

    private void ReadAccountRevision(LocalMemoStore.Journal journal)
    {
        if (account == null || target == null) return;
        var row = journal.AccountRevisions?.GetValueOrDefault(target.Id);
        accountPending = row?.Pending == true;
        accountHasCopy = row?.Base != null;
        accountRetained = row?.Retained == true;
    }

    private void RefreshAccountEditor()
    {
        if (disposed || target == null || HasPending || InputInProgress || failed || confirming ||
            CurrentComposition != savedComposition) return;
        try
        {
            var journal = store.ReadJournal();
            var note = journal.Notes.GetValueOrDefault(target.Id);
            ReadAccountRevision(journal);
            if (draft == null && note != null && editorFrame == null)
            {
                if (connectionStatus.Parent is Panel prior) prior.Children.Remove(connectionStatus);
                BuildEditor(note, journal.CompositionDrafts.GetValueOrDefault(target.Id));
                return;
            }
            if (draft == null) return;
            accountMissing = !creating && note == null;
            accountReadOnly = accountMissing || note?.IsArchived == true || note?.IsChecklist == true || accountRetained;
            editor.IsReadOnly = accountReadOnly || reviewComposition != null;
            if (note != null)
            {
                previous = draft = note;
                creating = false;
                SyncEditorText();
                if (palette != null)
                    palette.SelectedItem = palette.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, note.Color));
                if (editorFrame != null) editorFrame.BorderBrush = Swatch(note.Color);
            }
            else if (accountMissing)
            {
                previous = draft = LocalMemo.New(target.Id);
                SyncEditorText();
            }
            UpdateEditorState();
        }
        catch (Exception error) when (IsStorageError(error)) { /* The current editor remains available for recovery. */ }
    }

    private void ApplyEditorPresentation()
    {
        if (palette != null) palette.Visibility = presentation.VisibilityFor("memo-editor-color");
        UpdateEditorState();
    }

    private void BeginComposition()
    {
        // The previous completion can be followed by the next syllable in the same TSF edit.
        // At PreviewTextInputStart the control has yet to apply the new provisional text.
        if (completingComposition) draft = draft! with { Content = editor.Text };
        completingComposition = false;
        compositionRevision++;
        composing = true;
        account?.RecordEditorInput(target!.Id);
        UpdateEditorState();
    }

    private void CompleteComposition()
    {
        if (!composing) return;
        composing = false;
        completingComposition = true;
        var revision = ++compositionRevision;
        // WPF applies the completion or empty update after the preview event. In a selection
        // replacement the resulting text can differ from the body before composition started.
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (disposed || revision != compositionRevision) return;
            completingComposition = false;
            draft = draft! with { Content = editor.Text };
            QueueSave();
        }, DispatcherPriority.Input);
    }

    private void PreserveCompositionOnFocusLoss()
    {
        if (!composing) return;
        var revision = compositionRevision;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (disposed || !composing || revision != compositionRevision || draft == null || editor.IsKeyboardFocused) return;
            // If the input service ended without a completion event, keep any remaining text
            // available for recovery while the last confirmed body stays intact.
            if (editor.Text != draft.Content) reviewComposition = new(draft.Content, editor.Text);
            composing = false;
            if (reviewComposition != null)
            {
                SyncEditorText();
                editor.IsReadOnly = true;
            }
            QueueSave();
        }, DispatcherPriority.Input);
    }

    private bool HasPending => draft != previous && (!creating || !string.IsNullOrWhiteSpace(draft?.Content));
    private MemoComposition? CurrentComposition => composing && draft != null && editor.Text != draft.Content
        ? new(draft.Content, editor.Text) : reviewComposition;

    private void QueueSave()
    {
        account?.RecordEditorInput(target!.Id);
        saveTimer.Stop();
        if (HasPending || CurrentComposition != savedComposition)
        {
            // Keep active IME checkpoints batched separately from confirmed edits.
            saveTimer.Interval = InputInProgress ? CompositionCheckpointDelay : EditSaveDelay;
            saveTimer.Start();
        }
        UpdateEditorState();
    }

    private bool SavePending()
    {
        saveTimer.Stop();
        if (completingComposition) return false;
        var composition = CurrentComposition;
        var saveNote = HasPending;
        if ((!saveNote && composition == savedComposition) || previous == null || draft == null) return true;
        try
        {
            account?.CheckAccount();
            var saved = store.SaveEditor(previous, draft, creating, saveNote, savedComposition, composition);
            if (saveNote) previous = draft = saved;
            savedComposition = composition;
            if (!InputInProgress) SyncEditorText();
            if (palette != null)
                palette.SelectedItem = palette.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, draft.Color));
            if (editorFrame != null) editorFrame.BorderBrush = Swatch(draft.Color);
            if (saveNote) creating = false;
            failed = false;
            errorStatus.Text = "";
            if (!InputInProgress) RefreshAccountEditorIfNeeded();
            UpdateEditorState();
            return true;
        }
        catch (Exception error) when (IsStorageError(error) || account != null && error is OperationCanceledException)
        {
            failed = true;
            recoveryOpen = true;
            errorStatus.Text = error is System.IO.InvalidDataException ? error.Message :
                "이 PC에 저장하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.";
            UpdateEditorState();
            return false;
        }
    }

    private void RefreshAccountEditorIfNeeded()
    {
        if (account != null) RefreshAccountEditor();
    }

    private void SyncEditorText()
    {
        if (draft == null || editor.Text == draft.Content) return;
        refreshingEditor = true;
        try
        {
            var start = Math.Min(editor.SelectionStart, draft.Content.Length);
            var length = Math.Min(editor.SelectionLength, draft.Content.Length - start);
            var offset = editor.VerticalOffset;
            editor.Text = draft.Content;
            editor.MaxLength = Math.Max(GuestMemoStore.MaxContentLength, draft.Content.Length);
            editor.Select(start, length);
            editor.ScrollToVerticalOffset(offset);
        }
        finally { refreshingEditor = false; }
    }

    private void ResolveCompositionRecovery(bool restore)
    {
        if (reviewComposition is not { } recovery || draft == null) return;
        if (restore && draft.Content != recovery.BaseContent)
        {
            recoveryOpen = true;
            errorStatus.Text = "저장된 본문이 바뀌었어요. 조합 중 입력을 복사해 주세요.";
            UpdateEditorState();
            return;
        }
        var before = draft;
        reviewComposition = null;
        if (restore) draft = draft with { Content = recovery.Content };
        if (!SavePending())
        {
            draft = before;
            reviewComposition = recovery;
            UpdateEditorState();
            return;
        }
        editor.IsReadOnly = accountReadOnly;
        editor.Focus();
    }

    private void RetrySave()
    {
        if (SavePending())
        {
            account?.Refresh(force: true, retry: target?.Id);
            errorStatus.Text = account == null ? "이 PC의 저장 상태를 확인했어요." : "이 PC에 저장했어요. 계정 동기화를 확인합니다.";
            if (draft?.IsArchived == true && account == null) ShowEditorMessage("메모를 보관했어요.");
        }
    }

    private void CopyText()
    {
        if (draft == null) return;
        try
        {
            copyMemoText(CurrentComposition?.Content ?? draft.Content);
            recoveryOpen = true;
            UpdateEditorState();
            errorStatus.Text = "메모 내용을 복사했어요.";
        }
        catch (ExternalException)
        {
            if (InputInProgress || reviewComposition != null)
                errorStatus.Text = "클립보드를 사용할 수 없어요. 다시 복사해 주세요.";
            else
            {
                editor.Focus();
                editor.SelectAll();
                errorStatus.Text = "선택한 내용을 복사하려면 Ctrl+C를 누르세요.";
            }
        }
    }

    private void SaveCopy()
    {
        if (draft == null || InputInProgress || reviewComposition != null || string.IsNullOrWhiteSpace(draft.Content)) return;
        var newNote = LocalMemo.New(Guid.NewGuid().ToString("D"));
        try
        {
            account?.CheckAccount();
            if (previous?.NeedsReview == true && !failed)
            {
                if (store is AccountMemoStore accountStore)
                {
                    if (!SavePending() || draft == null) return;
                    var id = previous.Id;
                    var copy = accountStore.SaveConflictCopy(id, draft);
                    account?.Refresh(force: true);
                    if (copy.Id == id)
                    {
                        previous = draft = copy;
                        RefreshAccountEditor();
                        return;
                    }
                    openMemo(new(copy.Id, false));
                    CloseMemoWithoutSaving?.Invoke();
                    return;
                }
                previous = draft = store.Save(previous, draft with { NeedsReview = false }, creating: false);
                UpdateEditorState();
                errorStatus.Text = "이 PC에 메모를 저장했어요.";
                return;
            }
            var saved = store.Save(newNote, newNote with { Content = draft.Content, Color = draft.Color,
                OtherFields = draft.OtherFields, RemoteFields = draft.RemoteFields }, creating: true);
            previous = draft = null;
            failed = false;
            openMemo(new(saved.Id, false));
            CloseMemoWithoutSaving?.Invoke();
        }
        catch (Exception error) when (IsStorageError(error) || account != null && error is OperationCanceledException)
        {
            errorStatus.Text = error is System.IO.InvalidDataException ? error.Message :
                "새 메모를 저장하지 못했어요. 내용을 복사해 주세요.";
        }
    }

    public Task<bool> FlushMemoAsync()
    {
        var saved = SaveBeforeTransition();
        if (!saved)
        {
            if (!InputInProgress) owner.RevealWidget();
            OpenMemoRecovery();
        }
        return Task.FromResult(saved);
    }

    internal bool SaveBeforeTransition()
    {
        if (!SavePending()) return false;
        if (!InputInProgress) return true;
        errorStatus.Text = "입력을 마친 뒤 다시 시도해 주세요.";
        return false;
    }

    public void OpenMemoRecovery()
    {
        if (disposed || draft == null) return;
        recoveryOpen = true;
        UpdateEditorState();
        if (!InputInProgress) recoveryButtons.Children.OfType<Button>().First().Focus();
    }

    private void ToggleRecovery()
    {
        if (!recoveryOpen || failed || draft?.NeedsReview == true || reviewComposition != null || InputInProgress)
        {
            OpenMemoRecovery();
            return;
        }
        recoveryOpen = false;
        errorStatus.Text = "";
        UpdateEditorState();
        editor.Focus();
    }

    private void UpdateEditorState()
    {
        if (draft == null) return;
        var attention = failed || draft.NeedsReview || reviewComposition != null || recoveryOpen && InputInProgress;
        var showRecovery = recoveryOpen || attention || account?.NeedsReconnect == true;
        saveStatus.Visibility = showRecovery ? Visibility.Visible : presentation.VisibilityFor("memo-editor-status");
        if (recoveryToggle != null)
            AutomationProperties.SetItemStatus(recoveryToggle, showRecovery ? "복구 펼침" : "복구 접힘");
        if (archiveButton != null) archiveButton.IsEnabled = !creating && !accountReadOnly && !InputInProgress && reviewComposition == null && !confirming && !failed;
        if (palette != null) palette.IsEnabled = !accountReadOnly;
        compositionRecovery.Visibility = reviewComposition != null ? Visibility.Visible : Visibility.Collapsed;
        recoveryButtons.Visibility = showRecovery ? Visibility.Visible : Visibility.Collapsed;
        if (account != null) connectionStatus.Visibility = recoveryButtons.Visibility;
        errorStatus.Visibility = recoveryButtons.Visibility;
        saveStatus.Text = failed ? "저장 확인 필요" : draft.NeedsReview ? "이 PC의 변경 · 확인 필요" :
            HasPending || CurrentComposition != savedComposition ? "이 PC에 저장 중…" :
            InputInProgress ? "조합 중 · 확정된 본문 저장됨" : creating ? "입력하면 이 PC에 저장" :
            accountPending ? "이 PC에 저장됨 · 계정 동기화 대기" : accountMissing ? "계정에서 이 메모가 삭제되었어요." :
            accountRetained ? "리셋 전에 이 PC에 보관한 메모입니다." :
            accountReadOnly ? "메모장 전체에서 확인할 수 있어요." :
            accountHasCopy ? "이 PC와 계정에 저장됨" : "이 PC에 저장됨";
        PublishState(Split(draft.Content).Title, attention);
    }

    private void PublishState(string title, bool attention)
    {
        if (title.Length > 80) title = title[..(char.IsHighSurrogate(title[79]) ? 79 : 80)];
        var next = new MemoEditorState(title, attention ? MemoSaveStatus.Attention :
            accountPending ? MemoSaveStatus.Local : MemoSaveStatus.Normal, accountHasCopy);
        if (MemoState == next) return;
        MemoState = next;
        MemoStateChanged?.Invoke();
    }
}
