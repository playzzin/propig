using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal static class LauncherSlotShortcuts
{
    internal const string Hint = "Ctrl+클릭 선택 · Ctrl+C 복사 · Ctrl+X 이동 · Ctrl+V 붙여넣기 · Delete 비우기";
    internal const string VacancyHint = "Ctrl+클릭으로 선택한 뒤 Ctrl+V로 붙여넣기";
    internal const string DragHint = "빈칸으로 끌어 이동 · Ctrl+끌기로 복사 · 가장자리에 놓아 순서 변경 · 가운데에 놓아 묶기";

    internal static bool BeyondClick(Point down, Point here, double slack = 5) =>
        Math.Abs(here.X - down.X) > Math.Max(slack, SystemParameters.MinimumHorizontalDragDistance) ||
        Math.Abs(here.Y - down.Y) > Math.Max(slack, SystemParameters.MinimumVerticalDragDistance);

    // Local coordinates are DIPs, including on scaled or rotated layouts.
    internal static bool? InsertAfter(double relative) => relative < .15 ? false : relative > .85 ? true : null;

    // Attach before press / Click handlers. The real button owns focus, so the focus ring,
    // keyboard navigation and the next shortcut always point to the same slot.
    internal static void Attach(Button button, Func<bool> editing)
    {
        bool Selecting() => !editing() && Keyboard.Modifiers == ModifierKeys.Control;
        bool selecting = false;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            selecting = Selecting();
            if (!selecting) return;
            button.Focus();
            // Let Button capture the pointer so Ctrl+drag can start even on a small cell.
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!selecting) return;
            selecting = false;
            // Releasing Ctrl before the mouse must not launch the selected program.
            button.ReleaseMouseCapture();
            e.Handled = true;
        };
        button.Click += (_, e) =>
        {
            if (!Selecting()) return;
            button.Focus();
            e.Handled = true;
        };
    }
}
