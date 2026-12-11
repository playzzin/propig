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
        GridChoices.PreviewKeyDown += (_,e) =>
        {
            if (e.Key != Key.Escape) return;
            GridPicker.IsOpen = false;
            ModelPitch.Focus();
            e.Handled = true;
        };
        Unloaded += (_,_) => GridPicker.IsOpen = false;
        FirstFreeKey.Click += (_,_) => AddToFirstFree();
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
        ? Enumerable.Range(0,buttons.Count).FirstOrDefault(i=>!IsBackSlot(i) && !page.Keys.ContainsKey(i), -1) : -1;

    private void RefreshFirstFree()
    {
        var first = FirstFreeSlot();
        EmptyKeyActions.Visibility = editing && first >= 0 ? Visibility.Visible : Visibility.Collapsed;
        FirstFreeKey.Content = $"+  {first+1}번 빈 키에 추가";
        InspectorEmpty.Text = first < 0 ? "바꿀 키를 선택하거나 왼쪽 위에서 배열을 늘려 보세요." :
            "편집할 키를 선택하거나 아래에서 바로 추가하세요. 파일과 링크는 키에 끌어 놓아도 돼요.";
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
        var active = GeuttunDeckGrid.For(state);
        var profile = store.ActiveProfile(state);
        Button? focus = null;
        GridChoices.Children.Clear();
        foreach (var grid in GeuttunDeckGrid.Options)
        {
            bool selected = grid == active;
            var miniature = new UniformGrid { Columns=grid.Columns, Rows=grid.Rows, Width=grid.Columns*7,
                Height=grid.Rows*7, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
            for (int i=0; i<grid.Capacity; i++)
            {
                var key = new Border { CornerRadius=new(1.4), Margin=new(.85) };
                key.SetResourceReference(BackgroundProperty, selected ? "GeuttunBrushAccent" : "HabitMuted");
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
                button.SetResourceReference(BorderBrushProperty,"GeuttunBrushAccentBorder");
                button.SetResourceReference(BackgroundProperty,"GeuttunBrushAccentSoft");
                AutomationProperties.SetItemStatus(button,"선택됨");
                focus = button;
            }
            int hidden = state.Pages.Sum(p => p.Keys.Keys.Count(i => i >= grid.Capacity));
            button.ToolTip = hidden == 0 ? $"이 프로필을 {grid.Label}로 보기" : $"범위를 벗어난 키 {hidden}개는 보관됩니다.";
            button.Click += (_,_) =>
            {
                if (!GridPicker.IsOpen || !GridChoices.Children.Contains(button) || state == null ||
                    store.ActiveProfile(state) != profile || RegistrationInProgress) return;
                GridPicker.IsOpen = false;
                ModelPitch.Focus();
                if (!selected) ChangeLayout(() => store.SetGrid(profile,grid),
                    $"{grid.Label} · {grid.Capacity}키" + (hidden > 0 ? $" · 키 {hidden}개 보관 중" : ""));
            };
            GridChoices.Children.Add(button);
        }
        GridNote.Text="모든 페이지의 키 번호가 유지돼요. 줄여서 숨긴 키는 배열을 늘리면 다시 보여요.";
        GridPicker.IsOpen=true;
        focus?.Focus();
    }

    private void FitKeyGrid()
    {
        var grid = state == null ? GeuttunDeckGrid.Default : GeuttunDeckGrid.For(state);
        ModelPitch.IsEnabled = state != null;
        GridLabel.Text = grid.Label;
        AutomationProperties.SetName(ModelPitch,$"키 배열 {grid.Label} 변경");
        if (grid.Columns == Keys.Columns && grid.Rows == Keys.Rows && buttons.Count == grid.Capacity) return;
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
        foreach (var button in buttons) button.Margin=new Thickness(keySize==0 ? 1 : 2);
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
