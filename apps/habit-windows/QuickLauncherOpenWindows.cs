using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows.Automation;

namespace ProPig.Habits;

// A one-shot chooser; callers invoke it on the user's request and discard the detached candidates
// after confirming or dismissing the picker. The only persistence is the caller's explicit Add.
internal static partial class QuickLauncherOpenWindows
{
    private const int MaxCandidates = 48;
    private static int collecting;

    internal static Task<IReadOnlyList<LauncherItem>> ReadAsync() => ReadAsync(CancellationToken.None);
    internal static async Task<IReadOnlyList<LauncherItem>> ReadAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref collecting, 1, 0) != 0)
            throw new InvalidOperationException("이전 창 목록을 확인 중입니다. 잠시 뒤 다시 시도해 주세요.");
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stop.CancelAfter(TimeSpan.FromSeconds(5));
        var token = stop.Token;
        var found = new List<LauncherItem>();
        var sync = new object();
        void Offer(LauncherItem next)
        {
            lock (sync)
                if (!token.IsCancellationRequested && found.Count < MaxCandidates && !found.Any(old => Same(old, next)))
                    found.Add(next);
        }
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            Exception? problem = null;
            try { Collect(token, Offer); }
            catch (Exception e) when (Expected(e)) { }
            catch (Exception e) { problem = e; }
            finally { Volatile.Write(ref collecting, 0); }
            if (problem == null) done.TrySetResult(); else done.TrySetException(problem);
        }) { Name = "그뚠 열린 창 선택", IsBackground = true };
        try
        {
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }
        catch { Volatile.Write(ref collecting, 0); stop.Dispose(); throw; }
        try { await done.Task.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { /* return confirmed partial results */ }
        finally
        {
            // An unresponsive external accessibility/Explorer provider may finish after the deadline.
            // Never launch another overlapping worker or retain/publish its late results.
            _ = done.Task.ContinueWith(_ => stop.Dispose(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        cancellation.ThrowIfCancellationRequested();
        lock (sync) return found.ToArray();
    }

    internal static async Task<bool> StillOpenAsync(IReadOnlyList<LauncherItem> selected, CancellationToken cancellation = default)
    {
        if (selected.Count is 0 or > QuickLauncherStore.MaxItems) return false;
        var wanted = selected.ToArray();
        return SameSelection(wanted, await ReadAsync(cancellation).ConfigureAwait(false));
    }

    internal static bool SameSelection(IReadOnlyList<LauncherItem> selected, IReadOnlyList<LauncherItem> open) =>
        selected.Count is > 0 and <= QuickLauncherStore.MaxItems && selected.All(item => open.Any(candidate => Same(item, candidate)));

    private static bool Same(LauncherItem a, LauncherItem b) => a.Action == b.Action && string.Equals(a.Target, b.Target,
        a.Action == "web" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    // Do not read window document names for display. Apps are labelled by executable, folders by
    // directory, and browser pages by host. Omit ambiguous hosts and password/identity utilities.
    private static void Collect(CancellationToken token, Action<LauncherItem> offer)
    {
        var windows = WindowsLaunchMonitor.QuickLauncherWindows(token);
        var special = new List<(WindowsLaunchMonitor.QuickWindow Window, string Kind)>();
        foreach (var w in windows)
        {
            if (token.IsCancellationRequested) return;
            var kind = WindowKind(w.Executable, w.ClassName, w.Title);
            if (kind == null) continue;
            if (kind != "app") { special.Add((w, kind)); continue; }
            OfferPath(w, w.Executable, kind);
        }
        Dictionary<nint, string?>? folders = null;
        foreach (var (w, kind) in special)
        {
            if (token.IsCancellationRequested) return;
            if (!WindowsLaunchMonitor.QuickVisible(w.Handle, w.Pid)) continue;
            try
            {
                if (kind == "folder")
                {
                    folders ??= WindowsLaunchMonitor.ExplorerFolders(special.Where(s => s.Kind == "folder")
                        .Select(s => s.Window.Handle).ToHashSet(), token);
                    if (folders.TryGetValue(w.Handle, out var path) && path != null) OfferPath(w, path, "folder");
                }
                else if (ChromeAddress(w, token) is {} url && !token.IsCancellationRequested && WindowsLaunchMonitor.QuickVisible(w.Handle, w.Pid))
                    offer(QuickLauncherStore.FromEntry(new(false, url)));
            }
            catch (Exception e) when (Expected(e)) { /* skip this inaccessible window */ }
        }
        void OfferPath(WindowsLaunchMonitor.QuickWindow w, string path, string kind)
        {
            // This also rejects mapped network drives, UNC paths, offline placeholders and command interpreters.
            if (token.IsCancellationRequested || !GeuttunDeckDropTargets.IsLocalShape(path)) return;
            try
            {
                var item = QuickLauncherStore.FromEntry(new(true, path));
                if (item.Action == kind && WindowsLaunchMonitor.QuickVisible(w.Handle, w.Pid)) offer(item);
            }
            catch (Exception e) when (Expected(e)) { }
        }
    }

    internal static string? WindowKind(string executable, string className, string title)
    {
        if (!GeuttunDeckDropTargets.IsLocalShape(executable) || string.IsNullOrWhiteSpace(title) ||
            className is "#32770" or "ApplicationFrameWindow" or "Windows.UI.Core.CoreWindow" ||
            SensitiveCaption(title) || WindowsLaunchTarget.IsLauncherInterpreter(executable)) return null;
        var process = Path.GetFileName(executable).ToLowerInvariant();
        if (process == "explorer.exe")
            return (className is "CabinetWClass" or "ExploreWClass") && string.Equals(executable,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                StringComparison.OrdinalIgnoreCase) ? "folder" : null;
        if (process is "chrome.exe" or "msedge.exe") return className == "Chrome_WidgetWin_1" ? "web" : null;
        if (process is "firefox.exe" or "brave.exe" or "vivaldi.exe" or "opera.exe" or "iexplore.exe" or "tor.exe" or
            "chromium.exe" or "firefox-developer-edition.exe" or "waterfox.exe" or "librewolf.exe" or "floorp.exe" or
            "whale.exe" or "arc.exe" or "browser.exe" or "zen.exe" or "msedgewebview2.exe" or
            "credentialuibroker.exe" or "credentialdialogbroker.exe" or "consent.exe" or "logonui.exe" or
            "keepass.exe" or "keepassxc.exe" or "1password.exe" or "bitwarden.exe" or "dashlane.exe" or
            "enpass.exe" or "protonpass.exe" or "proton pass.exe" or "lastpass.exe" or "nordpass.exe" or
            "applicationframehost.exe" or "shellexperiencehost.exe" or "searchhost.exe" or "startmenuexperiencehost.exe" or
            "propig.habits.exe" or "propig.launcher.exe" or "propig.widgetchecks.exe") return null;
        return process.EndsWith(".exe", StringComparison.Ordinal) ? "app" : null;
    }

    private static bool SensitiveCaption(string text) => new[] { "incognito", "inprivate", "in private", "private browsing",
        "private window", "guest", "시크릿", "인프라이빗", "사생활 보호", "개인 정보 보호",
        "비공개", "게스트", "password", "passphrase", "credentials", "windows security", "비밀번호", "암호",
        "자격 증명", "windows 보안", "プライベート", "シークレット", "隐身", "无痕", "隱私", "無痕" }
        .Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static bool Expected(Exception error) => error is ArgumentException or IOException or InvalidDataException or
        SecurityException or UnauthorizedAccessException or InvalidOperationException or COMException or Win32Exception or
        ElementNotAvailableException or NotSupportedException or TimeoutException or
        Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
}

internal partial class WindowsLaunchMonitor
{
    internal sealed record QuickWindow(nint Handle, uint Pid, string Executable, string ClassName, string Title);

    internal static bool QuickVisible(nint handle, uint expectedPid, bool includeMinimized = false)
    {
        if (GetWindowThreadProcessId(handle, out var pid) == 0 || expectedPid != pid || pid == Environment.ProcessId ||
            GetWindow(handle, 4) != 0 || !IsWindowVisible(handle) || !includeMinimized && IsIconic(handle) || !IsLaunchWindow(handle)) return false;
        return DwmGetWindowAttribute(handle, 14, out var cloaked, sizeof(uint)) == 0 && cloaked == 0;
    }

    internal static List<QuickWindow> QuickLauncherWindows(CancellationToken cancel, bool includeMinimized = false)
    {
        var windows = new List<QuickWindow>();
        // The monitor's old DesktopWindows() also reads hidden windows' titles for launch matching.
        // The chooser applies visibility/ownership/PID filters first, then reads cap-limited metadata.
        EnumWindows((handle, _) =>
        {
            if (cancel.IsCancellationRequested || windows.Count >= (includeMinimized ? 256 : 80)) return false;
            GetWindowThreadProcessId(handle, out var pid);
            if (!QuickVisible(handle, pid, includeMinimized) || ReadProcess(pid)?.Image is not {} image) return true;
            var className = new StringBuilder(128);
            var title = new StringBuilder(512);
            if (GetClassName(handle, className, className.Capacity) > 0 && GetWindowText(handle, title, title.Capacity) > 0)
                windows.Add(new(handle, pid, image, className.ToString(), title.ToString()));
            return true;
        }, 0);
        return windows;
    }
}
