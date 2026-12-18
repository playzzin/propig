using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunShelfPanel
{
    private Action? submit, remove;

    private void CloseDialog()
    {
        Shade.Visibility = Visibility.Collapsed;
        Body.IsEnabled = true;
        Preview.Source = null;
        Editor.Clear();
        Category.Clear();
        CategoryRow.Visibility = Visibility.Collapsed;
        submit = remove = null;
        if (open) (Images ? ImagesTab : ClipsTab).Focus();
    }

    private void Ask(string title, string detail, string accept, Action action, Action? delete = null,
        string? content = null, ImageSource? preview = null, bool multiline = false, string? category = null,
        bool allowEmpty = false)
    {
        DialogTitle.Text = title;
        DialogDetail.Text = detail;
        DialogError.Text = "";
        DialogDelete.Visibility = Show(delete != null);
        Preview.Source = preview;
        Preview.Visibility = Show(preview != null);
        Editor.Visibility = Show(content != null);
        Editor.AcceptsReturn = multiline;
        Editor.MaxLength = allowEmpty ? 512 : multiline ? ShelfState.MaxChars : 80;
        CategoryRow.Visibility = Show(category != null);
        Category.Text = category ?? "";
        Editor.MinHeight = multiline ? 96 : 38;
        Editor.Text = content ?? "";
        AutomationProperties.SetName(Editor, title);
        Confirm.Content = accept;
        remove = delete;
        submit = () =>
        {
            if (!Here) return;
            if (!allowEmpty && content != null && !ShelfState.ValidText(Editor.Text))
            {
                DialogError.Text = "내용을 입력해 주세요.";
                return;
            }
            action();
            if (DialogError.Text.Length == 0) CloseDialog();
        };
        Body.IsEnabled = false;
        Shade.Visibility = Visibility.Visible;
        if (content != null) { Editor.Focus(); Editor.SelectAll(); }
        else Cancel.Focus();
    }

    private string? EnteredCategory => Category.Text.Trim().TrimStart('#').Trim() is { Length: > 0 } name ? name : null;

    private void Details(object item)
    {
        if (!Here) return;
        if (item is ShelfText text) { EditText(text); return; }
        var picture = (ShelfPicture)item;
        Ask("이미지 이름 변경", $"{picture.Width} × {picture.Height} px  ·  {picture.Bytes / 1024d:N0} KB", "저장", () =>
        {
            var name = Editor.Text.Trim();
            var category = EnteredCategory;
            _ = Change(s =>
            {
                s.RequireCurrent([picture]);
                return s with { Pictures = s.Pictures.Select(p => p.Id == picture.Id ? p with { Name = name, Category = category } : p).ToArray() };
            }, "이미지 정보를 저장했어요.");
        }, () => RequestDelete(picture, fromEditor: true), picture.Name, thumbnails.GetValueOrDefault(picture.Id), category: picture.Category ?? "");
    }

    private void EditText(ShelfText? text, string? pasted = null)
    {
        if (!Here || !ready) return;
        var selected = text == null ? pick : null;
        int at = revision;
        Ask(text == null ? "고정 문구 추가" : "문구 편집", "줄바꿈을 포함한 일반 텍스트로 보관합니다. 최대 16,384자",
            selected != null ? "고정하고 연결" : text == null ? "고정하기" : "저장", () =>
            {
                var content = Editor.Text;
                if (state.Texts.Any(t => t.Id != text?.Id && t.Text == content))
                {
                    DialogError.Text = "같은 문구가 이미 있어요. 검색한 뒤 핀으로 고정하세요.";
                    return;
                }
                if (text == null && state.Texts.Count(t => t.Pinned) >= ShelfState.MaxPinned)
                {
                    DialogError.Text = $"고정 문구는 {ShelfState.MaxPinned}개까지 보관할 수 있어요.";
                    return;
                }
                var entry = new ShelfText(text?.Id ?? Guid.NewGuid(), content, DateTimeOffset.UtcNow, text?.Pinned ?? true, EnteredCategory);
                Search.Clear();
                _ = Save(entry);
            }, text == null ? null : () => RequestDelete(text, fromEditor: true),
            text?.Text ?? pasted ?? "", multiline: true, category: text?.Category ?? "");

        async Task Save(ShelfText entry)
        {
            await Change(s =>
            {
                if (text != null && !s.Texts.Contains(text)) throw new InvalidOperationException("원본 문구가 바뀌었어요. 다시 확인해 주세요.");
                if (s.Texts.Any(t => t.Id != entry.Id && t.Text == entry.Text)) throw new InvalidOperationException("같은 문구가 이미 있어요.");
                if (text == null && s.Texts.Count(t => t.Pinned) >= ShelfState.MaxPinned)
                    throw new InvalidOperationException($"고정 문구는 {ShelfState.MaxPinned}개까지 보관할 수 있어요.");
                return s with { Texts = text == null ? [entry, .. s.Texts] :
                    s.Texts.Select(t => t.Id == entry.Id ? entry : t).ToArray() };
            }, "문구를 저장했어요.");
            if (selected != null && pick == selected && Here && !Images && revision == at && state.Texts.Contains(entry))
                selected(entry.Id, false);
        }
    }
}
