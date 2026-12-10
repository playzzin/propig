using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace ProPig.Habits;

internal partial class WindowsLaunchMonitor
{
    private static string? DefaultBrowser(string scheme)
    {
        var path = new StringBuilder(1024);
        uint size = (uint)path.Capacity;
        return AssocQueryString(0x1000, 2, scheme, "open", path, ref size) == 0 && Path.IsPathFullyQualified(path.ToString())
            && File.Exists(path.ToString()) ? path.ToString() : null;
    }

    private (nint Window, uint? InputTick) ReadActivation()
    {
        if (activation != null) return activation();
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return (GetAncestor(GetForegroundWindow(), 2), GetLastInputInfo(ref info) ? info.Tick : null); // GA_ROOT
    }

    private static Dictionary<nint, AppWindow> DesktopWindows()
    {
        var windows = new Dictionary<nint, AppWindow>();
        EnumWindows((handle, _) =>
        {
            if (GetWindow(handle, 4) != 0) return true;
            var thread = GetWindowThreadProcessId(handle, out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return true;
            var visible = IsWindowVisible(handle) &&
                (DwmGetWindowAttribute(handle, 14, out var cloaked, sizeof(uint)) != 0 || cloaked == 0);
            var name = new StringBuilder(128);
            var title = new StringBuilder(512);
            GetClassName(handle, name, name.Capacity);
            GetWindowText(handle, title, title.Capacity);
            windows[handle] = new(handle, pid, thread, name.ToString(), visible, IsIconic(handle), title.ToString());
            return true;
        }, 0);
        return windows;
    }

    private static AppProcess? ReadProcess(uint pid, nint started = 0)
    {
        const uint queryLimitedInformation = 0x1000;
        var process = started != 0 ? started : OpenProcess(queryLimitedInformation, false, pid);
        if (process == 0) return null;
        try
        {
            if (!GetProcessTimes(process, out var created, out _, out _, out _)) return null;
            var image = new StringBuilder(1024);
            uint length = (uint)image.Capacity;
            var imageName = QueryFullProcessImageName(process, 0, image, ref length) ? image.ToString() : null;
            var appId = new StringBuilder(256);
            length = (uint)appId.Capacity;
            var group = GetApplicationUserModelId(process, ref length, appId) == 0 ? appId.ToString() : null;
            return new(pid, DateTime.FromFileTimeUtc(created), imageName, group);
        }
        finally { if (started == 0) CloseHandle(process); }
    }

    internal static string? ShortcutAppId(string path)
    {
        try
        {
            var store = (IPropertyStore)new ShellLink();
            try
            {
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)store).Load(path, 0);
                return ReadAppId(store);
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch (COMException) { return null; }
    }

    private static string? WindowAppId(AppWindow window)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window.Handle, ref iid, out var store) == 0)
        {
            try { if (ReadAppId(store) is { } group) return group; }
            finally { Marshal.ReleaseComObject(store); }
        }
        if (window.Class != "ApplicationFrameWindow") return null;
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        EnumChildWindows(window.Handle, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var pid);
            if (pid != 0 && pid != window.ProcessId && ReadProcess(pid)?.AppId is { } group) groups.Add(group);
            return groups.Count < 2;
        }, 0);
        return groups.Count == 1 ? groups.Single() : null;
    }

    private static string? ReadAppId(IPropertyStore store)
    {
        var key = new PropertyKey { Format = AppUserModelPropertySet, Id = 5 }; // PKEY_AppUserModel_ID
        try
        {
            store.GetValue(ref key, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.String) : null; } // VT_LPWSTR
            finally { PropVariantClear(ref value); }
        }
        catch (COMException) { return null; }
    }

    private static string? FolderPath(string? location)
    {
        if (location == null) return null;
        if (!Path.IsPathFullyQualified(location) && Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile)
            location = uri.LocalPath;
        if (!Path.IsPathFullyQualified(location)) return null;
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
    }

    internal static Dictionary<nint, string?> ExplorerFolders() => ExplorerFolders(null, CancellationToken.None);

    internal static Dictionary<nint, string?> ExplorerFolders(IReadOnlySet<nint>? requested, CancellationToken cancel)
    {
        var folders = new Dictionary<nint, string?>();
        object? shell = null, windows = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null || (shell = Activator.CreateInstance(type)) == null) return folders;
            windows = ((dynamic)shell).Windows();
            if (windows == null) return folders;
            dynamic listing = windows;
            int count = Math.Min(256, (int)listing.Count);
            for (var index = 0; index < count && !cancel.IsCancellationRequested; index++)
            {
                dynamic? window = null;
                nint handle = 0;
                try
                {
                    window = listing.Item(index);
                    if (window == null) continue;
                    handle = (nint)(long)window.HWND;
                    if (requested != null && !requested.Contains(handle)) continue;
                    var path = FolderPath((string?)window.LocationURL);
                    if (!folders.TryAdd(handle, path)) folders[handle] = null;
                }
                catch (Exception error) when (error is COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                { if (handle != 0) folders[handle] = null; }
                finally { if (window != null) Marshal.ReleaseComObject((object)window); }
            }
        }
        catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        finally
        {
            if (windows != null) Marshal.ReleaseComObject(windows);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
        return folders;
    }
}
