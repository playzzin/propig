using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal static class GeuttunDeckCatalogDrag
{
    internal const string Format = "ProPig.GeuttunDeck.CatalogAction";

    internal readonly record struct ActionId(string Action, string? Target = null)
    {
        internal string DataId => Target == null ? Action : Action + ":" + Target;
    }

    internal static DataObject CreateData(ActionId id) =>
        new(Format, new MemoryStream(Encoding.UTF8.GetBytes(id.DataId), writable: false), autoConvert: false);

    internal static bool Matches(IDataObject data, ActionId id)
    {
        var expected = Encoding.UTF8.GetBytes(id.DataId);
        return data.TryGetData<MemoryStream>(Format, false, out var stream) && stream?.Length == expected.Length &&
            stream.ToArray().AsSpan().SequenceEqual(expected);
    }

    internal static bool PastThreshold(Point start, Point now) =>
        Math.Abs(now.X - start.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(now.Y - start.Y) >= SystemParameters.MinimumVerticalDragDistance;

    internal static void Wire(Button button, ActionId id)
    {
        Point? start = null;
        button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (_, _) => start = null;
        button.LostMouseCapture += (_, _) => start = null;
        button.Unloaded += (_, _) => start = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { start = null; return; }
            if (start is not { } origin || !PastThreshold(origin, e.GetPosition(button))) return;
            start = null;
            var deck = GeuttunDeckView.CatalogInspectorFor(button);
            if (deck?.CanPlaceCatalogAction() != true) return;
            e.Handled = true;
            if (button.IsMouseCaptured) button.ReleaseMouseCapture();
            deck.DragCatalogAction(id, data => DragDrop.DoDragDrop(button, data, DragDropEffects.Copy));
        };
        button.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            GeuttunDeckView.CatalogInspectorFor(button)?.ApplyCatalogToSelection(id);
        };
    }

}
