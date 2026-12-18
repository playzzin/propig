using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ProPig.Habits;

internal static class DuoCharacter
{
    // A drag or lost capture cancels the hold. A popup-owning button handles its own double click on release.
    internal static void Attach(Button button, Func<bool> ready, Action? search, Action settings)
    {
        var hold = new DispatcherTimer(DispatcherPriority.Input,button.Dispatcher) { Interval=TimeSpan.FromMilliseconds(600) };
        Point? origin = null;
        void Stop() { hold.Stop(); origin=null; }
        hold.Tick += (_,_) =>
        {
            Stop();
            if (!button.IsVisible || !button.IsMouseCaptured || !button.IsPressed ||
                Mouse.LeftButton!=MouseButtonState.Pressed || !ready()) return;
            button.ReleaseMouseCapture();
            settings();
        };
        button.PreviewMouseLeftButtonDown += (_,e) =>
        {
            Stop();
            if (!ready() || Keyboard.Modifiers != ModifierKeys.None) return;
            if (search != null && e.ClickCount == 2)
            {
                e.Handled=true;
                button.Dispatcher.InvokeAsync(()=> { if (button.IsVisible && ready()) search(); },DispatcherPriority.Input);
                return;
            }
            origin=e.GetPosition(button);
            hold.Start();
        };
        button.PreviewMouseMove += (_,e) =>
        {
            if (origin is not { } start) return;
            var diff=e.GetPosition(button)-start;
            if (Math.Abs(diff.X)>=SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(diff.Y)>=SystemParameters.MinimumVerticalDragDistance) Stop();
        };
        button.PreviewMouseLeftButtonUp += (_,_)=>Stop();
        button.LostMouseCapture += (_,_)=>Stop();
        button.Unloaded += (_,_)=>Stop();
    }
}

internal sealed partial class ProPigWindow
{
    internal bool CharacterReady => IsXlCharacterEnabled && CurrentDeck is { IsLoaded:true } && !IsWidgetCollapsed;
    internal void SearchDeck()
    {
        if (!CharacterReady) return;
        if (XlCharacterPicker is { IsOpen:true } picker) picker.IsOpen=false;
        CurrentDeck!.SearchFromCharacter();
    }

    internal void ReactToEdit(bool warning)
    {
        if (!CharacterReady || !ShowHeaderCharacter || SystemParameters.HighContrast || !SystemParameters.ClientAreaAnimation ||
            Template?.FindName("SettingsButton",this) is not WidgetCharacterButton { IsVisible:true } face ||
            face.Template?.FindName("Character",face) is not Image image ||
            QuickLauncherCompanion.Portrait(warning ? "geuttun-think" : "geuttun-cheer") is not {} pose) return;
        var change = new ObjectAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1050),
            FillBehavior=FillBehavior.Stop };
        change.KeyFrames.Add(new DiscreteObjectKeyFrame(pose, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        change.Freeze();
        image.BeginAnimation(Image.SourceProperty,change,HandoffBehavior.SnapshotAndReplace);
    }
}

internal sealed partial class GeuttunDeckView
{
    internal void SearchFromCharacter()
    {
        if (!ShelfOpen && CanLocate && !FinderPopup.IsOpen) OpenFinder();
    }
}
