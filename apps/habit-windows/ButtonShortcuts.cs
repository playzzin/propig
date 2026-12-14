using System.Windows.Input;

namespace ProPig.Habits;

internal static class ButtonShortcuts
{
    // Only exact combinations. Do not turn AltGr, Ctrl+Shift or a shortcut recorder into edits.
    internal static Key Transfer(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.C or Key.X or Key.V or Key.Z, ModifierKeys.Control) => key,
        (Key.Insert, ModifierKeys.Control) => Key.C,
        (Key.Insert, ModifierKeys.Shift) => Key.V,
        _ => Key.None
    };
}
