using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed record GeuttunDeckDisplay(string Id, string Label, bool Primary);

internal sealed class GeuttunDeckLauncher(WindowsLaunchMonitor? monitors = null, Action<ProcessStartInfo>? start = null)
{
    private const string Changed = "계정, 페이지 또는 키가 바뀌어 실행을 취소했습니다.";
    private const string Invalid = "이 PC에서 열 수 있는 앱, 폴더 또는 웹 주소인지 확인해 주세요.";
    private readonly WindowsLaunchMonitor monitors = monitors ?? new();
    private readonly Action<ProcessStartInfo> start = start ?? (request => Process.Start(request)?.Dispose());

    internal GeuttunDeckDisplay[] Displays() => monitors.Displays()
        .Select(screen => new GeuttunDeckDisplay(screen.Id, screen.Label, screen.Primary)).ToArray();

    internal static bool CanUseTarget(string action, string target) => action == "web"
        ? PcDockLayout.CanAdd("web", target)
        : Resolve(action, target) != null;

    private static WindowsLaunchTarget? Resolve(string action, string path)
    {
        if (action is not ("app" or "folder") || path is not { Length: >= 3 and <= 2048 } ||
            !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/') || path.AsSpan(2).Contains(':') ||
            path.Any(char.IsControl)) return null;
        var ext = Path.GetExtension(path);
        if (action == "app" && !string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        // Shell shortcuts are resolved to one local target. Never accept arbitrary arguments authored in the shortcut.
        return WindowsLaunchTarget.Resolve(path) is { Arguments: null } target && (action == "folder") == (target.Folder != null)
            ? target : null;
    }

    internal async Task<string> RunAsync(GeuttunDeckKey key, string? selected, nint hostMonitor, Func<bool> current)
    {
        // The observation worker is an STA of its own. The deck/account validity check may read WPF properties.
        var ui = Application.Current?.Dispatcher;
        bool Current()
        {
            try
            {
                if (ui == null || ui.CheckAccess()) return current();
                return !ui.HasShutdownStarted && ui.Invoke(current, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1));
            }
            catch (Exception error) when (error is TimeoutException or OperationCanceledException or InvalidOperationException or
                IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { return false; }
        }
        try
        {
            if (!Current()) return "! " + Changed;
            ProcessStartInfo request;
            string kind;
            WindowsLaunchTarget? local = null;
            if (key.Action == "web" && PcDockLayout.CanAdd("web", key.Target))
            {
                request = new(new Uri(key.Target).AbsoluteUri) { UseShellExecute = true };
                kind = "웹";
            }
            else if (Resolve(key.Action, key.Target) is { } resolved)
            {
                local = resolved;
                request = local.StartInfo();
                kind = key.Action == "folder" ? "폴더" : "앱";
            }
            else return "! " + Invalid;

            string? Validate() => local == null || local == Resolve(key.Action, key.Target)
                ? null : "앱이나 바로가기 대상이 바뀌었습니다. 대상을 다시 선택해 주세요.";
            Task<WindowsLaunchMonitor.Report> Launch(string? display) => monitors.LaunchObservedAsync(request, kind, display,
                start, Current, Validate, hostMonitor, local?.Shortcut, local?.AppId,
                local?.Packaged == true ? WindowsLaunchTarget.ActivatePackage : null, strictOwnership: true);

            var result = await Launch(selected);
            if (result.Status == WindowsLaunchMonitor.Outcome.MissingBeforeLaunch && selected != null)
            {
                if (!Current()) return "! " + Changed;
                // Only this pre-launch result can be retried. A hot-unplug during observation must never open two windows.
                result = await Launch(null);
                return "! 선택한 모니터가 분리되어 이번 실행에만 자동 화면을 사용합니다. " + result.Message;
            }
            return (result.Status == WindowsLaunchMonitor.Outcome.Confirmed ? "✓ " : "! ") + result.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or
            ArgumentException or COMException or NotSupportedException)
        { return "! 이 PC에서 대상 창을 열거나 위치를 확인하지 못했습니다."; }
    }
}
