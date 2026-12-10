using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed record LauncherRunResult(int Requested, int Failed, bool Canceled, string Message);

internal static class QuickLauncherRunner
{
    internal static WindowsLaunchTarget? Resolve(LauncherItem item)
    {
        var target = WindowsLaunchTarget.ResolveDeckPath(item.Target);
        return target != null && target.DeckAction == item.Action && target.IsQuickLauncherTarget() ? target : null;
    }

    internal static Task<LauncherRunResult> RunAsync(QuickLauncherStore store, LauncherState displayed, string groupId,
        int? itemIndex, Func<bool> current, Action<ProcessStartInfo>? start = null, Func<string, uint>? activate = null)
    {
        var ui = Application.Current?.Dispatcher;
        bool Current()
        {
            try
            {
                if (ui == null || ui.CheckAccess()) return current();
                return !ui.HasShutdownStarted && ui.Invoke(current, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1));
            }
            catch (Exception error) when (error is OperationCanceledException or TimeoutException || Recoverable(error))
            { return false; }
        }

        var group = displayed.Groups?.FirstOrDefault(entry => entry?.Id == groupId);
        if (!Current() || !string.Equals(store.FilePath, displayed.SourcePath, StringComparison.OrdinalIgnoreCase) ||
            group?.Items == null || itemIndex is int at && (uint)at >= (uint)group.Items.Count)
            return Task.FromResult(Stopped(0, 0));
        var revision = displayed.Revision;
        var expected = group.Items.ToArray();
        LauncherItem[] selected = itemIndex is int index ? [expected[index]] : expected;
        bool Matches()
        {
            try
            {
                var saved = store.Read();
                var row = saved.Groups.FirstOrDefault(entry => entry.Id == groupId);
                return saved.Revision == revision && row != null && row.Name == group.Name && row.Items.SequenceEqual(expected);
            }
            catch (Exception error) when (Recoverable(error)) { return false; }
        }
        start ??= request => Process.Start(request)?.Dispose();
        activate ??= WindowsLaunchTarget.ActivatePackage;

        // Shortcut resolution, document association checks and Windows shell activation can block. Keep
        // COM on one STA and marshal only the view/account guard to its UI dispatcher.
        var result = new TaskCompletionSource<LauncherRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            int requested = 0, failed = 0;
            string? firstProblem = null;
            try
            {
                if (!Current() || !Matches()) { result.SetResult(Stopped(requested, failed)); return; }
                foreach (var item in selected)
                {
                    if (!Current() || !Matches()) { result.SetResult(Stopped(requested, failed)); return; }
                    try
                    {
                        var local = item.Action == "web" ? null : Resolve(item);
                        ProcessStartInfo request;
                        if (item.Action == "web" && GeuttunDeckDropTargets.Web(item.Target) is {} web)
                            request = new(web.AbsoluteUri) { UseShellExecute = true };
                        else if (local != null)
                        {
                            if (local.Document is {} doc && WindowsLaunchTarget.DocumentOpenProblem(doc) is {} reason)
                                throw new InvalidDataException(reason);
                            request = local.StartInfo();
                        }
                        else throw new FileNotFoundException();

                        if (!Matches() || !Current()) { result.SetResult(Stopped(requested, failed)); return; }
                        if (local != null && (Resolve(item) != local ||
                            local.Document is {} file && WindowsLaunchTarget.DocumentOpenProblem(file) != null))
                            throw new FileNotFoundException();

                        using var pinned = local?.PinDocument();
                        if (local?.Document != null && pinned == null) throw new FileNotFoundException();
                        if (!Current() || !Matches()) { result.SetResult(Stopped(requested, failed)); return; }
                        if (local is { Packaged: true, AppId: {} appId }) activate(appId);
                        else start(request);
                        requested++;
                    }
                    catch (Exception error) when (Recoverable(error))
                    {
                        failed++;
                        firstProblem ??= error is InvalidDataException ? $"‘{item.Title}’ · {error.Message}" :
                            $"‘{item.Title}’ · 원본 위치나 기본 앱을 확인해 주세요.";
                    }
                }
                var message = selected.Length == 0 ? "그룹에 실행할 항목을 추가해 주세요." :
                    $"{requested}개 실행을 요청했습니다." + (failed == 0 ? "" : $" {failed}개를 열지 못했습니다. {firstProblem}");
                result.SetResult(new(requested, failed, false, message));
            }
            catch (Exception error) when (Recoverable(error))
            {
                result.SetResult(new(requested, failed, true, "빠른 실행 목록을 확인할 수 없어 남은 요청을 중단했습니다."));
            }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true, Name = "그뚠XL 빠른 실행" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return result.Task;
    }

    private static LauncherRunResult Stopped(int requested, int failed) =>
        new(requested, failed, true, $"계정, 창 또는 목록이 바뀌어 실행을 중단했습니다. 실행 요청 {requested}개.");
    private static bool Recoverable(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        Win32Exception or COMException or InvalidOperationException or NotSupportedException or ArgumentException or System.Security.SecurityException;
}

// Share the same command interpreter and document rules used for file associations.
internal sealed partial record WindowsLaunchTarget
{
    internal static bool IsLauncherInterpreter(string path) => Interpreter(Path.GetFileNameWithoutExtension(path));
    internal bool IsQuickLauncherTarget() => Arguments == null && (DeckAction != "app" ||
        !IsLauncherInterpreter(Executable) && (Alias == null || !IsLauncherInterpreter(Alias)) && (!Packaged || AppId != null));
}
