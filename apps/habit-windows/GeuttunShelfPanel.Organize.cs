using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunShelfPanel
{
    // Freeze the actual records, not row numbers. A new copy can replace a recent
    // entry with the same ID while the user is deciding which items to remove.
    private object[]? selectionItems;
    private readonly HashSet<Guid> chosen = [];
    private Guid? anchor;
    private bool organizing;
    private bool selecting => selectionItems != null;
    internal bool Busy => Modal || pick != null || importing || removing || organizing || selecting || sorting || copying;
    private object[] Selected => selectionItems?.Where(x => chosen.Contains(ShelfState.IdOf(x))).ToArray() ?? [];
    private bool Marked(object item) => selecting ? chosen.Contains(ShelfState.IdOf(item)) : ShelfState.Starred(item);

    private void ConfigureOrganize()
    {
        SelectCards.Click += (_, _) => { if (selecting) StopSelecting(); else BeginSelecting(); };
        ChooseAll.Click += (_, _) => SelectAll(toggle: true);
        StarSelected.Click += (_, _) => ChangeStars(Selected);
        RemoveSelected.Click += (_, _) => AskRemoveSelected();
        ConfigureSort();
    }

    private void SyncSelectionTools()
    {
        PhotoTools.Visibility = Show(Images && !selecting);
        TextTools.Visibility = Show(!Images && !selecting);
        SelectionActions.Visibility = Show(selecting);
        SelectCards.Content = selecting ? "완료" : "선택";
        SelectCards.IsEnabled = ready && !organizing && !removing && !importing &&
            (selecting || (Images ? state.Pictures.Length > 0 : state.Texts.Length > 0));
        if (selectionItems == null) return;
        SelectionCount.Text = ActualWidth < 375 ? $"{chosen.Count}개" : $"{chosen.Count}개 선택";
        ChooseAll.Content = chosen.Count == selectionItems.Length ? "전체 해제" : "전체 선택";
        ChooseAll.IsEnabled = selectionItems.Length > 0 && !organizing && !removing;
        StarSelected.Content = chosen.Count > 0 && Selected.All(ShelfState.Starred) ? "☆ 해제" : "★ 즐겨찾기";
        StarSelected.IsEnabled = RemoveSelected.IsEnabled = chosen.Count > 0 && !organizing && !removing;
    }

    private bool BeginSelecting()
    {
        if (!Here || !ready || pick != null || Modal || importing || copying || removing || organizing) return false;
        if (selecting) return true;
        selectionItems = Images ? [.. FilterPictures()] : [.. FilterTexts()];
        if (selectionItems.Length == 0) { selectionItems = null; return false; }
        Fit();
        Render();
        SelectCards.Focus();
        Say("여러 개 선택  ·  Shift로 범위 선택  ·  끌어서 함께 이동");
        return true;
    }

    private void ResetSelection()
    {
        selectionItems = null;
        chosen.Clear();
        anchor = null;
    }

    private void StopSelecting()
    {
        if (removing || organizing) return;
        ResetSelection();
        Fit();
        Render();
        Guide();
        SelectCards.Focus();
    }

    private void SelectAll(bool toggle)
    {
        if (!BeginSelecting()) return;
        if (toggle && chosen.Count == selectionItems!.Length) chosen.Clear();
        else chosen.UnionWith(selectionItems!.Select(ShelfState.IdOf));
        anchor = null;
        RefreshMarks();
    }

    private void ActivateCard(object item)
    {
        if (sorting || organizing || removing || Modal) return;
        if (selecting || (pick == null && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
            ToggleSelection(item);
        else _ = Use(item, false);
    }

    private void ToggleSelection(object item)
    {
        if (!BeginSelecting() || selectionItems == null) return;
        var id = ShelfState.IdOf(item);
        int index = Array.IndexOf(selectionItems, item);
        if (index < 0) { Say("목록이 바뀌었어요. 다시 선택해 주세요."); return; }
        int start = Array.FindIndex(selectionItems, x => ShelfState.IdOf(x) == anchor);
        if (start >= 0 && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            for (int i = Math.Min(start, index); i <= Math.Max(start, index); i++)
                chosen.Add(ShelfState.IdOf(selectionItems[i]));
        }
        else
        {
            if (!chosen.Add(id)) chosen.Remove(id);
            anchor = id;
        }
        RefreshMarks();
    }

    private readonly Dictionary<Guid, (Border Frame, Button Check)> marks = [];
    private void RefreshMarks()
    {
        foreach (var (id, pair) in marks)
        {
            bool on = chosen.Contains(id);
            pair.Frame.SetResourceReference(Border.BackgroundProperty, on ? "DeckLauncherSelected" : "DeckLauncherSlot");
            pair.Frame.SetResourceReference(Border.BorderBrushProperty, on ? "HabitMint" : "DeckLauncherEdge");
            UpdateCheck(pair.Check, on);
        }
        SyncSelectionTools();
    }

    private static void UpdateCheck(Button button, bool on)
    {
        ((TextBlock)button.Content).Text = on ? "☑" : "☐";
        button.SetResourceReference(ForegroundProperty, on ? "HabitMint" : "HabitText");
        AutomationProperties.SetName(button, on ? "선택 해제" : "항목 선택");
    }

    private static Button Badge(object item)
    {
        var button = new Button { Tag = item, Height = 36, Width = 34, Padding = new(0),
            Content = new TextBlock { FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 19 } };
        if (item is ShelfText) button.Background = button.BorderBrush = Brushes.Transparent;
        return button;
    }

    private Button SelectButton(object item)
    {
        var button = Badge(item);
        UpdateCheck(button, Marked(item));
        AutomationProperties.SetAutomationId(button, "ShelfCheck");
        button.Click += (_, _) => ToggleSelection(item);
        return button;
    }

    private Button StarButton(object item)
    {
        bool on = ShelfState.Starred(item);
        var button = Badge(item);
        ((TextBlock)button.Content).Text = on ? "★" : "☆";
        button.SetResourceReference(ForegroundProperty, on ? "HabitMint" : "HabitMuted");
        var label = on ? "즐겨찾기 해제" : "즐겨찾기 추가";
        button.ToolTip = on ? label : label + " · 맨 위에 고정";
        AutomationProperties.SetAutomationId(button, "ShelfStar");
        AutomationProperties.SetName(button, label);
        button.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount > 1) e.Handled = true; };
        button.Click += (_, _) => ChangeStars([item]);
        return button;
    }

    private void ChangeStars(object[] items)
    {
        if (!Here || Modal || organizing || removing || copying || items.Length == 0) return;
        bool on = !items.All(ShelfState.Starred);
        int links = on ? 0 : items.OfType<ShelfText>().Sum(t => LinkCount(t.Id));
        if (links > 0)
            Ask("즐겨찾기를 해제할까요?", $"연결된 키 {links}개에서 문구를 쓸 수 없게 됩니다. 최근 기록으로 이동해 30일 뒤 지워져요.", "해제", () => _ = Save());
        else _ = Save();
        async Task Save()
        {
            if (!Here || organizing || removing) return;
            organizing = true;
            try
            {
                await Arrange(s => s.SetFavorites(items, on, DateTimeOffset.UtcNow), items[0] is ShelfPicture,
                    "즐겨찾기", on ? "즐겨찾기에 추가했어요." : "즐겨찾기에서 해제했어요.", on);
            }
            finally { organizing = false; if (Here) SyncSelectionTools(); }
        }
    }

    // Retain IDs and layout only. Never roll a newer capture or an edited phrase back to old text.
    private readonly record struct Place(Guid Id, bool Star, DateTimeOffset Time);
    private sealed record Arrangement(bool Images, string Label, Place[] Before, Place[] After)
    {
        internal static Place[] Layout(ShelfState state, bool images) => images
            ? state.Pictures.Select(p => new Place(p.Id, p.Favorite, default)).ToArray()
            : state.Texts.Select(t => new Place(t.Id, t.Pinned, t.At)).ToArray();

        internal ShelfState? Restore(ShelfState state)
        {
            var ids = After.Select(p => p.Id).ToHashSet();
            if (!Layout(state, Images).Where(p => ids.Contains(p.Id)).SequenceEqual(After)) return null;
            if (Images)
            {
                var pictures = state.Pictures.ToDictionary(p => p.Id);
                var ordered = Before.Select(p => pictures[p.Id] with { Favorite = p.Star });
                return state with { Pictures = ordered.Concat(state.Pictures.Where(p => !ids.Contains(p.Id)))
                    .OrderByDescending(p => p.Favorite).ToArray() };
            }
            var text = state.Texts.ToDictionary(t => t.Id);
            var restored = Before.Select(p => text[p.Id] with { Pinned = p.Star, At = p.Time });
            var next = state.Texts.Where(t => !ids.Contains(t.Id)).Concat(restored).OrderByDescending(t => t.Pinned).ToArray();
            if (next.Count(t => t.Pinned) > ShelfState.MaxPinned || next.Count(t => !t.Pinned) > ShelfState.MaxRecent ||
                next.Any(t => !t.Pinned && t.At <= DateTimeOffset.UtcNow.AddDays(-ShelfState.LifetimeDays))) return null;
            return state with { Texts = next };
        }
    }

    private async Task Arrange(Func<ShelfState, ShelfState> update, bool images, string label, string message, bool top = false)
    {
        Arrangement? undo = null;
        await Change(s =>
        {
            var next = update(s);
            var previous = Arrangement.Layout(s, images);
            var saved = Arrangement.Layout(next, images);
            if (!saved.SequenceEqual(previous)) undo = new(images, label, previous, saved);
            return next;
        }, committed: () =>
        {
            ResetSelection();
            Fit();
            if (top) Scroller.ScrollToTop();
            if (undo != null) RememberDeleted(new([], Edit: undo), message);
        });
    }
}
