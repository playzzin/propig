using System.Windows;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private bool ShelfOpen => ShelfHost.Visibility == Visibility.Visible;
    internal bool? VisibleShelf => ShelfOpen && ShelfHost.Content is GeuttunShelfPanel p ? p.Images : null;
    internal bool ShelfBusy => ShelfOpen && ShelfHost.Content is GeuttunShelfPanel { Busy: true };
    internal bool CanVisitShelf => !ShelfBusy && !editing && !launching && !RegistrationInProgress &&
        !editorDialogOpen && !InWidgetSettings && (ShelfOpen || !IsXLDropDownOpen);
    internal Action? DismissShelfVisit { get; set; }

    internal void VisitShelf(bool? images)
    {
        if (VisibleShelf == images || !CanVisitShelf) return;
        if (images is bool showImages) OpenShelf(showImages);
        else ReturnToKeys();
    }

    private void LeaveShelf()
    {
        if (DismissShelfVisit is { } dismiss) dismiss();
        else ReturnToKeys();
    }
    internal Func<Func<bool>, bool>? PasteShelfItem { get; set; }
    internal Func<string?>? PasteDestination { get; set; }
    internal ShelfClipboardAccess? ShelfAccess { get; init; }

    private void ConfigureShelves()
    {
        ImagePage.Click += (_, _) => OpenShelf(images: true);
        ClipPage.Click += (_, _) => OpenShelf(images: false);
        Layout.SizeChanged += (_, _) => FitShelfTabs();
        Loaded += (_, _) =>
        {
            if (ShelfHost.Content != null || Window.GetWindow(this) is not { } window) return;
            FitShelfTabs();
            var panel = new GeuttunShelfPanel(window, new GeuttunShelfStore(store.FilePath),
                () => IsLoaded && current(), LeaveShelf, ShelfAccess ?? new ShelfClipboardAccess
                {
                    Paste = valid => PasteShelfItem?.Invoke(valid) == true,
                    Destination = () => PasteDestination?.Invoke()
                })
            {
                LinkCount = id => state == null ? 0 : state.Pages
                    .Concat(state.Profiles?.SelectMany(profile => profile.Pages ?? []) ?? [])
                    .SelectMany(page => page.Keys.Values)
                    .Count(key => key.Action == GeuttunDeckActions.Shelf &&
                        Guid.TryParseExact(key.Target, "N", out var target) && target == id)
            };
            panel.RecordingChanged += ShowRecording;
            ShelfHost.Content = panel;
        };
        Unloaded += (_, _) =>
        {
            if (ShelfHost.Content is GeuttunShelfPanel panel)
            {
                panel.RecordingChanged -= ShowRecording;
                panel.Dispose();
            }
            ShowRecording(false);
            ShelfHost.Content = null;
            ShelfHost.Visibility = Visibility.Collapsed;
            Layout.Visibility = Visibility.Visible;
        };
        base.PreviewKeyDown += (_, e) =>
        {
            if (ShelfOpen && !e.Handled && ShelfHost.Content is GeuttunShelfPanel panel) panel.KeyInput(e);
        };
    }

    private void ShowRecording(bool enabled)
    {
        RecordDot.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        ClipPage.ToolTip = (enabled ? "클립보드 · 복사 기록 중 (열어서 끄기)" : "클립보드 · 즐겨찾기와 최근 복사") +
            "  ·  " + GeuttunXLSummonHotkey.ClipsShortcut;
        ImagePage.ToolTip = "이미지 보관함  ·  " + GeuttunXLSummonHotkey.ImagesShortcut;
    }

    private void FitShelfTabs()
    {
        ShelfTabs.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        // Short touch screens dock the header beside the keys. The deck's total
        // width no longer tells us how much room is left for the profile picker.
        var wide = !sideTools && Layout.ActualWidth >= (ProfileRail.Visibility == Visibility.Visible ? 865 : 715);
        ImageLabel.Visibility = ClipLabel.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenShelf(bool images)
    {
        if (!IsLoaded || !current() || editing || launching || RegistrationInProgress || editorDialogOpen ||
            ShelfHost.Content is not GeuttunShelfPanel panel) return;
        CloseFinder();
        GridPicker.IsOpen = false;
        CancelSequence();
        ShelfHost.Visibility = Visibility.Visible;
        Layout.Visibility = Visibility.Collapsed;
        UpdateXLLiveActivity();
        panel.Open(images);
    }

    private void ReturnToKeys()
    {
        if (ShelfHost.Content is not GeuttunShelfPanel panel) return;
        panel.Leave();
        ShelfHost.Visibility = Visibility.Collapsed;
        Layout.Visibility = Visibility.Visible;
        UpdateXLLiveActivity();
        autoProfiles?.Refresh(state);
        (panel.Images ? ImagePage : ClipPage).Focus();
    }
}
