using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace ProPig.Habits;

internal static class GeuttunDeckCatalogDrag
{
    internal const string Format = "ProPig.GeuttunDeck.CatalogAction";

    internal readonly record struct ActionId(string Action, string? Target = null)
    {
        internal string DataId => Target == null ? Action : Action + ":" + Target;
    }

    internal sealed record ModalEditor(Window Window, GeuttunDeckView Deck, int Slot, GeuttunDeckEditor.KeyForm Form);

    private static readonly ConditionalWeakTable<Window, ModalEditor> Editors = new();

    internal static void ConnectEditor(Window window, GeuttunDeckView deck, int slot, GeuttunDeckEditor.KeyForm form) =>
        Editors.AddOrUpdate(window, new(window, deck, slot, form));

    internal static bool IsCurrent(ModalEditor editor) =>
        Editors.TryGetValue(editor.Window, out var active) && ReferenceEquals(active, editor);

    internal static ModalEditor? EditorFor(DependencyObject source) =>
        Window.GetWindow(source) is { } window && Editors.TryGetValue(window, out var editor) &&
        editor.Form.Content.IsAncestorOf(source) ? editor : null;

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
            var modal = EditorFor(button);
            var deck = modal?.Deck ?? GeuttunDeckView.CatalogInspectorFor(button);
            if (deck?.CanPlaceCatalogAction(modal) != true) return;
            e.Handled = true;
            if (button.IsMouseCaptured) button.ReleaseMouseCapture();
            deck.DragCatalogAction(id, modal, data => DragDrop.DoDragDrop(button, data, DragDropEffects.Copy));
        };
        button.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            var modal = EditorFor(button);
            (modal?.Deck ?? GeuttunDeckView.CatalogInspectorFor(button))?.ApplyCatalogToSelection(id, modal);
        };
    }

    internal static DragDropEffects WithDeckVisible(ModalEditor? editor, Func<DragDropEffects> drag)
    {
        if (editor == null) return drag();
        if (editor.Window.Owner is not { } owner) return DragDropEffects.None;
        var dialog = new WindowInteropHelper(editor.Window);
        var hwnd = dialog.Handle;
        var deck = new WindowInteropHelper(owner);
        var deckHandle = deck.Handle;
        if (hwnd == 0 || deckHandle == 0) return DragDropEffects.None;

        // Give Windows an enabled owner to activate before hiding the active dialog.
        var wasEnabled = IsWindowEnabled(deckHandle);
        var hidden = false;
        try
        {
            if (!wasEnabled) EnableWindow(deckHandle, true);
            if (!IsWindowEnabled(deckHandle)) return DragDropEffects.None;
            hidden = SetWindowPos(hwnd, 0, 0, 0, 0, 0, KeepPlacement | HideWindow);
            return hidden ? drag() : DragDropEffects.None;
        }
        finally
        {
            try
            {
                if (hidden && dialog.Handle == hwnd && SetWindowPos(hwnd, 0, 0, 0, 0, 0, KeepPlacement | ShowWindow) &&
                    !editor.Window.Activate() && !SetForegroundWindow(hwnd))
                {
                    var flash = new FlashInfo
                    {
                        Size = (uint)Marshal.SizeOf<FlashInfo>(),
                        Window = editor.Window.ShowInTaskbar || deck.Handle != deckHandle ? hwnd : deckHandle,
                        Flags = FlashCaptionAndTaskbar,
                        Count = 3
                    };
                    FlashWindowEx(ref flash);
                }
            }
            finally
            {
                // Closing during OLE lets ShowDialog restore the owner itself.
                if (!wasEnabled && dialog.Handle == hwnd && deck.Handle == deckHandle)
                    EnableWindow(deckHandle, false);
            }
        }
    }

    private const uint KeepPlacement = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0200;
    private const uint ShowWindow = 0x0040;
    private const uint HideWindow = 0x0080;
    private const uint FlashCaptionAndTaskbar = 0x0003;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        internal uint Size;
        internal nint Window;
        internal uint Flags;
        internal uint Count;
        internal uint Timeout;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern bool EnableWindow(nint window, bool enable);
}
