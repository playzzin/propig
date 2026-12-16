using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed record LauncherRunResult(int Requested, int Failed, bool Canceled, string Message)
{
    internal int[] FailedIndices { get; init; } = [];
}

internal static class QuickLauncherRunner
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> Running =
        new(StringComparer.OrdinalIgnoreCase);

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    private static bool BringForward(WindowsLaunchTarget app, Func<bool> current)
    {
        if (app.Packaged || app.DeckAction != "app" || app.Arguments != null) return false;
        var window = WindowsLaunchMonitor.QuickLauncherWindows(CancellationToken.None).FirstOrDefault(w =>
            string.Equals(w.Executable,app.Executable,StringComparison.OrdinalIgnoreCase) &&
            QuickLauncherOpenWindows.WindowKind(w.Executable,w.ClassName,w.Title) == "app");
        if (window == null) return false;
        if (!current() || WindowsLaunchTarget.ReadFileIdentity(app.Executable) != app.Identity ||
            !WindowsLaunchMonitor.QuickVisible(window.Handle,window.Pid) || !SetForegroundWindow(window.Handle))
            throw new InvalidDataException("열린 앱을 앞으로 가져오지 못했습니다.");
        return true;
    }

    internal static WindowsLaunchTarget? Resolve(LauncherItem item)
    {
        var target = WindowsLaunchTarget.ResolveDeckPath(item.Target);
        return target != null && target.DeckAction == item.Action && target.IsQuickLauncherTarget() ? target : null;
    }

    internal static Task<LauncherRunResult> RunAsync(QuickLauncherStore store, LauncherState displayed, string groupId,
        int? itemIndex, Func<bool> current, Action<ProcessStartInfo>? start = null, Func<string, uint>? activate = null,
        bool linked = false, bool reuseApps = false, IReadOnlyList<int>? retry = null,
        Func<LauncherGroup, GroupApproval>? confirm = null, WorkspaceOps? fixture = null, bool child = false)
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
        int[] selected = retry?.Distinct().Order().ToArray() ??
            (itemIndex is int index ? [index] : Enumerable.Range(0,expected.Length).ToArray());
        if (retry != null && (itemIndex != null || selected.Length == 0 && group.Workspace == null || selected.Any(i => (uint)i >= expected.Length)))
            return Task.FromResult(Stopped(0,0));
        // Keep the current-account and current-item checks around every
        // potentially blocking shell operation. The verified snapshot belongs
        // to this single launch only and is invalidated by replacement or edit.
        WindowsLaunchTarget.FileIdentity? verified = null;
        bool Matches()
        {
            try
            {
                var identity = WindowsLaunchTarget.ReadFileIdentity(store.FilePath);
                if (identity is { Changed: not 0 } && identity == verified) return true;
                var saved = linked ? store.LinkedProfile(displayed.ActiveProfileId) : store.Read();
                var row = saved.Groups.FirstOrDefault(entry => entry.Id == groupId);
                var matches = saved.ActiveProfileId == displayed.ActiveProfileId && saved.Revision == revision &&
                    row != null && row.Name == group.Name && row.Items.SequenceEqual(expected) &&
                    (group.Workspace == null ? row.Workspace == null : LauncherWorkspace.Signature(group)==LauncherWorkspace.Signature(row));
                verified = matches && group.Workspace == null && identity is { Changed: not 0 } &&
                    identity == WindowsLaunchTarget.ReadFileIdentity(store.FilePath) ? identity : null;
                return matches;
            }
            catch (Exception error) when (Recoverable(error)) { return false; }
        }
        if (start == null) confirm ??= QuickLauncherStore.AskGroup;
        bool reuse = reuseApps && start == null;
        start ??= request => Process.Start(request)?.Dispose();
        activate ??= WindowsLaunchTarget.ActivatePackage;

        // Shortcut resolution, document association checks and Windows shell activation can block. Keep
        // COM on one STA and marshal only the view/account guard to its UI dispatcher.
        string operation = $"{store.FilePath}|{displayed.ActiveProfileId}|{groupId}" + (child ? "|item" : "");
        var result = new TaskCompletionSource<LauncherRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            int requested = 0, failed = 0, brought = 0;
            var failures = new List<int>();
            string? firstProblem = null;
            try
            {
                if (!Current() || !Matches()) { result.SetResult(Stopped(requested, failed)); return; }
                foreach (var position in selected)
                {
                    var item = expected[position];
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
                            if (child && group.Workspace?.Seats[position]?.Project is {} project)
                            {
                                if (local.Arguments!=null || local.Shortcut!=null || local.Packaged ||
                                    !Path.GetFileName(local.Executable).Equals("Code.exe",StringComparison.OrdinalIgnoreCase) ||
                                    item.Action!="app" || !GeuttunDeckDropTargets.IsLocalShape(project) || !Directory.Exists(project))
                                    throw new InvalidDataException("프로젝트 폴더를 다시 선택하세요.");
                                request.ArgumentList.Add("--new-window");
                                request.ArgumentList.Add(project);
                            }
                        }
                        else throw new FileNotFoundException();

                        if (!Matches() || !Current()) { result.SetResult(Stopped(requested, failed)); return; }
                        if (local != null && (Resolve(item) != local ||
                            local.Document is {} file && WindowsLaunchTarget.DocumentOpenProblem(file) != null))
                            throw new FileNotFoundException();

                        using var pinned = local?.PinDocument();
                        if (local?.Document != null && pinned == null) throw new FileNotFoundException();
                        if (!Current() || !Matches()) { result.SetResult(Stopped(requested, failed)); return; }
                        if (reuse && local != null && BringForward(local, () => Current() && Matches())) brought++;
                        else if (local is { Packaged: true, AppId: {} appId }) activate(appId);
                        else start(request);
                        requested++;
                    }
                    catch (Exception error) when (Recoverable(error))
                    {
                        failed++;
                        failures.Add(position);
                        firstProblem ??= error is InvalidDataException ? $"‘{item.Title}’ · {error.Message}" :
                            $"‘{item.Title}’ · 원본 위치나 기본 앱을 확인해 주세요.";
                    }
                }
                var message = selected.Length == 0 ? "그룹에 실행할 항목을 추가해 주세요." :
                    (brought > 0 ? $"열린 앱 {brought}개를 앞으로 가져왔습니다. " : "") +
                    (requested > brought ? $"{requested-brought}개 실행을 요청했습니다." : "") +
                    (failed == 0 ? "" : $" {failed}개를 열지 못했습니다. {firstProblem}");
                result.SetResult(new(requested, failed, false, message) { FailedIndices = failures.ToArray() });
            }
            catch (Exception error) when (Recoverable(error))
            {
                result.SetResult(new(requested, failed, true, "빠른 실행 목록을 확인할 수 없어 남은 요청을 중단했습니다."));
            }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true, Name = "그뚠뎃 빠른 실행" };
        worker.SetApartmentState(ApartmentState.STA);
        if (!Running.TryAdd(operation,0)) return Task.FromResult(new LauncherRunResult(0,0,true,"이미 실행 중인 그룹입니다."));
        return Observe();
        async Task<LauncherRunResult> Observe()
        {
            LauncherRunResult? outcome=null;
            try
            {
                if(!child) LauncherActivity.Report(store.FilePath,LauncherSignal.Busy,group.Id);
                if ((selected.Length > 1 && retry == null || group.Workspace!=null && itemIndex==null) && confirm != null &&
                    !store.ConfirmRun(displayed.ActiveProfileId, group, () => Current() && Matches(), confirm))
                    return new(0, 0, true, "실행 그룹을 열지 않았습니다.");
                if (group.Workspace!=null && itemIndex==null)
                {
                    // Re-enter for exactly one validated launch. A different operation key prevents
                    // recursion while the parent keeps exclusive ownership of the whole workspace.
                    return outcome=await LauncherWorkspaceSession.Run(store,displayed,group,()=>Current() && Matches(),
                        async i=>(await RunAsync(store,displayed,groupId,i,current,start,activate,linked,child:true)).Requested==1,
                        retry!=null,fixture);
                }
                worker.Start();
                return outcome=await result.Task;
            }
            finally
            {
                Running.TryRemove(operation,out _);
                if(!child)
                {
                    var signal=outcome==null || outcome.Canceled ? LauncherSignal.Normal :
                        outcome.Failed>0 ? LauncherSignal.Attention : LauncherSignal.Done;
                    LauncherActivity.Report(store.FilePath,signal,group.Id,signal==LauncherSignal.Attention ? ()=>
                    {
                        if(LauncherWorkspaceSession.Find(store,displayed,group) is {} details) LauncherWorkspaceSession.Details(details,store);
                        else MessageBox.Show(outcome!.Message,"실행 결과");
                    }:null);
                }
            }
        }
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
    internal bool IsQuickLauncherTarget() =>
        (Arguments == null || Shortcut != null && DesktopAppOptions(this, ParseArguments(Arguments))) && (DeckAction != "app" ||
        !IsLauncherInterpreter(Executable) && (Alias == null || !IsLauncherInterpreter(Alias)) && (!Packaged || AppId != null));
}
