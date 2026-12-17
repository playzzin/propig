using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private void ConfigureGridPicker()
    {
        ModelPitch.Click += (_,_) => OpenGridPicker();
        GridPinNext.Click += (_,_) =>
        {
            if (GridPicker.IsOpen && state != null) PopulateGridPicker();
        };
        GridPanel.PreviewKeyDown += (_,e) =>
        {
            if (e.Key != Key.Escape) return;
            GridPicker.IsOpen = false;
            ModelPitch.Focus();
            e.Handled = true;
        };
        GridPicker.Closed += (_,_) => { if (!GridPicker.IsOpen) GridStyleChoices.Content = null; };
        Unloaded += (_,_) => GridPicker.IsOpen = false;
        FirstFreeKey.Click += (_,_) => AddToFirstFree();
        FirstFreeLauncher.Click += (_,_) => AddToFirstFree("launcher-group");
        FullPage.Click += (_,_) =>
        {
            if (FullPage.IsVisible && FirstFreeSlot() < 0) ManagePages(addPage: true);
        };
        FullGrid.Click += (_,_) =>
        {
            if (FullGrid.IsVisible && FirstFreeSlot() < 0) OpenGridPicker();
        };
        foreach (var (id, label, glyph) in GeuttunDeckEditor.QuickActions)
        {
            var face = new StackPanel();
            face.Children.Add(new TextBlock { Text = glyph, FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0,0,0,4) });
            face.Children.Add(new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button { Style = (Style)FindResource("XlChip"), Content = face, Margin = new(2),
                Padding = new(2,7,2,7), ToolTip = $"첫 빈 키에 {label} 추가" };
            AutomationProperties.SetName(button, (string)button.ToolTip);
            AutomationProperties.SetAutomationId(button, "XLFirstFree-" + id);
            button.Click += (_,_) => AddToFirstFree(id);
            FirstFreeActions.Children.Add(button);
        }
    }

    private int FirstFreeSlot() => Page is {} page
        ? Enumerable.Range(0,buttons.Count).FirstOrDefault(i=>!IsBackSlot(i) && !page.Keys.ContainsKey(i) && !page.IsReserved(i), -1) : -1;

    private void RefreshFirstFree()
    {
        var first = FirstFreeSlot();
        EmptyKeyActions.Visibility = editing && Page != null ? Visibility.Visible : Visibility.Collapsed;
        FreeSlotActions.Visibility = first >= 0 ? Visibility.Visible : Visibility.Collapsed;
        bool full = editing && first < 0 && Page != null && state != null;
        bool addPage = full && Page?.IsGroup == false && GeuttunDeckStore.VisiblePages(state!).Count < GeuttunDeckStore.MaxPages;
        bool expand = full && buttons.Count < GeuttunDeckGrid.Maximum;
        FullPage.Visibility = addPage ? Visibility.Visible : Visibility.Collapsed;
        FullGrid.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
        if (first >= 0) FirstFreeKey.Content = $"+  {first+1}번 빈 키에 추가";
        InspectorEmpty.Text = first >= 0 ? "키를 선택하거나 아래에서 추가하세요.\n파일과 링크는 빈 키에 끌어 놓을 수 있어요." :
            addPage ? "빈 키가 없어요.\n새 페이지를 추가해도 현재 키는 그대로 남아요." :
            expand ? "현재 배열에 빈 키가 없어요.\n더 큰 배열에서 빈 키를 확인해 보세요." :
            "빈 키가 없어요. 사용하지 않는 키를 선택한 뒤 ‘비우기’를 눌러 주세요.";
    }

    private void AddToFirstFree(string? action = null)
    {
        var slot = FirstFreeSlot();
        if (!editing || InWidgetSettings || slot < 0) return;
        EditSlot(slot, focusSearch: action == null);
        if (action != null && IsInspectorSlot(slot)) inspector?.Form.QuickAdd(action);
    }

    private void OpenGridPicker()
    {
        if (state == null || !current() || InWidgetSettings || RegistrationInProgress || editorDialogOpen) return;
        if (GridPicker.IsOpen) { GridPicker.IsOpen = false; return; }
        var openedAt = revision;
        DeckPreferences? styles = null;
        if (!editing && Page?.Background == null)
            styles = host?.CreateDeckStylePicker(this, () =>
            {
                if (!GridPicker.IsOpen || GridStyleChoices.Content != styles || !current() || editing ||
                    openedAt != revision || RegistrationInProgress) return false;
                GridPicker.IsOpen = false;
                ModelPitch.Focus();
                return true;
            });
        GridStyleChoices.Content = styles;
        GridStyleChoices.Margin = styles == null ? default : new Thickness(0,0,0,14);
        GridPinNext.IsChecked = GeuttunDeckGrid.Pinned(state);
        PopulateGridPicker();
    }

    private void PopulateGridPicker()
    {
        if (state == null) return;
        bool pin = GridPinNext.IsChecked == true;
        var active = GeuttunDeckGrid.For(state);
        var profile = store.ActiveProfile(state);
        var page = Page;
        var help = pin ? "배열을 선택하면 오른쪽 아래의 ‘다음 페이지’ 키만 새 모서리로 이동해요." :
            "키 번호가 유지돼요. 숨긴 키는 배열을 늘리면 다시 보여요.";
        Button? focus = null;
        GridChoices.Children.Clear();
        foreach (var grid in GeuttunDeckGrid.Options)
        {
            bool selected = grid == active;
            string? conflict = pin ? grid.Conflict(state) : null;
            int from = active.Capacity - 1, to = grid.Capacity - 1;
            bool move = pin && page != null && GeuttunDeckGrid.MovesNext(page, from, to);
            var miniature = new UniformGrid { Columns=grid.Columns, Rows=grid.Rows, Width=grid.Columns*7,
                Height=grid.Rows*7, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
            for (int i=0; i<grid.Capacity; i++)
            {
                var key = new Border { CornerRadius=new(1.4), Margin=new(.85) };
                bool filled = move && i == to || !(move && i == from) && page?.Keys.ContainsKey(i) == true;
                key.SetResourceReference(BackgroundProperty, filled ? "GeuttunBrushAccent" : "HabitMuted");
                key.Opacity = filled ? 1 : .35;
                miniature.Children.Add(key);
            }
            var face = new StackPanel();
            face.Children.Add(new Border { Height=37, Child=miniature });
            face.Children.Add(new TextBlock { Text=$"{(selected ? "✓ " : "")}{grid.Label}  ·  {grid.Capacity}키", Margin=new(0,4,0,0),
                FontSize=12, HorizontalAlignment=HorizontalAlignment.Center });
            var button = new Button { Style=(Style)FindResource("XlChip"), Content=face, Margin=new(3), Padding=new(3,8,3,7) };
            AutomationProperties.SetName(button,$"{grid.Columns}열 {grid.Rows}행, 키 {grid.Capacity}개");
            AutomationProperties.SetAutomationId(button,$"XLGrid-{grid.Columns}x{grid.Rows}");
            if (selected)
            {
                button.SetResourceReference(BackgroundProperty,"GeuttunBrushAccentSoft");
                AutomationProperties.SetItemStatus(button,"선택됨");
                focus = button;
            }
            int hidden = state.Pages.Sum(p => p.Keys.Keys.Count(i => i >= grid.Capacity &&
                !(pin && i == from && GeuttunDeckGrid.MovesNext(p, from, to))));
            var description = conflict ?? (hidden == 0 ? help : $"숨겨지는 키 {hidden}개는 보관돼요. 배열을 늘리면 다시 보여요.");
            var notice = grid.DeviceNotice(active, pin && state.Pages.Any(p => GeuttunDeckGrid.MovesNext(p, from, to)));
            if (notice.Length != 0) description += "\n" + notice;
            AutomationProperties.SetHelpText(button, description);
            button.ToolTip = description;
            button.MouseEnter += (_,_) => GridNote.Text = description;
            button.GotKeyboardFocus += (_,_) => GridNote.Text = description;
            if (conflict != null)
                button.SetResourceReference(BorderBrushProperty,"GeuttunBrushStatusAttention");
            button.Click += (_,_) =>
            {
                if (!GridPicker.IsOpen || !GridChoices.Children.Contains(button) || state == null ||
                    store.ActiveProfile(state) != profile || RegistrationInProgress) return;
                if (conflict != null) { GridNote.Text = conflict; return; }
                GridPicker.IsOpen = false;
                ModelPitch.Focus();
                if (!selected || GeuttunDeckGrid.Pinned(state) != pin) ChangeLayout(() => store.SetGrid(profile,grid,pin,active),
                    $"{grid.Label} · {grid.Capacity}키" + (hidden > 0 ? $" · 키 {hidden}개 보관 중" : ""));
            };
            GridChoices.Children.Add(button);
        }
        GridNote.Text = focus?.ToolTip?.ToString() ?? help;
        GridPicker.IsOpen=true;
        focus?.Focus();
    }

    private GeuttunDeckGrid boundGrid;
    private void FitKeyGrid()
    {
        var grid = state == null ? GeuttunDeckGrid.Default : GeuttunDeckGrid.For(state);
        ModelPitch.IsEnabled = state != null;
        GridLabel.Text = Gathered ? "모아 보기" : grid.Label;
        AutomationProperties.SetName(ModelPitch, Gathered ? $"모아 보기 · 키 배열 {grid.Label} 변경" : $"키 배열 {grid.Label} 변경");
        ModelPitch.ToolTip = editing ? "현재 프로필의 키 배열 변경" : "실행 화면 구성 · 키 배열 변경";
        if (grid == boundGrid) return;
        boundGrid = grid;
        GridPicker.IsOpen = false;
        if (buttons.Count != 0)
        {
            RefreshPressContext(unloading:true);
            CancelSequence();
            ExtinguishKey();
            CloseInspector();
            ResetKeySelection();
            moving=null;
            dragStart=null;
            liveFaces.Clear();
            foreach (SlotButton button in buttons) button.Painted = null;
            slotLight=null;
        }
        Keys.Columns=grid.Columns;
        Keys.Rows=grid.Rows;
        while (buttons.Count > grid.Capacity)
        {
            Keys.Children.RemoveAt(buttons.Count-1);
            buttons.RemoveAt(buttons.Count-1);
        }
        while (buttons.Count < grid.Capacity)
        {
            var button=CreateSlot(buttons.Count);
            Keys.Children.Add(button);
            buttons.Add(button);
        }
        keySize=MeasureKeyBand();
        foreach (var button in buttons) button.Margin = KeyInset;
    }

    // A cap's intrinsic width changes with its caption. At fractional DPI the UniformGrid can
    // measure alternately just below and just above a breakpoint. Leave a small deadband.
    private int MeasureKeyBand()
    {
        var side = Math.Min(Keys.ActualWidth / Keys.Columns, Keys.ActualHeight / Keys.Rows);
        if (side < (keySize == 0 ? 41 : 39)) return 0;
        return side < (keySize == 2 ? 71 : 73) ? 1 : 2;
    }
}
