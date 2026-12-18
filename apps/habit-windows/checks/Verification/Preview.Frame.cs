using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

namespace Geuttun.Verify;

internal sealed partial class Preview
{
    private Action Connect(ProPigWindow window, WidgetEntry entry, Action otherWindow)
    {
        WidgetSettings? dialog = null;
        var saved = layout.ReadOrUpdate().Placement(entry.Id);
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        var isDock = entry == WidgetEntry.QuickLauncher;
        void Refresh() => dialog?.Refresh(saved, window.WidgetBounds.Size, true, false, false);
        void Update(Action<DesktopWidgetPlacement> change, bool apply = true)
        {
            try
            {
                var next = layout.ReadOrUpdate(value => change(value.Placement(entry.Id))).Placement(entry.Id);
                saved = next;
                if (apply) Present();
                Refresh();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                status.Text = "검증 설정을 저장하지 못했어요. 폴더 권한과 디스크 여유 공간을 확인해 주세요.";
            }
        }
        void Present()
        {
            // A trial without a tray must remain operable and discoverable.
            saved.Window = saved.Window with { ClickThrough = false, HideFromTaskbar = false };
            window.ApplyPresentation(saved);
            if (test)
            {
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Topmost = false;
                window.Opacity = 0;
            }
        }
        void Bounds()
        {
            debounce.Stop();
            if (!window.IsLoaded || window.IsDeckFullscreen || window.ShowingLauncherRecovery || window.WindowState != WindowState.Normal ||
                window.WidgetBounds is not { IsEmpty: false } rect) return;
            var anchor = window.CaptureMonitorAnchor(rect);
            Update(p =>
            {
                p.Left = rect.Left;
                p.Top = rect.Top;
                p.Width = rect.Width;
                p.Height = rect.Height;
                p.LauncherSizing = window.LauncherZoom is double zoom ? new(rect.Width, rect.Height, zoom) : null;
                p.MonitorAnchor = anchor;
            }, false);
        }
        void Resize(Size size)
        {
            if (isDock) size = window.LauncherPreset(size);
            window.SetWidgetSize(size, window.MonitorWorkArea());
            Bounds();
        }
        void Set(Func<WidgetWindowOptions, WidgetWindowOptions> change)
        {
            Update(p =>
            {
                var next = change(p.Window);
                if (next.ClickThrough || next.HideFromTaskbar)
                    status.Text = "검증용 창은 작업 표시줄과 마우스 입력을 유지해요.";
                p.Window = next with { ClickThrough = false, HideFromTaskbar = false };
            });
        }
        void Configure(WidgetSettingsTab tab)
        {
            if (dialog == null)
            {
                dialog = new WidgetSettings(entry, new(Resize,
                    scale => Update(p => p.ScalePercent = scale),
                    (key, visible) => Update(p => p.SetVisible(key, visible)), null,
                    () => Update(p => { p.Window = new(); p.ScalePercent = 100; p.HiddenParts.Clear(); }),
                    Set, () => Reveal(window)));
                dialog.Window.Owner = window;
                dialog.Window.Closed += (_, _) => dialog = null;
            }
            Refresh();
            dialog.SelectTab(tab);
            Reveal(dialog.Window);
        }
        window.AddWidgetMenu(entry, otherWindow, Configure,
            () => Set(p => p with { AlwaysOnTop = !p.AlwaysOnTop }),
            () => Set(p => p with { LockPosition = !p.LockPosition }),
            Resize, () => new[] { Window, dock }.OfType<Window>().Where(peer => peer != window && peer.IsVisible),
            Bounds, Set);
        if (isDock)
        {
            var natural = window.LauncherPreset(ProPigWindow.LauncherBaseSize(1.3));
            window.RestoreLauncherZoom(saved.Width ?? natural.Width, saved.ScalePercent,
                savedHeight: saved.Height ?? natural.Height, sizing: saved.LauncherSizing);
        }
        if (WidgetMonitor.Restore(saved, ProPigWindow.WidgetMonitors()) is { } restored &&
            saved.Width is > 0 && saved.Height is > 0)
        {
            var size = isDock ? window.LauncherExpandedFor(restored.Monitor.Work.Size) :
                WidgetPresentation.FitSize(entry, new Size(saved.Width.Value, saved.Height.Value), restored.Monitor.Work.Size);
            window.PlaceOnWidgetMonitor(restored.Monitor,
                WidgetMonitor.Fit(restored.Monitor.Work, new Rect(restored.Position, size)));
        }
        Present();
        void Schedule(object? _, EventArgs e)
        {
            if (!window.IsLoaded || window.IsDeckFullscreen || window.IsWidgetCollapsed) return;
            debounce.Stop();
            debounce.Start();
        }
        debounce.Tick += (_, _) => Bounds();
        window.LocationChanged += Schedule;
        window.SizeChanged += Schedule;
        window.Closing += (_, _) => Bounds();
        window.Closed += (_, _) => debounce.Stop();
        return () => Configure(WidgetSettingsTab.Behavior);
    }
}
