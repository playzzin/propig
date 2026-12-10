using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ProPig.Habits;

// Colours are categories: the list filters by them and each one carries a name (MemoCategoryNames).
internal sealed partial class NativeMemo
{
    private const string AllCategories = "";
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    // Colour of a memo started from a filtered list, read once when its editor opens in this process.
    [ThreadStatic] private static Dictionary<string, string>? newMemoColors;
    private readonly Dictionary<string, CategoryChip> chips = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> categoryInputs = new(StringComparer.Ordinal);
    private WrapPanel? chipPanel;
    private StackPanel? listTop, categoryEditor;
    private string? colorFilter;

    private sealed record CategoryChip(Button Button, TextBlock Name, TextBlock Count);

    private static LocalMemo NewMemo(string id)
    {
        var memo = LocalMemo.New(id);
        return newMemoColors?.Remove(id, out var color) == true && Colors.ContainsKey(color) ? memo with { Color = color } : memo;
    }

    private WrapPanel BuildCategoryChips()
    {
        var panel = chipPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 1) };
        panel.Children.Add(Chip(AllCategories));
        foreach (var color in Colors.Keys) panel.Children.Add(Chip(color));
        var rename = RowButton("", () => ToggleCategoryEditor(null));
        rename.FontFamily = IconFont;
        rename.HorizontalContentAlignment = HorizontalAlignment.Center;
        rename.Padding = new Thickness(5, 0, 5, 0);
        rename.MinHeight = 22;
        rename.MinWidth = 24;
        rename.Margin = new Thickness(0, 0, 4, 4);
        rename.SetResourceReference(Control.ForegroundProperty, "HabitMuted");
        rename.ToolTip = "카테고리 이름 바꾸기";
        AutomationProperties.SetName(rename, "카테고리 이름");
        panel.Children.Add(rename);
        return panel;
    }

    private Button Chip(string key)
    {
        var name = Label(key == AllCategories ? "전체" : categories.NameOf(key), "HabitText");
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.MaxWidth = 96;
        var count = Label("0");
        count.FontSize = 11;
        count.Margin = new Thickness(4, 0, 0, 0);
        count.VerticalAlignment = VerticalAlignment.Center;
        var face = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, count } };
        if (key != AllCategories)
            face.Children.Insert(0, new Ellipse { Width = 8, Height = 8, Fill = Swatch(key), Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center });
        var button = RowButton(face, () =>
        {
            colorFilter = key == AllCategories || colorFilter == key ? null : key;
            RefreshList();
        });
        button.MinHeight = 22;
        button.Padding = new Thickness(7, 1, 7, 1);
        button.Margin = new Thickness(0, 0, 4, 4);
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        if (key != AllCategories)
            button.MouseRightButtonUp += (_, args) =>
            {
                ToggleCategoryEditor(key);
                args.Handled = true;
            };
        chips[key] = new(button, name, count);
        return button;
    }

    private void UpdateCategoryChips(IReadOnlyCollection<LocalMemo> shelf)
    {
        foreach (var (key, chip) in chips)
        {
            var count = key == AllCategories ? shelf.Count : shelf.Count(note => note.Color == key);
            var name = key == AllCategories ? "전체" : categories.NameOf(key);
            var selected = key == AllCategories ? colorFilter == null : colorFilter == key;
            chip.Name.Text = name;
            chip.Count.Text = count.ToString(CultureInfo.InvariantCulture);
            chip.Button.SetResourceReference(Control.BorderBrushProperty, selected ? "HabitMint" : "HabitLine");
            chip.Button.Background = selected && key != AllCategories ? Swatch(key, 0x33) : Brushes.Transparent;
            chip.Button.Opacity = count == 0 && !selected ? 0.6 : 1;
            chip.Button.ToolTip = key == AllCategories ? "모든 카테고리 보기" :
                $"{name} 카테고리만 보기 · 오른쪽 클릭으로 이름 바꾸기";
            AutomationProperties.SetName(chip.Button, (key == AllCategories ? "전체 메모" : $"{name} 카테고리 메모") +
                $" {count}개" + (selected ? " · 선택됨" : ""));
        }
    }

    private void OnCategoriesChanged()
    {
        if (disposed) return;
        if (target != null)
        {
            UpdatePaletteNames();
            return;
        }
        foreach (var (color, input) in categoryInputs)
            if (!input.IsKeyboardFocusWithin) input.Text = categories.NameOf(color);
        RefreshList();
    }

    private void UpdatePaletteNames()
    {
        if (palette == null) return;
        var selected = palette.SelectedItem;
        foreach (var item in palette.Items.OfType<ComboBoxItem>())
            if (item.Tag is string color) item.Content = categories.NameOf(color);
        // The closed box shows a copy of the selected item; reselect to show the new name.
        // The same colour does not count as an edit.
        palette.SelectedItem = null;
        palette.SelectedItem = selected;
    }

    private void ToggleCategoryEditor(string? focus)
    {
        if (listTop == null || chipPanel == null) return;
        if (categoryEditor == null)
        {
            categoryEditor = BuildCategoryEditor();
            listTop.Children.Insert(listTop.Children.IndexOf(chipPanel) + 1, categoryEditor);
        }
        else if (focus == null && categoryEditor.Visibility == Visibility.Visible)
        {
            CloseCategoryEditor();
            return;
        }
        foreach (var (color, input) in categoryInputs)
            if (!input.IsKeyboardFocusWithin) input.Text = categories.NameOf(color);
        categoryEditor.Visibility = Visibility.Visible;
        var field = categoryInputs[focus ?? Colors.Keys.First()];
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (disposed || !field.IsVisible) return;
            field.Focus();
            field.SelectAll();
        }, DispatcherPriority.Input);
    }

    private StackPanel BuildCategoryEditor()
    {
        var grid = new Grid { ColumnDefinitions = { new(), new() } };
        var index = 0;
        foreach (var color in Colors.Keys)
        {
            if (index % 2 == 0) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var input = Input(MemoCategoryNames.DefaultName(color) + " 카테고리 이름");
            input.Padding = new Thickness(6, 2, 6, 2);
            input.MaxLength = MemoCategoryNames.MaxLength;
            input.LostKeyboardFocus += (_, _) => CommitCategory(color, input);
            input.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Enter) return;
                CommitCategory(color, input);
                input.SelectAll();
                args.Handled = true;
            };
            var dot = new Ellipse { Width = 9, Height = 9, Fill = Swatch(color), Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center };
            SetDock(dot, Dock.Left);
            var cell = new DockPanel { Margin = new Thickness(0, 0, index % 2 == 0 ? 6 : 0, 4), Children = { dot, input } };
            Grid.SetRow(cell, index / 2);
            Grid.SetColumn(cell, index % 2);
            grid.Children.Add(cell);
            categoryInputs[color] = input;
            index++;
        }
        var done = ActionButton("완료", CloseCategoryEditor, primary: true);
        Compact(done);
        SetDock(done, Dock.Right);
        var hint = Label(account == null ? "이름은 이 PC에 저장돼요. 비우면 색 이름으로 돌아가요." :
            "이름은 계정에 저장돼요. 비우면 색 이름으로 돌아가요.");
        hint.FontSize = 11;
        hint.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel { Margin = new Thickness(0, 0, 0, 4), Children = { grid, new DockPanel { Children = { done, hint } } } };
    }

    private void CommitCategory(string color, TextBox input)
    {
        if (disposed) return;
        if (categories.Rename(color, input.Text, account != null)) account?.SyncCategoryNames(categories);
        var shown = categories.NameOf(color);
        if (input.Text != shown) input.Text = shown;
    }

    private void CloseCategoryEditor()
    {
        if (categoryEditor == null) return;
        foreach (var (color, input) in categoryInputs) CommitCategory(color, input);
        categoryEditor.Visibility = Visibility.Collapsed;
        if (chips.GetValueOrDefault(colorFilter ?? AllCategories) is { } chip) chip.Button.Focus();
    }
}
