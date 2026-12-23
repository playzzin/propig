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
    private const string Invalid = "이 PC에서 열 수 있는 앱, 파일, 폴더 또는 웹 주소인지 확인해 주세요.";
    private readonly WindowsLaunchMonitor monitors = monitors ?? new();
    private readonly Action<ProcessStartInfo> start = start ?? (request => Process.Start(request)?.Dispose());

    internal GeuttunDeckDisplay[] Displays() => monitors.Displays()
        .Select(screen => new GeuttunDeckDisplay(screen.Id, screen.Label, screen.Primary)).ToArray();

    internal static bool CanUseTarget(string action, string target) => action == "web"
        ? GeuttunDeckTargets.CanAdd("web", target)
        : Resolve(action, target) != null;

    private static WindowsLaunchTarget? Resolve(string action, string path) =>
        action == "reveal" ? WindowsLaunchTarget.ResolveContainingFolder(path) :
        action is "app" or "folder" or "file" && WindowsLaunchTarget.ResolveDeckPath(path) is { } target &&
            target.DeckAction == action ? target : null;

    private readonly bool systemLaunch = start == null && monitors == null;
    internal async Task<string> RunAsync(GeuttunDeckKey key, string? selected, nint hostMonitor, Func<bool> current, bool reuse = false)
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
            if (key.Action == "web" && GeuttunDeckTargets.CanAdd("web", key.Target))
            {
                request = new(new Uri(key.Target).AbsoluteUri) { UseShellExecute = true };
                kind = "웹";
            }
            else if (Resolve(key.Action, key.Target) is { } resolved)
            {
                local = resolved;
                if (local.Document is { } document && WindowsLaunchTarget.DocumentOpenProblem(document) is { } problem) return "! " + problem;
                request = local.StartInfo();
                kind = local.ComputerFolder ? "시스템 폴더" : key.Action switch { "folder" or "reveal" => "폴더", "file" => "파일", _ => "앱" };
            }
            else return key.Action is "file" or "reveal" ? "! 파일이 잠겨 있거나 이동했습니다. 이 PC의 원본 파일 또는 바로가기 대상을 확인해 주세요." : "! " + Invalid;

            string? Validate() => local == null || local == Resolve(key.Action, key.Target) &&
                (local.Document == null || WindowsLaunchTarget.DocumentOpenProblem(local.Document) == null)
                ? null : "파일, 앱 또는 바로가기 대상이 바뀌었습니다. 대상을 다시 선택해 주세요.";
            Task<WindowsLaunchMonitor.Report> Launch(string? display) => monitors.LaunchObservedAsync(request, kind, display,
                start, Current, Validate, hostMonitor, local?.Shortcut, local?.AppId,
                local?.Packaged == true ? WindowsLaunchTarget.ActivatePackage : null, strictOwnership: true, pinTarget: local?.Document != null ? local.PinDocument : null);

            if (systemLaunch && reuse && local is { Packaged:false,Arguments:null,DeckAction:"app" } && Current())
            {
                var window = await Task.Run(() => WindowsLaunchMonitor.DeckWindows(local.Executable).FirstOrDefault());
                if (!Current() || Validate()!=null) return "! " + Changed;
                if (window != null)
                    return WindowsLaunchMonitor.OperateDeckWindow(window,false) ? "✓ 열린 앱으로 이동했어요." :
                        "! 열린 창으로 전환하지 못했어요. 버튼을 길게 눌러 창을 선택하세요.";
            }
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
        catch (FileNotFoundException) when (key.Action == "file") { return "! 파일이 잠겨 있거나 대상이 바뀌었습니다. 다시 선택해 주세요."; }
        catch (Win32Exception error) when (key.Action == "file" && error.NativeErrorCode is 27 or 31 or 1155)
        { return "! 이 파일 형식에 연결된 앱을 열 수 없습니다. Windows 기본 앱 설정을 확인해 주세요."; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or
            ArgumentException or COMException or NotSupportedException)
        { return "! 이 PC에서 대상 창을 열거나 위치를 확인하지 못했습니다."; }
    }
}
