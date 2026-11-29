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
    private readonly DispatcherTimer savePlacement = new();
    private WidgetSettings? settings;
    private WidgetTray? tray;
    private bool exiting;
    private bool suspendingWidgets;

    private async Task StartAsync(bool startup)
    {
        try
        {
            if (File.Exists(preferences))
                choices = JsonSerializer.Deserialize<Choices>(File.ReadAllText(preferences)) ?? new Choices();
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

    private IEnumerable<WidgetEntry> AvailableWidgets() =>
        WidgetEntry.All.Where(entry => SessionRestored && entry.CanOpen(firebase.Uid));

    private Window? WidgetWindow(WidgetEntry entry) =>
        entry.Surface is DesktopSurface surface ? desktopWidgets.GetValueOrDefault(surface) : widget;

    private bool IsWidgetOpen(WidgetEntry entry) => WidgetWindow(entry) != null;

    private void OpenManagedWidget(WidgetEntry entry, bool restore = false, bool activate = false)
    {
        if (exiting || !SessionRestored || !entry.CanOpen(firebase.Uid)) return;
        if (entry.Surface is DesktopSurface surface) OpenDesktopWidget(surface, entry.Label, activate, restore);
        else OpenHabitWidget(activate, restore);
    }

    private void ToggleManagedWidget(WidgetEntry entry)
    {
        if (WidgetWindow(entry) is ProPigWindow open) open.RequestClose();
        else OpenManagedWidget(entry, activate: true);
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
                }, entry == WidgetEntry.Habit ? ChooseHabits : null);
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
        if (WidgetWindow(entry) is { IsLoaded: true } open && !open.RestoreBounds.IsEmpty) size = open.RestoreBounds.Size;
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
        if (window != null)
        {
            window.WindowState = WindowState.Normal;
            window.Width = size.Width;
            window.Height = size.Height;
            window.Left = Math.Clamp(window.Left, work.Left, Math.Max(work.Left, work.Right - size.Width));
            window.Top = Math.Clamp(window.Top, work.Top, Math.Max(work.Top, work.Bottom - size.Height));
        }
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

    private void ShowWidget(ProPigWindow window, WidgetEntry entry, bool restore, string? detachedPlacement = null)
    {
        var uid = firebase.Uid;
        widgetLayer.Track(window);
        var placementId = detachedPlacement ?? entry.Id;
        var initial = savedLayout.Placement(placementId);
        var hasSavedBounds = initial.Left.HasValue && initial.Top.HasValue && initial.Width > 0 && initial.Height > 0;
        Rect? observed = null;
        bool RememberBounds()
        {
            var bounds = window.RestoreBounds;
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
            window.AddWidgetMenu(entry, ShowManager, () => ShowWidgetSettings(entry, window), () => { RememberBounds(); FlushPlacement(); });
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
        if (detachedPlacement == null && !restore)
        {
            changedActive[(entry, uid)] = true;
            FlushPlacement();
        }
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
            changedSizes.Count == 0 && changedScales.Count == 0 && changedParts.Count == 0) return;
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
        }
        try
        {
            savedLayout = layoutStore.ReadOrUpdate(Apply);
            changedBounds.Clear();
            changedActive.Clear();
            changedSizes.Clear();
            changedScales.Clear();
            changedParts.Clear();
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
