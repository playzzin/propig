using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class NativeGuestMemo
{
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly TextBox editor = Input("메모 내용");
    private readonly WrapPanel recoveryButtons = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock saveStatus = Label("");
    private readonly TextBlock errorStatus = Label("", "HabitText");
    private GuestMemo? previous, draft;
    private ComboBox? palette;
    private Border? editorFrame;
    private Button? archiveButton;
    private bool composing, creating, confirming, failed, recoveryOpen, refreshingEditor;

    private void BuildEditor(GuestMemo? note)
    {
        if (note?.IsChecklist == true || note?.IsArchived == true || note == null && target?.Creation != true)
        {
            ShowEditorMessage(note?.IsChecklist == true ? "이 메모는 체크리스트입니다." :
                note?.IsArchived == true ? "메모를 보관했어요." : "이 PC에 이 메모의 사본이 없습니다.");
            if (note != null) PublishState(Split(note.Content).Title, note.NeedsReview);
            return;
        }

        creating = note == null;
        previous = draft = note ?? GuestMemo.New(target!.Id);
        var panel = new DockPanel();
        var header = new WrapPanel { Children = { ActionButton("목록", openList) } };
        var colors = new ComboBox { MinWidth = 75, Margin = new Thickness(0, 0, 4, 3) };
        colors.SetResourceReference(StyleProperty, "WidgetAppearancePicker");
        AutomationProperties.SetName(colors, "메모 색상");
        foreach (var (id, (label, _)) in Colors)
            colors.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        colors.SelectedItem = colors.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, draft.Color));
        colors.SelectionChanged += (_, _) =>
        {
            if (draft == null || colors.SelectedItem is not ComboBoxItem { Tag: string color } || color == draft.Color) return;
            draft = draft with { Color = color };
            if (editorFrame != null) editorFrame.BorderBrush = Swatch(color);
            QueueSave();
        };
        palette = colors;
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
            editor.IsReadOnly = false;
            editor.Focus();
        }
        confirm.Children.Add(new WrapPanel { Children = { ActionButton("취소", EndConfirmation),
            ActionButton("보관 확인", () =>
            {
                EndConfirmation();
                draft = draft! with { IsArchived = true };
                if (SavePending()) ShowEditorMessage("메모를 보관했어요.");
            }, primary: true) } });
        SetDock(header, Dock.Top);
        SetDock(confirm, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(confirm);

        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.Text = draft.Content;
        editor.MaxLength = Math.Max(GuestMemoStore.MaxContentLength, draft.Content.Length);
        editor.CaretIndex = editor.Text.Length;
        AutomationProperties.SetHelpText(editor, "첫 줄에 제목을 쓰고 아래에 내용을 적으세요.");
        editor.TextChanged += (_, _) =>
        {
            if (refreshingEditor) return;
            draft = draft! with { Content = editor.Text };
            QueueSave();
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(editor, (_, _) => BeginComposition());
        TextCompositionManager.AddPreviewTextInputUpdateHandler(editor, (_, _) => BeginComposition());
        TextCompositionManager.AddPreviewTextInputHandler(editor, (_, _) =>
        {
            if (!composing) return;
            composing = false;
            QueueSave();
        });
        saveTimer.Tick += (_, _) => SavePending();
        AutomationProperties.SetLiveSetting(saveStatus, AutomationLiveSetting.Polite);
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
        var footer = new StackPanel { Margin = new Thickness(0, 4, 0, 0), Children = { saveStatus, errorStatus, recoveryButtons } };
        SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        editorFrame = new Border { BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = Swatch(draft.Color), Child = editor };
        panel.Children.Add(editorFrame);
        content.Content = panel;
        ApplyEditorPresentation();
        UpdateEditorState();
        if (owner.IsActive) editor.Focus();
    }

    private void ShowEditorMessage(string message)
    {
        content.Content = new StackPanel { Children = { ActionButton("목록", openList), Label(message) } };
    }

    private void ApplyEditorPresentation()
    {
        if (palette != null) palette.Visibility = presentation.VisibilityFor("memo-editor-color");
        saveStatus.Visibility = presentation.VisibilityFor("memo-editor-status");
    }

    private void BeginComposition()
    {
        composing = true;
        saveTimer.Stop();
        UpdateEditorState();
    }

    private bool HasPending => draft != previous && (!creating || !string.IsNullOrWhiteSpace(draft?.Content));

    private void QueueSave()
    {
        saveTimer.Stop();
        if (!composing && HasPending) saveTimer.Start();
        UpdateEditorState();
    }

    private bool SavePending()
    {
        saveTimer.Stop();
        if (composing) return false;
        if (!HasPending || previous == null || draft == null) return true;
        try
        {
            previous = draft = store.Save(previous, draft, creating);
            if (editor.Text != draft.Content)
            {
                refreshingEditor = true;
                try
                {
                    editor.Text = draft.Content;
                    editor.MaxLength = Math.Max(GuestMemoStore.MaxContentLength, draft.Content.Length);
                }
                finally { refreshingEditor = false; }
            }
            if (palette != null)
                palette.SelectedItem = palette.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, draft.Color));
            if (editorFrame != null) editorFrame.BorderBrush = Swatch(draft.Color);
            creating = failed = false;
            errorStatus.Text = "";
            UpdateEditorState();
            return true;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            failed = true;
            recoveryOpen = true;
            errorStatus.Text = error is System.IO.InvalidDataException ? error.Message :
                "이 PC에 저장하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.";
            UpdateEditorState();
            return false;
        }
    }

    private void RetrySave()
    {
        if (SavePending())
        {
            errorStatus.Text = "이 PC의 저장 상태를 확인했어요.";
            if (draft?.IsArchived == true) ShowEditorMessage("메모를 보관했어요.");
        }
    }

    private void CopyText()
    {
        if (draft == null) return;
        try { Clipboard.SetText(draft.Content); errorStatus.Text = "메모 내용을 복사했어요."; }
        catch (ExternalException)
        {
            editor.Focus();
            editor.SelectAll();
            errorStatus.Text = "선택한 내용을 복사하려면 Ctrl+C를 누르세요.";
        }
    }

    private void SaveCopy()
    {
        if (draft == null || composing || string.IsNullOrWhiteSpace(draft.Content)) return;
        var newNote = GuestMemo.New(Guid.NewGuid().ToString("D"));
        try
        {
            if (previous?.NeedsReview == true && !failed)
            {
                previous = draft = store.Save(previous, draft with { NeedsReview = false }, creating: false);
                UpdateEditorState();
                errorStatus.Text = "이 PC에 메모를 저장했어요.";
                return;
            }
            var saved = store.Save(newNote, newNote with { Content = draft.Content, Color = draft.Color }, creating: true);
            previous = draft = null;
            failed = false;
            openMemo(new(saved.Id, false));
            CloseMemoWithoutSaving?.Invoke();
        }
        catch (Exception error) when (IsStorageError(error)) { errorStatus.Text = "새 메모를 저장하지 못했어요. 내용을 복사해 주세요."; }
    }

    public Task<bool> FlushMemoAsync()
    {
        var saved = SavePending();
        if (!saved)
        {
            if (composing) errorStatus.Text = "입력을 마친 뒤 다시 닫아 주세요.";
            owner.RevealWidget();
            OpenMemoRecovery();
        }
        return Task.FromResult(saved);
    }

    internal bool SaveBeforeTransition() => SavePending();

    public void OpenMemoRecovery()
    {
        if (disposed || draft == null) return;
        recoveryOpen = true;
        UpdateEditorState();
        recoveryButtons.Children.OfType<Button>().First().Focus();
    }

    private void UpdateEditorState()
    {
        if (draft == null) return;
        var attention = failed || draft.NeedsReview || recoveryOpen && composing;
        if (archiveButton != null) archiveButton.IsEnabled = !creating && !composing && !confirming && !failed;
        recoveryButtons.Visibility = recoveryOpen || attention ? Visibility.Visible : Visibility.Collapsed;
        errorStatus.Visibility = recoveryButtons.Visibility;
        saveStatus.Text = failed ? "저장 확인 필요" : draft.NeedsReview ? "이 PC의 변경 · 확인 필요" :
            creating && !HasPending ? "입력하면 이 PC에 저장" : HasPending ? "이 PC에 저장 중…" : "이 PC에 저장됨";
        PublishState(composing ? MemoState.Title : Split(draft.Content).Title, attention);
    }

    private void PublishState(string title, bool attention)
    {
        if (title.Length > 80) title = title[..(char.IsHighSurrogate(title[79]) ? 79 : 80)];
        var next = new MemoEditorState(title, attention ? MemoSaveStatus.Attention : MemoSaveStatus.Normal, false);
        if (MemoState == next) return;
        MemoState = next;
        MemoStateChanged?.Invoke();
    }
}
