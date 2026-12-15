using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace ProPig.Habits;

internal sealed record GeuttunDeckApp(string Exe, string Name);

internal readonly record struct GeuttunDeckForegroundWindow(uint ProcessId, string? ClassName, string? ImagePath)
{
    internal bool IsAppWindow => ProcessId != 0 && ProcessId != Environment.ProcessId && ClassName is not
        (null or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TaskListThumbnailWnd" or
         "TaskSwitcherWnd" or "MultitaskingViewFrame" or "ForegroundStaging" or "Shell_InputSwitchTopLevelWindow" or
         // Windows 11 Alt+Tab, Task View and the tray overflow.
         "XamlExplorerHostIslandWindow" or "TopLevelWindowForOverflowXamlIsland");

    internal GeuttunDeckApp? App()
    {
        if (!IsAppWindow || ImagePath is not { } path) return null;
        var file = Path.GetFileName(path);
        var exe = GeuttunDeckStore.AppName(file);
        return exe is null or "startmenuexperiencehost.exe" or "shellexperiencehost.exe" or "searchhost.exe" or
            "searchapp.exe" or "searchui.exe" or "applicationframehost.exe" or "lockapp.exe"
            ? null : new(exe, Path.GetFileNameWithoutExtension(file));
    }
}

internal interface IGeuttunDeckForegroundSource
{
    // The subscription is installed, notified and disposed on the view's dispatcher.
    IDisposable? Watch(Action<GeuttunDeckForegroundWindow> changed);
    GeuttunDeckForegroundWindow ReadForeground();
    IReadOnlyList<GeuttunDeckApp> VisibleApps();
}

internal sealed class GeuttunDeckAutoProfiles
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan BlockedRetry = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan OwnerCheck = TimeSpan.FromSeconds(1);

    private readonly GeuttunDeckStore store;
    private readonly IGeuttunDeckForegroundSource source;
    private readonly Func<bool> isCurrent;
    private readonly Func<bool> isBlocked;
    private readonly Action<GeuttunDeckState, GeuttunDeckApp> switched;
    private readonly Action<Exception> failed;
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer timer;
    private IDisposable? subscription;
    private GeuttunDeckState? layout;
    // The app in front when the user chose a profile: it does not override that choice until another app comes forward.
    private string? heldApp;
    private long foregroundAt;
    private bool pending;

    internal GeuttunDeckAutoProfiles(Dispatcher dispatcher, GeuttunDeckStore store, IGeuttunDeckForegroundSource source,
        Func<bool> isCurrent, Func<bool> isBlocked, Action<GeuttunDeckState, GeuttunDeckApp> switched, Action<Exception> failed)
    {
        this.dispatcher = dispatcher;
        this.store = store;
        this.source = source;
        this.isCurrent = isCurrent;
        this.isBlocked = isBlocked;
        this.switched = switched;
        this.failed = failed;
        timer = new(DispatcherPriority.Background, dispatcher);
        timer.Tick += (_, _) => Evaluate();
    }

    internal GeuttunDeckApp? LatestApp { get; private set; }
    internal event Action? LatestAppChanged;

    internal void Refresh(GeuttunDeckState? updated)
    {
        if (updated == null || !store.HasProfileApps(updated) || !CanUseCurrentStore())
        {
            Disconnect();
            return;
        }

        var previous = layout;
        layout = updated;
        if (subscription == null)
        {
            subscription = source.Watch(Observe);
            if (subscription == null) return;
            dispatcher.ShutdownStarted += DisconnectOnShutdown;
            Schedule(OwnerCheck);
            Observe(source.ReadForeground());
        }
        else if (previous != null && store.ActiveProfile(previous) != store.ActiveProfile(updated))
        {
            // Profile choices, including newly created profiles, set the next return point (the store clears the
            // saved one). Our own writes update layout before the view repaints.
            heldApp = LatestApp?.Exe;
            pending = false;
            Schedule(OwnerCheck);
        }
        else if (LatestApp is { } app && previous != null &&
            ((previous.SwitchingBlocked) != (updated.SwitchingBlocked) ||
             store.ProfileForApp(previous, app.Exe) != store.ProfileForApp(updated, app.Exe)))
        {
            pending = true;
            Schedule(updated.SwitchingBlocked ? OwnerCheck : Debounce);
        }
    }

    internal void Disconnect()
    {
        timer.Stop();
        dispatcher.ShutdownStarted -= DisconnectOnShutdown;
        var old = subscription;
        subscription = null;
        old?.Dispose();
        layout = null;
        heldApp = null;
        pending = false;
        if (LatestApp == null) return;
        LatestApp = null;
        LatestAppChanged?.Invoke();
    }

    private void DisconnectOnShutdown(object? sender, EventArgs args) => Disconnect();

    private bool CanUseCurrentStore()
    {
        try { return isCurrent(); }
        catch (Exception error) when (GeuttunDeckView.ExpectedError(error))
        {
            failed(error);
            return false;
        }
    }

    private void Observe(GeuttunDeckForegroundWindow window)
    {
        if (LauncherWorkspaceSession.Busy || subscription == null || window.App() is not { } app) return;
        if (LatestApp != app)
        {
            LatestApp = app;
            LatestAppChanged?.Invoke();
        }
        if (heldApp != null)
        {
            if (heldApp == app.Exe) return;
            heldApp = null;
        }
        // Our window and shell overlays leave the last eligible app available when editing ends.
        foregroundAt = Stopwatch.GetTimestamp();
        pending = true;
        if (layout?.SwitchingBlocked != true && timer.Interval > Debounce) Schedule(Debounce);
    }

    private void Schedule(TimeSpan interval)
    {
        timer.Stop();
        timer.Interval = interval;
        timer.Start();
    }

    private void Evaluate()
    {
        if (layout is not { } displayed || !CanUseCurrentStore())
        {
            Disconnect();
            return;
        }

        if (LauncherWorkspaceSession.Busy) pending=false;
        if (!pending || displayed.SwitchingBlocked || LatestApp is not { } app)
        {
            timer.Interval = OwnerCheck;
            return;
        }
        var remaining = Debounce - Stopwatch.GetElapsedTime(foregroundAt);
        if (remaining > TimeSpan.Zero)
        {
            timer.Interval = remaining;
            return;
        }
        if (isBlocked())
        {
            timer.Interval = BlockedRetry;
            return;
        }

        pending = false;
        timer.Interval = OwnerCheck;
        var active = store.ActiveProfile(displayed);
        var returnProfile = displayed.AutoProfileReturnId is { } saved && store.Profiles(displayed).Any(profile => profile.Id == saved)
            ? saved : null;
        var match = store.ProfileForApp(displayed, app.Exe);
        var target = match ?? returnProfile;
        if (target == null || target == active) return;

        try
        {
            // Respect manual changes or a pause written since this view last loaded its layout.
            var latest = store.Read();
            if (latest.SwitchingBlocked || store.ActiveProfile(latest) != active ||
                store.ProfileForApp(latest, app.Exe) != match || latest.AutoProfileReturnId != displayed.AutoProfileReturnId ||
                !store.Profiles(latest).Any(profile => profile.Id == target))
            {
                // Another window or app instance changed the file: decide again from what it holds now.
                layout = latest;
                if (!latest.SwitchingBlocked && store.ActiveProfile(latest) == active)
                {
                    pending = true;
                    timer.Interval = Debounce;
                }
                // A profile chosen elsewhere holds like a choice made here.
                else if (store.ActiveProfile(latest) != active) heldApp = app.Exe;
                return;
            }
            if (!CanUseCurrentStore())
            {
                Disconnect();
                return;
            }

            var updated = store.SelectProfileForApp(target, match == null ? null : returnProfile ?? active);
            layout = updated;
            switched(updated, app);
        }
        catch (Exception error) when (GeuttunDeckView.ExpectedError(error)) { failed(error); }
    }
}

internal sealed class GeuttunDeckWindowsForegroundSource : IGeuttunDeckForegroundSource
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WinEventOutOfContext = 0;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint DwmwaCloaked = 14;
    private const int ErrorInsufficientBuffer = 122;
    private const uint GwOwner = 4;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;

    public IDisposable? Watch(Action<GeuttunDeckForegroundWindow> changed)
    {
        var hook = new ForegroundHook(changed);
        return hook.IsInstalled ? hook : null;
    }

    public GeuttunDeckForegroundWindow ReadForeground() => ReadWindow(GetForegroundWindow());

    public IReadOnlyList<GeuttunDeckApp> VisibleApps()
    {
        var apps = new Dictionary<string, (GeuttunDeckApp App, string ImagePath)>(StringComparer.Ordinal);
        EnumWindows((window, _) =>
        {
            // Minimized apps are still open; owned and tool windows (palettes, overlays, popups) are not apps of their own.
            if (IsWindowVisible(window) && GetWindow(window, GwOwner) == 0 &&
                (GetWindowLongPtr(window, GwlExStyle) & WsExToolWindow) == 0 &&
                (DwmGetWindowAttribute(window, DwmwaCloaked, out var cloaked, sizeof(uint)) != 0 || cloaked == 0))
            {
                var info = ReadWindow(window);
                if (info.App() is { } app && info.ImagePath is { } path) apps.TryAdd(app.Exe, (app, path));
            }
            return true;
        }, 0);
        return apps.Values.Select(item => WithDescription(item.App, item.ImagePath))
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(app => app.Exe, StringComparer.Ordinal).ToArray();
    }

    private static GeuttunDeckApp WithDescription(GeuttunDeckApp app, string imagePath)
    {
        try
        {
            var label = FileVersionInfo.GetVersionInfo(imagePath).FileDescription?.Trim();
            if (label is { Length: > 0 and <= 128 } && !label.Any(char.IsControl)) return app with { Name = label };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The executable name is still available if its description cannot be read.
        }
        return app;
    }

    internal static bool IsDisabledOwner(nint window) => window != 0 && !IsWindowEnabled(window);

    private static GeuttunDeckForegroundWindow ReadWindow(nint window)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out var pid) == 0) return default;
        var info = new GeuttunDeckForegroundWindow(pid, WindowClass(window), null);
        if (!info.IsAppWindow) return info;

        if (info.ClassName == "ApplicationFrameWindow")
        {
            // Older packaged apps share ApplicationFrameHost.exe. Use the hosted app's PID when it is clear.
            uint hosted = 0;
            bool ambiguous = false;
            EnumChildWindows(window, (child, _) =>
            {
                if (WindowClass(child) != "Windows.UI.Core.CoreWindow" ||
                    GetWindowThreadProcessId(child, out var childPid) == 0 || childPid == 0 || childPid == pid) return true;
                ambiguous = hosted != 0 && hosted != childPid;
                hosted = childPid;
                return !ambiguous;
            }, 0);
            if (ambiguous || hosted == 0) return info;
            info = info with { ProcessId = hosted };
        }

        if (!info.IsAppWindow) return info;
        using var process = OpenProcess(ProcessQueryLimitedInformation, false, info.ProcessId);
        if (process.IsInvalid) return info;

        var image = new StringBuilder(512);
        uint length = (uint)image.Capacity;
        if (QueryFullProcessImageName(process, 0, image, ref length)) return info with { ImagePath = image.ToString() };
        if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer) return info;

        image.EnsureCapacity(32768);
        length = (uint)image.Capacity;
        return QueryFullProcessImageName(process, 0, image, ref length) ? info with { ImagePath = image.ToString() } : info;
    }

    private static string? WindowClass(nint window)
    {
        var name = new StringBuilder(256);
        return GetClassName(window, name, name.Capacity) == 0 ? null : name.ToString();
    }

    private sealed class ForegroundHook : IDisposable
    {
        private readonly Action<GeuttunDeckForegroundWindow> changed;
        private readonly WinEventCallback callback;
        private nint hook;

        internal ForegroundHook(Action<GeuttunDeckForegroundWindow> changed)
        {
            this.changed = changed;
            callback = OnEvent;
            hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, callback, 0, 0, WinEventOutOfContext);
        }

        internal bool IsInstalled => hook != 0;

        private void OnEvent(nint handle, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
        {
            if (hook == 0 || hook != handle) return;
            // An exception cannot cross this native callback: it would end the process. Skip the event instead.
            try { changed(ReadWindow(window)); }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException)) { }
        }

        public void Dispose()
        {
            if (hook == 0) return;
            var old = hook;
            hook = 0;
            UnhookWinEvent(old);
            GC.KeepAlive(callback);
        }
    }

    private delegate void WinEventCallback(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time);
    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint minEvent, uint maxEvent, nint module,
        WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern long GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out uint value, uint size);
    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref uint size);
}
