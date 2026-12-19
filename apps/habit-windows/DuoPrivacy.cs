using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ProPig.Habits;

// Session-local. Never close an editor, change its placement or save a hidden layout.
internal sealed class DuoPrivacy : INotifyPropertyChanged
{
    public static DuoPrivacy Current { get; } = new();
    public static ICommand Reveal { get; } = new RevealCommand();
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool Active { get; private set; }
    internal void Toggle() => Set(!Active);
    internal void Hide() => Set(true);
    private void Set(bool hide)
    {
        if (Active==hide) return;
        Active=hide;
        PropertyChanged?.Invoke(this,new(nameof(Active)));
        if (!hide) return;
        Keyboard.ClearFocus();
        Mouse.Capture(null);
        // A Popup has a separate top-level HWND and can outlive its placement target.
        foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>().ToArray())
            if (source.Dispatcher.CheckAccess() && !source.IsDisposed && source.RootVisual is UIElement root && root is not Window)
                Dismiss(root);
    }

    private static void Dismiss(DependencyObject node)
    {
        if (node is ContextMenu menu) { menu.IsOpen=false; return; }
        if (node is ToolTip tooltip) { tooltip.IsOpen=false; return; }
        if (node is FrameworkElement { Parent:Popup owner }) { owner.IsOpen=false; return; }
        if (node is not Visual) return;
        for (int i=VisualTreeHelper.GetChildrenCount(node)-1;i>=0;i--)
            if (i<VisualTreeHelper.GetChildrenCount(node)) Dismiss(VisualTreeHelper.GetChild(node,i));
    }

    private sealed class RevealCommand : ICommand
    {
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => Current.Set(false);
        public event EventHandler? CanExecuteChanged { add {} remove {} }
    }
}
