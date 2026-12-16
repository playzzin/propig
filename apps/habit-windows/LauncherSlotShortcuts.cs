using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal static class LauncherSlotShortcuts
{
    internal const string Hint = "Ctrl+클릭 선택 · Ctrl+C 복사 · Ctrl+X 이동 · Ctrl+V 붙여넣기 · Delete 비우기";
    internal const string VacancyHint = "Ctrl+클릭으로 선택한 뒤 Ctrl+V로 붙여넣기";

    // Attach before press / Click handlers. The real button owns focus, so the focus ring,
    // keyboard navigation and the next shortcut always point to the same slot.
    internal static void Attach(Button button, Func<bool> editing, bool keepDrag = false)
    {
        bool Selecting() => !editing() && Keyboard.Modifiers == ModifierKeys.Control;
        bool selecting = false;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            selecting = Selecting();
            if (!selecting) return;
            button.Focus();
            // The dock also uses Ctrl+drag to copy. Let it capture the pointer and start a drag.
            if (!keepDrag) e.Handled = true;
        };
        if (keepDrag)
        {
            button.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (!selecting) return;
                selecting = false;
                // Releasing Ctrl before the mouse must not launch the selected program.
                button.ReleaseMouseCapture();
                e.Handled = true;
            };
        }
        button.Click += (_, e) =>
        {
            if (!Selecting()) return;
            button.Focus();
            e.Handled = true;
        };
    }
}
