using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

// Keep the original MenuItems, commands, checks and keyboard behaviour in both widgets.
internal static class WidgetFlyout
{
    // ContextMenu's Popup looks up resources from the placement target. Keeping this
    // on the deck and launcher roots avoids waiting on an animated presentation
    // on an inactive display, without changing motion elsewhere in the app.
    internal static void UseImmediateMenus(FrameworkElement owner)
    {
        owner.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
        owner.Resources[SystemParameters.ToolTipPopupAnimationKey] = PopupAnimation.None;
    }

    private sealed class MenuGlyph : TextBlock
    {
        // The menu's label already carries its accessible name.
        protected override System.Windows.Automation.Peers.AutomationPeer? OnCreateAutomationPeer() => null;
    }

    internal static TextBlock? Icon(string? symbol)
    {
        if (symbol == null) return null;
        var glyph = new MenuGlyph
        {
            FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Text = symbol, FontSize = 13, IsHitTestVisible = false
        };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        return glyph;
    }

    internal static void Attach(ContextMenu menu, bool deckKeys = false)
    {
        menu.SetResourceReference(FrameworkElement.StyleProperty, deckKeys ? "DeckWindowMenu" : "WidgetFlyoutMenu");
        // Key menus rebuild their items on every opening. Run after the owner has populated them.
        menu.Opened += (_, _) => StyleItems(menu, deckKeys ? "DeckMenuKey" : "WidgetFlyoutItem");
    }

    private static void StyleItems(ItemsControl parent, string style)
    {
        bool deckKeys = style == "DeckMenuKey";
        foreach (var item in parent.Items)
        {
            if (item is Separator line)
                line.SetResourceReference(FrameworkElement.StyleProperty, "WidgetFlyoutGap");
            if (item is not MenuItem entry) continue;
            entry.SetResourceReference(FrameworkElement.StyleProperty, style);
            if (deckKeys && entry.Icon is TextBlock glyph)
            {
                glyph.FontSize = 19;
                glyph.ClearValue(TextBlock.ForegroundProperty);
            }
            if (!entry.HasItems) continue;
            entry.RemoveHandler(Keyboard.KeyDownEvent, OpenSubmenu);
            entry.AddHandler(Keyboard.KeyDownEvent, OpenSubmenu, true);
            StyleItems(entry, deckKeys ? "DeckMenuChoice" : "WidgetFlyoutItem");
        }
    }

    private static readonly KeyEventHandler OpenSubmenu = (sender, e) =>
    {
        if (sender is not MenuItem item || e.Key is not (Key.Right or Key.Enter or Key.Space) ||
            !ReferenceEquals(e.OriginalSource, item) || !item.IsEnabled) return;
        item.IsSubmenuOpen = true;
        e.Handled = true;
        item.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (item.IsSubmenuOpen && item.IsKeyboardFocused) item.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled && m.IsVisible)?.Focus();
        }));
    };
}
