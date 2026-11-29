using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly DesktopWidgetLayer widgetLayer = new();
    private readonly WidgetLayoutStore layoutStore;
    private DesktopLayout savedLayout = new();
    private readonly Dictionary<string, Rect> changedBounds = new();
    private readonly Dictionary<(WidgetEntry Entry, string? Uid), bool> changedActive = new();
    private readonly Dictionary<string, Size> changedSizes = new();
    private readonly Dictionary<string, int> changedScales = new();
    private readonly Dictionary<(string Id, string Part), bool> changedParts = new();
    private readonly Dictionary<string, WidgetWindowOptions> changedWindowOptions = new();
    private readonly DispatcherTimer savePlacement = new();
    private WidgetSettings? settings;
    private WidgetTray? tray;
    private bool exiting;
    private bool suspendingWidgets;

    private async Task StartAsync(bool startup)
    {
        try
        {
            choices = preferences.ReadOrUpdate(() => new());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        try { savedLayout = layoutStore.ReadOrUpdate(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read desktop widget layout: {0}", error.Message);
        }
        savePlacement.Tick += (_, _) => FlushPlacement();
        tray = new WidgetTray(ShowDashboard, ShowManager, AvailableWidgets, IsWidgetOpen, ToggleManagedWidget, ExitApp);
        if (!startup) ShowMain();
        var createShortcut = CreateDesktopShortcut(showResult: false, preserveMissing: choices.DesktopShortcutCreated);
        await Run(async () =>
        {
            try { await firebase.RestoreAsync(); }
            finally
            {
                SessionRestored = true;
                if (!exiting) RestoreWidgets();
            }
            if (!exiting) await Read();
        }, "연결을 확인하지 못했습니다.");
        if (exiting) return;
        refresh.Start();
        _ = pcWidgets.Refresh();
        await createShortcut;
    }

    internal async void ActivatePanel(string id)
    {
        if (id == "main") { ShowManager(); return; }
        if (!SessionRestored) { pendingPanel = id; ShowMain(); return; }
        var settingsEntry = PcWidgetWindows.SettingsEntry(id);
        if ((settingsEntry ?? WidgetEntry.ById(id)) is { } entry && entry.CanOpen(firebase.Uid))
        {
            pendingPanel = null;
            if (settingsEntry != null)
                ShowWidgetSettings(entry, main.IsVisible && main.WindowState != WindowState.Minimized ? main : null);
            else OpenMenuWidget(entry);
            return;
        }
        if (firebase.Uid is not string uid)
        {
            pendingPanel = id;
            ShowMain();
            PaintMain();
            return;
        }
        pendingPanel = null;
        if (id.Split('/') is ["press", var device, var revision, var slot] && PcWidgetWindows.ValidKey(revision,slot,out var layout,out var key))
        {
            ShowMain();
            OpenDesktopWidget(DesktopSurface.MiraBox, "MiraBox");
            var owner = desktopWidgets.GetValueOrDefault(DesktopSurface.MiraBox) ?? main;
            var message = pcWidgets.PressKey(owner, uid, layout, key, device);
            MessageBox.Show(owner,message,"그뚠뎃 · MiraBox");
            return;
        }
        if (id.Split('/') is ["dock", var target] && PcWidgetActions.Names.TryGetValue(target,out var label))
        {
            ShowMain();
            if (MessageBox.Show(main,$"이 PC에서 ‘{label}’ 동작을 열까요?","그뚠뎃 · 바로가기", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes && firebase.Uid == uid)
            {
                var result = await pcWidgets.Execute(target, main, uid);
                if (result != "Windows에 요청했습니다.") MessageBox.Show(main,result,"그뚠뎃 · 바로가기");
            }
            return;
        }
    }

    private static void OpenWebApp(string path)
    {
        try { Process.Start(new ProcessStartInfo(FirebaseHabits.WebOrigin + path) { UseShellExecute = true }); }
        catch (Win32Exception)
        {
            MessageBox.Show("기본 브라우저를 열지 못했습니다.", "그뚠뎃", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenDesktopWidget(DesktopSurface surface, string surfaceName, bool activate = true, bool restore = false,
        MemoWindowTarget? memo = null)
    {
        var market = surface == DesktopSurface.Market;
        if (market && !SessionRestored) { pendingPanel = "market"; return; }
        var uid = firebase.Uid;
        var guestClock = uid == null && surface is DesktopSurface.Clock or DesktopSurface.Calendar;
        if (lifetime.IsCancellationRequested || (!market && !guestClock && uid == null)) return;
        var existing = memo == null ? desktopWidgets.GetValueOrDefault(surface) : memoWindows.GetValueOrDefault(memo.Id);
        if (existing != null)
        {
            if (!activate) return;
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var entry = WidgetEntry.ForSurface(surface);
        var notePlacement = memo != null && uid != null ? $"memo/{PublicWidgetView.AccountProfileName(uid)}/{memo.Id}" : null;
        var placement = savedLayout.Placement(notePlacement ?? entry.Id);
        var area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        const int minWidth = 240, minHeight = 230;
        var initialSize = WidgetPresentation.DefaultSize(entry);
        var window = new ProPigWindow($"그뚠뎃 {surfaceName} 위젯",
            RestoreDimension(placement.Width, initialSize.Width, minWidth, area.Width),
            RestoreDimension(placement.Height, initialSize.Height, minHeight, area.Height), surfaceName);
        window.MinWidth = minWidth;
        window.MinHeight = minHeight;
        window.ShowActivated = activate;
        var restoredPosition = RestoreWidgetPosition(window, placement);
        if (!restoredPosition && memo != null)
        {
            var work = desktopWidgets.GetValueOrDefault(DesktopSurface.Memo) is ProPigWindow list
                ? list.MonitorWorkArea() : SystemParameters.WorkArea;
            var offset = (memoWindows.Count % 7) * 24;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = Math.Clamp(work.Left + (work.Width - window.Width) / 2 + offset, work.Left, Math.Max(work.Left, work.Right - window.Width));
            window.Top = Math.Clamp(work.Top + (work.Height - window.Height) / 2 + offset, work.Top, Math.Max(work.Top, work.Bottom - window.Height));
        }
        else if (!restoredPosition) PlaceNewWidget(window);

        if (market) window.AddWidgetAction("웹에서 보기", () => OpenWebApp("/propig/market"));
        else if (memo == null) window.AddWidgetAction("앱 열기", ShowDashboard);
        var body = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        window.Content = body;

        IDisposable? renderer = null;
        if (uid != null && !market && PcWidgetWindows.PanelId(surface) != null)
            window.AddWidgetAction("PC 연결 설정", () =>
            {
                if (renderer is DesktopWorkspace workspace) _ = workspace.OpenPcConnectionSettings();
            });
        void AttachRenderer()
        {
            renderer?.Dispose();
            if ((market && uid == null) || guestClock)
            {
                var view = new PublicWidgetView(surface, surfaceName, firebase.DataDirectory, AttachRenderer, uid);
                renderer = view;
                body.Content = view;
            }
            else
            {
                var view = new DesktopWorkspace(firebase, uid!, surface, AttachRenderer, ReconnectWorkspace,
                    recordsChanged: NotifyHabitWrite, openWidget: OpenMenuWidget, pcWidgets: pcWidgets,
                    openMemo: OpenMemoWindow, memo: memo);
                renderer = view;
                body.Content = view;
            }
        }

        if (memo != null)
        {
            var closing = false;
            async void CloseMemo(object? sender, CancelEventArgs args)
            {
                if (exiting || suspendingWidgets || firebase.Uid != uid || renderer is not DesktopWorkspace view) return;
                args.Cancel = true;
                if (closing) return;
                closing = true;
                await Task.Yield();
                await view.FlushMemoAsync();
                if (memoWindows.GetValueOrDefault(memo.Id) != window) return;
                window.Closing -= CloseMemo;
                window.Close();
            }
            window.Closing += CloseMemo;
        }
        window.Closed += (_, _) =>
        {
            body.Content = null;
            renderer?.Dispose();
            if (memo == null) desktopWidgets.Remove(surface);
            else memoWindows.Remove(memo.Id);
            manager.Refresh();
        };

        if (memo == null) desktopWidgets.Add(surface, window);
        else memoWindows.Add(memo.Id, window);
        AttachRenderer();
        ShowWidget(window, entry, restore, restoredPosition, notePlacement);
    }

    internal void OpenMemoWindow(MemoWindowTarget memo) => OpenDesktopWidget(DesktopSurface.Memo, "메모", memo: memo);

    private void CloseDesktopWidgets()
    {
        suspendingWidgets = true;
        try
        {
            foreach (var window in desktopWidgets.Values.Concat(memoWindows.Values).ToArray()) window.Close();
        }
        finally { suspendingWidgets = false; }
    }

    private static double RestoreDimension(double? saved, double defaultSize, double minimum, double available) =>
        Math.Clamp(saved is double size && double.IsFinite(size) ? size : defaultSize, minimum, Math.Max(minimum, available));

    private IEnumerable<WidgetEntry> AvailableWidgets() =>
        WidgetEntry.All.Where(entry => SessionRestored && entry.CanOpen(firebase.Uid));

    private Window? WidgetWindow(WidgetEntry entry) =>
        entry.Surface is DesktopSurface surface ? desktopWidgets.GetValueOrDefault(surface) : widget;

    private bool IsWidgetOpen(WidgetEntry entry) => WidgetWindow(entry) != null;

    private void ToggleWidgetPin(WidgetEntry entry) =>
        SetWindowOptions(entry, options => options with { AlwaysOnTop = !options.AlwaysOnTop });

    private void SetWindowOptions(WidgetEntry entry, Func<WidgetWindowOptions, WidgetWindowOptions> change)
    {
        if (exiting || !entry.CanOpen(firebase.Uid)) return;
        var placement = savedLayout.Placement(entry.Id);
        placement.Window = change(placement.Window);
        changedWindowOptions[entry.Id] = placement.Window;
        if (WidgetWindow(entry) is ProPigWindow open) open.ApplyPresentation(placement);
        FlushPlacement();
        RefreshSettings(entry);
        manager.Refresh();
    }

    private void OpenManagedWidget(WidgetEntry entry, bool restore = false, bool activate = false)
    {
        if (exiting || !SessionRestored || !entry.CanOpen(firebase.Uid)) return;
        if (entry.Surface is DesktopSurface surface) OpenDesktopWidget(surface, entry.Label, activate, restore);
        else OpenHabitWidget(activate, restore);
    }

    private void ToggleManagedWidget(WidgetEntry entry)
    {
        if (IsWidgetOpen(entry)) CloseManagedWidget(entry);
        else OpenManagedWidget(entry, activate: true);
    }

    private void CloseManagedWidget(WidgetEntry entry)
    {
        if (WidgetWindow(entry) is ProPigWindow open) open.RequestClose();
    }

    private void RestoreWidgets()
    {
        foreach (var entry in WidgetEntry.ToRestore(savedLayout, firebase.Uid).ToArray())
            OpenManagedWidget(entry, restore: true);
        manager.Refresh();
        if (pendingPanel is string id) ActivatePanel(id);
    }

    private void SuspendAccountWidgets()
    {
        settings?.Window.Close();
        widget?.Close();
        CloseDesktopWidgets();
    }

    private void ShowManager() => NavigateMain(dashboard: false);

    private void ShowDashboard() => NavigateMain(dashboard: true);

    private void NavigateMain(bool dashboard)
    {
        if (exiting) return;
        configureWidget = false;
        showDashboard = dashboard && firebase.Uid != null;
        if (main.IsVisible) PaintMain();
        ShowMain();
    }

    private void ShowWidgetSettings(WidgetEntry entry) => ShowWidgetSettings(entry, null);

    private void ShowWidgetSettings(WidgetEntry entry, Window? owner)
    {
        if (exiting || !entry.CanOpen(firebase.Uid)) return;
        if (settings?.Entry != entry)
        {
            settings?.Window.Close();
            void Apply()
            {
                FlushPlacement();
                if (WidgetWindow(entry) is ProPigWindow window) window.ApplyPresentation(savedLayout.Placement(entry.Id));
                if (entry == WidgetEntry.Habit && widget != null) PaintWindow(compact: true);
                RefreshSettings(entry);
            }
            settings = new WidgetSettings(entry, size => ResizeWidget(entry, size),
                percent => { changedScales[entry.Id] = percent; Apply(); },
                (part, visible) => { changedParts[(entry.Id, part)] = visible; Apply(); },
                () =>
                {
                    changedScales[entry.Id] = 100;
                    foreach (var part in WidgetPresentation.Parts(entry.Id)) changedParts[(entry.Id, part.Key)] = true;
                    changedParts[(entry.Id, WidgetPresentation.Toolbar)] = true;
                    Apply();
                }, change => SetWindowOptions(entry, change), entry == WidgetEntry.Habit ? ChooseHabits : null);
            settings.Window.Owner = owner
                ?? (WidgetWindow(entry) is { IsVisible: true, WindowState: not WindowState.Minimized } parent ? parent : null)
                ?? (main.IsVisible && main.WindowState != WindowState.Minimized ? main : null);
            if (settings.Window.Owner != null) settings.Window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            settings.Window.Closed += (_, _) => settings = null;
            RefreshSettings(entry);
            settings.Window.Show();
        }
        if (settings.Window.WindowState == WindowState.Minimized) settings.Window.WindowState = WindowState.Normal;
        settings.Window.Activate();
    }

    private void RefreshSettings(WidgetEntry entry)
    {
        if (settings?.Entry != entry) return;
        var placement = savedLayout.Placement(entry.Id);
        var size = WidgetPresentation.DefaultSize(entry);
        if (placement is { Width: double w, Height: double h } && w > 0 && h > 0 && double.IsFinite(w) && double.IsFinite(h))
            size = new Size(w, h);
        if (WidgetWindow(entry) is ProPigWindow { IsLoaded: true } open && !open.WidgetBounds.IsEmpty) size = open.WidgetBounds.Size;
        settings.Refresh(placement, size);
    }

    private void ChooseHabits()
    {
        configureWidget = true;
        ShowMain();
        PaintMain();
    }

    private void ResizeWidget(WidgetEntry entry, Size requested)
    {
        var window = WidgetWindow(entry) as ProPigWindow;
        var work = window?.MonitorWorkArea() ?? SystemParameters.WorkArea;
        var size = new Size(Math.Min(requested.Width, work.Width), Math.Min(requested.Height, work.Height));
        window?.SetWidgetSize(size, work);
        changedSizes[entry.Id] = size;
        FlushPlacement();
        RefreshSettings(entry);
    }

    private Menu CreateWidgetsMenu()
    {
        var menu = new Menu { Background = Brushes.Transparent };
        var widgets = new MenuItem { Header = "위젯", Foreground = Brushes.White };
        menu.Items.Add(widgets);
        void AddAction(string name, Action action)
        {
            var item = new MenuItem { Header = name, Foreground = SystemColors.MenuTextBrush };
            item.Click += (_, _) => action();
            widgets.Items.Add(item);
        }
        AddAction("위젯 관리…", ShowManager);
        widgets.Items.Add(new Separator());
        var toggles = new List<(WidgetEntry Entry, MenuItem Item)>();
        foreach (var entry in AvailableWidgets())
        {
            var item = new MenuItem { Header = entry.Label, IsCheckable = true, IsChecked = IsWidgetOpen(entry),
                Foreground = SystemColors.MenuTextBrush };
            AutomationProperties.SetHelpText(item, "선택하면 이 위젯을 열거나 닫습니다.");
            item.Click += (_, _) => { ToggleManagedWidget(entry); item.IsChecked = IsWidgetOpen(entry); };
            widgets.Items.Add(item);
            toggles.Add((entry, item));
        }
        widgets.Items.Add(new Separator());
        if (firebase.Uid != null && !configureWidget)
            AddAction("습관 위젯 설정", ChooseHabits);
        var startup = WidgetStartup.CreateMenuItem(applicationId != null);
        widgets.Items.Add(startup);
        if (applicationId != null) AddAction("바탕화면 바로가기 만들기", () => _ = CreateDesktopShortcut(showResult: true));
        widgets.Items.Add(new Separator());
        AddAction("그뚠뎃 종료", ExitApp);
        widgets.SubmenuOpened += async (_, _) =>
        {
            foreach (var (entry, item) in toggles) item.IsChecked = IsWidgetOpen(entry);
            await WidgetStartup.RefreshAsync(startup, applicationId != null);
        };
        return menu;
    }

    private IEnumerable<Window> WidgetWindows() =>
        desktopWidgets.Values.Concat(memoWindows.Values).Concat(widget is { } habit ? [habit] : []);

    private void PlaceNewWidget(ProPigWindow window)
    {
        var work = ((ProPigWindow)main).MonitorWorkArea();
        var occupied = WidgetWindows().Where(peer => peer != window && peer.IsVisible && peer.WindowState != WindowState.Minimized)
            .Select(peer => new Rect(peer.Left, peer.Top, peer.ActualWidth, peer.ActualHeight)).ToArray();
        var position = InitialWidgetPosition(work, new Size(window.Width, window.Height), occupied);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = position.X;
        window.Top = position.Y;
    }

    internal static Point InitialWidgetPosition(Rect work, Size size, IReadOnlyList<Rect> occupied)
    {
        const double gap = 12;
        var left = work.Left + gap;
        var top = work.Top + gap;
        var right = Math.Max(left, work.Right - size.Width - gap);
        var bottom = Math.Max(top, work.Bottom - size.Height - gap);
        Point[] corners = [new(right, top), new(left, top), new(right, bottom), new(left, bottom)];
        foreach (var corner in corners)
            if (!occupied.Any(bounds => bounds.IntersectsWith(new Rect(corner, size)))) return corner;

        return new Point(Math.Max(left, right - Math.Min(occupied.Count, 8) * 24),
            Math.Min(bottom, top + Math.Min(occupied.Count, 8) * 24));
    }

    private static bool RestoreWidgetPosition(ProPigWindow window, DesktopWidgetPlacement placement)
    {
        if (placement.Left is not double left || placement.Top is not double top ||
            !double.IsFinite(left) || !double.IsFinite(top)) return false;
        var dpi = VisualTreeHelper.GetDpi(window);
        foreach (var monitor in System.Windows.Forms.Screen.AllScreens)
        {
            var work = monitor.WorkingArea;
            var x = left * dpi.DpiScaleX;
            var y = top * dpi.DpiScaleY;
            if (x < work.Left || y < work.Top || x >= work.Right || y >= work.Bottom) continue;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = Math.Min(left, Math.Max(work.Left / dpi.DpiScaleX, work.Right / dpi.DpiScaleX - window.Width));
            window.Top = Math.Min(top, Math.Max(work.Top / dpi.DpiScaleY, work.Bottom / dpi.DpiScaleY - window.Height));
            return true;
        }
        return false;
    }

    private void ShowWidget(ProPigWindow window, WidgetEntry entry, bool restore, bool restoredPosition, string? detachedPlacement = null)
    {
        window.UseWidgetFrame();
        var uid = firebase.Uid;
        widgetLayer.Track(window);
        var placementId = detachedPlacement ?? entry.Id;
        var initial = savedLayout.Placement(placementId);
        var hasSavedBounds = restoredPosition && initial.Left == window.Left && initial.Top == window.Top
            && initial.Width == window.Width && initial.Height == window.Height;
        Rect? observed = null;
        bool RememberBounds()
        {
            var bounds = window.WidgetBounds;
            if (bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
                bounds.Width <= 0 || bounds.Height <= 0 || observed == bounds) return false;
            var changed = observed.HasValue || !hasSavedBounds;
            observed = bounds;
            if (changed)
            {
                changedBounds[placementId] = bounds;
                changedSizes.Remove(placementId);
            }
            return changed;
        }
        void PlacementChanged(object? sender, EventArgs e)
        {
            if (!window.IsLoaded || window.WindowState != WindowState.Normal || exiting || !RememberBounds()) return;
            SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
        }
        if (detachedPlacement == null)
        {
            window.AddWidgetMenu(entry, ShowManager, () => ShowWidgetSettings(entry, window), () => ToggleWidgetPin(entry),
                () => SetWindowOptions(entry, options => options with { LockPosition = !options.LockPosition }),
                () => WidgetWindows().Where(peer => peer != window && peer.IsVisible && peer.WindowState == WindowState.Normal),
                () => { RememberBounds(); FlushPlacement(); });
            window.ApplyPresentation(initial);
        }
        window.LocationChanged += PlacementChanged;
        window.SizeChanged += (_, e) => { PlacementChanged(window, e); RefreshSettings(entry); };
        window.Loaded += PlacementChanged;
        window.Closing += (_, _) => RememberBounds();
        window.Closed += (_, _) =>
        {
            if (detachedPlacement == null && window.UnloadRequested) changedActive[(entry, uid)] = false;
            FlushPlacement();
        };
        window.Show();
        if (!hasSavedBounds) RememberBounds();
        if (detachedPlacement == null && !restore)
            changedActive[(entry, uid)] = true;
        if (!restore || !hasSavedBounds) FlushPlacement();
        manager.Refresh();
    }

    private void SchedulePlacementSave(TimeSpan delay)
    {
        savePlacement.Stop();
        savePlacement.Interval = delay;
        savePlacement.Start();
    }

    private void FlushPlacement()
    {
        savePlacement.Stop();
        if (changedBounds.Count == 0 && changedActive.Count == 0 &&
            changedSizes.Count == 0 && changedScales.Count == 0 && changedParts.Count == 0 && changedWindowOptions.Count == 0) return;
        void Apply(DesktopLayout layout)
        {
            foreach (var (id, bounds) in changedBounds)
            {
                var placement = layout.Placement(id);
                placement.Left = bounds.Left;
                placement.Top = bounds.Top;
                placement.Width = bounds.Width;
                placement.Height = bounds.Height;
            }
            foreach (var ((entry, uid), open) in changedActive) entry.SetOpen(layout, uid, open);
            foreach (var (id, size) in changedSizes)
            {
                layout.Placement(id).Width = size.Width;
                layout.Placement(id).Height = size.Height;
            }
            foreach (var (id, percent) in changedScales) layout.Placement(id).ScalePercent = percent;
            foreach (var ((id, part), visible) in changedParts) layout.Placement(id).SetVisible(part, visible);
            foreach (var (id, options) in changedWindowOptions) layout.Placement(id).Window = options;
        }
        try
        {
            savedLayout = layoutStore.ReadOrUpdate(Apply);
            changedBounds.Clear();
            changedActive.Clear();
            changedSizes.Clear();
            changedScales.Clear();
            changedParts.Clear();
            changedWindowOptions.Clear();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Apply(savedLayout);
            System.Diagnostics.Trace.TraceWarning("Could not save desktop widget layout: {0}", error.Message);
            if (!exiting && error is IOException) SchedulePlacementSave(TimeSpan.FromSeconds(4));
        }
    }

    private void PrepareToExit()
    {
        exiting = true;
        FlushPlacement();
    }

    private void ExitApp()
    {
        PrepareToExit();
        Application.Current.Shutdown();
    }
}
