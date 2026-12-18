using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static class XLStartScreenChecks
{
    private const string Prefix = "propig-xl-start-", Marker = ".xl-start-fixture";
    internal const string Uid = "local-xl-start-owner";
    internal const string GuestKey = "게스트 키 검사", AccountKey = "계정 키 검사";

    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-start-screen"]) { Run(); return true; }
        if (args is ["--deck-activation"]) { Run(activationOnly: true); return true; }
        if (args is ["--deck-edge" or "--deck-launcher-only"])
        {
            string scenario = args[0] == "--deck-edge" ? "edge" : "pair";
            var profile = Directory.CreateTempSubdirectory(Prefix);
            try
            {
                var root = profile.FullName;
                File.WriteAllText(Path.Combine(root, Marker), profile.Name);
                File.WriteAllText(Path.Combine(root,"widget.json"), """{"DesktopShortcutCreated":true}""");
                try { DesktopLayerChecks.RunOnFixtureDesktop($"--xl-start-screen {scenario} \"{root}\"",60_000); }
                catch (Exception error) when (File.Exists(Path.Combine(root,".failure")))
                { throw new InvalidOperationException(File.ReadAllText(Path.Combine(root,".failure")), error); }
            }
            finally { profile.Delete(true); }
            return true;
        }
        if (args is not ["--xl-start-screen", var phase, var path]) return false;
        var directory = new DirectoryInfo(Path.GetFullPath(path));
        if (!DesktopLayerChecks.OnFixtureDesktop() || !string.Equals(directory.Parent?.FullName,
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
            !directory.Name.StartsWith(Prefix, StringComparison.Ordinal) || directory.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            File.ReadAllText(Path.Combine(path, Marker)) != directory.Name) throw new InvalidOperationException("Disposable desktop and profile required.");
        if (phase == "forward")
        {
            using var sender = new PcWidgetWindows.Activation(directory.Name);
            if (sender.Primary) throw new InvalidOperationException("The second instance did not find the fixture's original process.");
            sender.Forward(PcWidgetWindows.LaunchTarget([], automatic: false));
            return true;
        }
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(path, "WidgetBrowser"));
        try { DesktopLayerChecks.RunSta(() => WidgetSessionChecks.ExerciseXLStart(path, phase)); }
        catch (Exception error) { File.WriteAllText(Path.Combine(path, ".failure"), error.ToString()); throw; }
        return true;
    }

    internal static void Run(bool activationOnly = false)
    {
        bool Route(string[] args, bool automatic, string? expected) => PcWidgetWindows.LaunchTarget(args, automatic) == expected;
        if (!Route([],false,PcWidgetWindows.StartScreen) || !Route([],true,null) || !Route(["--startup-widgets"],true,null) ||
            !Route(["propig-widgets:main"],false,"main") || !Route(["propig-widgets:calendar"],false,null) ||
            !Route(["propig-widgets:settings/calendar"],false,null) || !Route(["propig-widgets:mirabox-n4"],false,null) ||
            !Route(["--unknown"],false,"main")) throw new InvalidOperationException("Bare starts and explicit activation routes must stay distinct.");
        foreach (var value in new[]{"{}", """{"StartScreen":false}""", """{"StartScreen":"future"}""", """{"StartScreen":["main"]}"""})
            if (JsonSerializer.Deserialize<Choices>(value)!.StartInManager) throw new InvalidOperationException("Legacy or unknown preferences should open XL.");
        foreach (var phases in new[] { new[] {"manual","manager"}, ["auto"], ["explicit"], ["settings"], ["activation"], ["deck-first"], ["launcher-first"],
                    ["delayed-account"], ["delayed-success"], ["delayed-revoked"], ["delayed-close"], ["delayed-hot"], ["summon"] })
        {
            if (activationOnly && phases[0] is not ("activation" or "deck-first" or "launcher-first" or "delayed-close")) continue;
            var profile = Directory.CreateTempSubdirectory(Prefix);
            try
            {
                var root = profile.FullName;
                File.WriteAllText(Path.Combine(root, Marker), profile.Name);
                File.WriteAllText(Path.Combine(root, "widget.json"), """{"DesktopShortcutCreated":true,"Habits":{"fixture":["keep"]}}""");
                var layout = new WidgetLayoutStore(root,null);
                layout.ReadOrUpdate(l =>
                {
                    var xl = l.Placement("geuttun-xl");
                    xl.Width = 843; xl.Height = 429;
                    if (phases[0] == "auto") WidgetEntry.QuickLauncher.SetOpen(l,null,true);
                });
                var stores = new[] {new GeuttunDeckStore(root,null,GeuttunDeckKind.XL),new GeuttunDeckStore(root,Uid,GeuttunDeckKind.XL)};
                foreach (var (store,title) in stores.Zip(new[]{GuestKey,AccountKey}))
                {
                    store.SetKey(store.Read().ActivePageId,0,new(title,"next-page","","#125A6C","star"));
                }
                var bytes = stores.Select(s => File.ReadAllBytes(s.FilePath)).ToArray();
                var modified = stores.Select(s => File.GetLastWriteTimeUtc(s.FilePath)).ToArray();
                if (phases[0].StartsWith("delayed",StringComparison.Ordinal))
                {
                    var session = JsonSerializer.SerializeToUtf8Bytes(new Session(Uid,"fixture-only-refresh"));
                    File.WriteAllBytes(Path.Combine(root,"session.bin"),ProtectedData.Protect(session,null,DataProtectionScope.CurrentUser));
                }
                foreach (var phase in phases)
                {
                    try { DesktopLayerChecks.RunOnFixtureDesktop($"--xl-start-screen {phase} \"{root}\"",60_000); }
                    catch (Exception error) when (File.Exists(Path.Combine(root,".failure")))
                    { throw new InvalidOperationException(File.ReadAllText(Path.Combine(root,".failure")),error); }
                    Console.WriteLine($"PASS isolated Windows XL startup: {phase}.");
                }
                if (!stores.Select((s,i)=>File.GetLastWriteTimeUtc(s.FilePath) == modified[i] && File.ReadAllBytes(s.FilePath).SequenceEqual(bytes[i])).All(v=>v) ||
                    !layout.Preferences().Habits["fixture"].SequenceEqual(["keep"]) || Directory.Exists(Path.Combine(root,"WidgetBrowser")))
                    throw new InvalidOperationException("Startup must preserve deck bytes, timestamps, legacy habits and native-only rendering.");
            }
            finally { profile.Delete(true); }
        }
    }
}

internal static partial class WidgetSessionChecks
{
    [DllImport("user32.dll", EntryPoint = "GetActiveWindow")] private static extern nint XLActiveOnThread();
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    internal static void ExerciseXLStart(string directory, string phase)
    {
        HabitApp.EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0, forwards = 0, webSessions = 0;
        // Keep all fixture service requests on a loopback listener owned by this disposable process.
        using var localService = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        localService.Start();
        var local = $"http://127.0.0.1:{((IPEndPoint)localService.LocalEndpoint).Port}";
        var controller = new HabitApp(directory, (_,_)=>{ webSessions++; throw new InvalidOperationException("No remote sessions in native start checks."); },
            refreshResponse: (token,cancel) =>
            {
                Check(token == "fixture-only-refresh","The test must never refresh a real account.");
                Interlocked.Increment(ref requests);
                return gate.Task.WaitAsync(cancel);
            }, firebaseEndpoints: new(local, "projects/demo-xl-start/databases/pppp", local, local, "unused", local));
        Rect? expectedBounds = null;
        if (phase is "manual" or "summon" or "edge")
        {
            var monitor = ProPigWindow.WidgetMonitors().First(m => m.Primary);
            var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
            var bounds = WidgetMonitor.Fit(monitor.Work, new Rect(new Point(monitor.Work.Left + 47, monitor.Work.Top + 63),
                WidgetPresentation.FitSize(entry, new Size(843,429), monitor.Work.Size)));
            expectedBounds = bounds;
            new WidgetLayoutStore(directory,null).ReadOrUpdate(layout =>
            {
                var position = layout.Placement(entry.Id);
                position.Left = bounds.Left; position.Top = bounds.Top;
                position.MonitorAnchor = new(monitor.Device, bounds.Left-monitor.Work.Left, bounds.Top-monitor.Work.Top);
            });
        }
        if (phase == "pair") SeedDesktopPair(directory);
        var delayed = phase.StartsWith("delayed",StringComparison.Ordinal);
        var automatic = phase is "auto" or "delayed-hot" or "pair";
        var args = phase switch { "explicit" or "launcher-first" => new[]{"propig-widgets:quick-launcher"}, "settings" => ["propig-widgets:settings/quick-launcher"],
            _ when automatic => ["--startup-widgets"], _ => Array.Empty<string>() };
        controller.QueueStartupPanel(PcWidgetWindows.LaunchTarget(args,automatic));
        if (phase == "launcher-first") controller.QueueStartupPanel(PcWidgetWindows.StartScreen);
        if (phase == "deck-first") controller.QueueStartupPanel(WidgetEntry.QuickLauncher.Id);
        controller.Attach(app,automatic);
        int mainShows = 0;
        app.MainWindow.IsVisibleChanged += (_,_)=>{ if(app.MainWindow.IsVisible) mainShows++; };
        using var receiver = new PcWidgetWindows.Activation(new DirectoryInfo(directory).Name);
        Check(receiver.Primary,"The fixture must be the primary process in its isolated scope.");
        receiver.Listen(app.Dispatcher,id=>{ forwards++; controller.ActivatePanel(id); }, controller.WindowRequests);
        Exception? failure = null;
        app.Startup += (_,_)=>app.Dispatcher.InvokeAsync(async () =>
        {
            try { await Exercise(); Check(webSessions == 0,"XL and launcher startup cannot require a web session."); }
            catch(Exception error) { failure = error; }
            finally { gate.TrySetCanceled(); app.Shutdown(); }
        },DispatcherPriority.ApplicationIdle);
        app.Run();
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();

        ProPigWindow? XL() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(w=>w.SurfaceName==WidgetEntry.ForSurface(DesktopSurface.GeuttunXL).Label);
        bool Launcher() => app.Windows.OfType<ProPigWindow>().Any(w=>w.SurfaceName==WidgetEntry.QuickLauncher.Label && w.IsVisible);
        bool OpenFor(string? owner) => WidgetEntry.ToRestore(new WidgetLayoutStore(directory,null).ReadOrUpdate(),owner).Any(e=>e.Id=="geuttun-xl");
        ComboBox Preference() { app.MainWindow.UpdateLayout(); return Visuals<ComboBox>(app.MainWindow).Single(c=>AutomationProperties.GetName(c)=="앱 시작 화면"); }
        bool HasKey(ProPigWindow? window,string title) => window is { IsVisible:true } &&
            Visuals<Button>(window).Any(b=>AutomationProperties.GetAutomationId(b)=="GeuttunDeckSlot1" && AutomationProperties.GetName(b).Contains(title));
        bool Chosen(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var foreground = GetForegroundWindow();
            // The fixture desktop is never switched to the user's input desktop. If Windows
            // did grant this app the foreground, its front HWND and WPF activation must agree.
            var appInForeground = foreground != 0 && app.Windows.OfType<Window>().Any(w => new WindowInteropHelper(w).Handle == foreground);
            return handle != 0 && XLActiveOnThread() == handle && (!appInForeground || foreground == handle && window.IsActive);
        }
        async Task SendManual()
        {
            var before=forwards;
            var exe=Environment.ProcessPath!;
            var info = new ProcessStartInfo(exe){ UseShellExecute=false, CreateNoWindow=true };
            if (string.Equals(Path.GetFileNameWithoutExtension(exe),"dotnet",StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(typeof(XLStartScreenChecks).Assembly.Location);
            foreach(var arg in new[]{"--xl-start-screen","forward",directory}) info.ArgumentList.Add(arg);
            using var child=Process.Start(info) ?? throw new InvalidOperationException("Cannot launch secondary fixture process.");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Check(child.ExitCode==0,"Secondary launcher did not complete.");
            await WaitFor(()=>forwards==before+1,"The pipe did not deliver exactly one manual launch.");
        }
        Rect Dips(ProPigWindow window)
        {
            var pixels = ProPigWindow.WidgetScreenBounds(window);
            var primary = ProPigWindow.WidgetMonitors().First(m => m.Primary);
            return new Rect(pixels.X/primary.Scale,pixels.Y/primary.Scale,pixels.Width/primary.Scale,pixels.Height/primary.Scale);
        }
        bool Near(Rect a, Rect b) => Math.Abs(a.Left-b.Left)<3 && Math.Abs(a.Top-b.Top)<3 && Math.Abs(a.Width-b.Width)<3 && Math.Abs(a.Height-b.Height)<3;
        (double?, double?, double?, double?) Saved()
        {
            var p = new WidgetLayoutStore(directory,null).ReadOrUpdate().Placement("geuttun-xl");
            return (p.Left, p.Top, p.Width, p.Height);
        }
        void Escape(ProPigWindow window) => window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(window)!, 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        async Task ExerciseSummon()
        {
            await WaitFor(()=>HasKey(XL(),XLStartScreenChecks.GuestKey),"The summon fixture must start from the saved guest XL.");
            var xl = XL()!;
            var home = Dips(xl);
            Check(expectedBounds is {} want && Near(home,want),"The summon fixture must start at the saved placement.");
            await Task.Delay(700);
            var saved = Saved();
            var primary = ProPigWindow.WidgetMonitors().First(m => m.Primary);
            var work = primary.WorkPixels;
            foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.98, 0.98), (0.02, 0.03) })
            {
                int px = (int)(work.Left + work.Width*fx), py = (int)(work.Top + work.Height*fy);
                controller.ToggleXLSummon((px,py));
                Check(ReferenceEquals(xl,XL()) && xl.IsVisible && xl.Topmost,"A summon must reuse the open XL above other windows.");
                var shown = Dips(xl);
                var inside = primary.Work;
                Check(shown.Left>=inside.Left-1 && shown.Top>=inside.Top-1 && shown.Right<=inside.Right+1 && shown.Bottom<=inside.Bottom+1,
                    "A summoned XL must stay fully inside the pointer monitor's work area.");
                var pointer = new Point(px/primary.Scale, py/primary.Scale);
                var centred = new Point(shown.Left+shown.Width/2, shown.Top+shown.Height/2);
                if (fx == 0.5) Check(Math.Abs(centred.X-pointer.X)<3 && Math.Abs(centred.Y-pointer.Y)<3,"An unconstrained summon must centre the XL on the pointer.");
                else Check(shown.Contains(pointer),"A summon near the screen edge must still place the XL under the pointer.");
                await Task.Delay(700);
                Check(Saved()==saved,"The temporary summon position must never be saved as the XL placement.");
                Escape(xl);
                Check(ReferenceEquals(xl,XL()) && xl.IsVisible && !xl.Topmost && Near(Dips(xl),home),"Esc must return the XL to its saved placement.");
            }
            var middle = ((int)(work.Left + work.Width/2), (int)(work.Top + work.Height/2));
            controller.ToggleXLSummon(middle, true);
            Check(xl.CurrentDeck?.VisibleShelf == true && xl.Topmost, "Summon images directly.");
            controller.ToggleXLSummon(middle, false);
            Check(ReferenceEquals(xl,XL()) && xl.CurrentDeck?.VisibleShelf == false, "Switch to clipboard in the same visit.");
            Escape(xl);
            Check(xl.CurrentDeck?.VisibleShelf == null && !xl.Topmost && Near(Dips(xl),home) && Saved()==saved,
                "Shelf summons restore the keys and never persist the pointer location.");
            xl.CurrentDeck!.VisitShelf(false);
            controller.ToggleXLSummon(middle, true);
            Escape(xl);
            Check(xl.CurrentDeck.VisibleShelf == false && Near(Dips(xl),home), "Return to the prior shelf after a visit.");
            xl.CurrentDeck.VisitShelf(null);
            xl.ApplyPresentation(new DesktopWidgetPlacement { Window = new(LockPosition: true) });
            var locked = Dips(xl);
            foreach (var previous in new bool?[] { false, true, null })
            {
                xl.CurrentDeck.VisitShelf(previous);
                bool target = previous != true;
                controller.ToggleXLSummon(middle, target);
                Check(xl.CurrentDeck.VisibleShelf == target && Near(Dips(xl), locked) && xl.IsLayoutLocked,
                    "A locked visit shows its destination in place.");
                if (previous == null)
                {
                    controller.ToggleXLSummon(middle, !target);
                    Check(xl.CurrentDeck.VisibleShelf == !target, "A locked visit can switch shelves.");
                }
                Check(GeuttunDeckInspectorChecks.SendKey(xl.CurrentDeck, System.Windows.Input.Key.Escape),
                    "The shelf handles Esc.");
                Check(xl.CurrentDeck.VisibleShelf == previous && Near(Dips(xl), locked) && xl.IsLayoutLocked && Saved()==saved,
                    "Esc must restore the previous locked shelf or key page without moving the window.");
            }
            xl.ApplyPresentation(new DesktopWidgetPlacement { Window = new(LockPosition: false) });
            controller.ToggleWidgetVisibility();
            Check(!xl.IsVisible,"The group hide shortcut must hide the XL fixture.");
            controller.ToggleXLSummon(middle);
            Check(xl.IsVisible,"A group-hidden XL must still answer a summon.");
            Escape(xl);
            Check(!xl.IsVisible,"Ending the visit must hide the XL again.");
            controller.ToggleWidgetVisibility();
            Check(xl.IsVisible && Near(Dips(xl),home),"Showing hidden widgets must bring the XL back to its saved placement.");
            controller.ActivatePanel("quick-launcher");
            await WaitFor(()=>Launcher(),"The fixture needs a second widget in the hidden group.");
            controller.ToggleWidgetVisibility();
            Check(!xl.IsVisible && !Launcher(),"Both widgets must be group-hidden.");
            controller.ToggleXLSummon(middle);
            controller.ToggleWidgetVisibility();
            Check(Launcher(),"Show All during a visit must show the other hidden widgets.");
            Escape(xl);
            Check(xl.IsVisible && Near(Dips(xl),home),"Show All during a visit must leave the XL shown at home afterwards.");
            xl.WindowState = WindowState.Maximized;
            controller.ToggleWidgetVisibility();
            controller.ToggleXLSummon(middle);
            Escape(xl);
            controller.ToggleWidgetVisibility();
            Check(xl.IsVisible && xl.WindowState==WindowState.Maximized,"A hidden maximized XL must show maximized again after a visit.");
            xl.WindowState = WindowState.Normal;
            Check(Near(Dips(xl),home),"Leaving maximized must return the XL to its saved placement.");
            xl.WindowState = WindowState.Minimized;
            controller.ToggleXLSummon(middle);
            Check(xl.WindowState==WindowState.Normal && xl.IsVisible,"A minimized XL must be summoned in its normal state.");
            Escape(xl);
            Check(xl.WindowState==WindowState.Minimized,"Ending a summon must minimize the XL again.");
            xl.WindowState = WindowState.Normal;
            xl.RequestClose();
            Check(XL()==null && !OpenFor(null),"Closing the XL must clear its saved open state.");
            controller.ToggleXLSummon(middle);
            var visit = XL();
            Check(visit is {IsVisible:true} && visit.Topmost && !OpenFor(null),"Summoning a closed XL must not mark it open for the next sign-in.");
            Escape(visit!);
            Check(XL()==null && !OpenFor(null),"Ending a visit to a closed XL must close it again without changing the saved list.");
            await Task.Delay(700);
            Check(Saved()==saved,"Opening and closing a summoned XL must preserve its saved placement.");
            controller.ToggleXLSummon(middle, false);
            await WaitFor(() => XL()?.CurrentDeck?.VisibleShelf == false, "Direct clipboard visit from a closed XL.");
            Escape(XL()!);
            Check(XL()==null && !OpenFor(null), "Clipboard summons must not reopen a previously closed deck on startup.");

            controller.ToggleXLSummon(middle);
            Check(XL() is {IsVisible:true} && !OpenFor(null),"A second visit to the closed XL must again be temporary.");
            var editingVisit = Visuals<GeuttunDeckView>(XL()!).Single();
            editingVisit.OpenEditor();
            Check(editingVisit.IsEditing, "호출된 그뚠뎃에서 오른쪽 편집 패널을 엽니다.");
            await SendManual();
            var kept = XL();
            Check(kept is {IsVisible:true} && !kept.Topmost && OpenFor(null) && editingVisit.IsEditing,
                "편집 중 다시 실행하면 같은 그뚠뎃과 편집 상태를 유지합니다.");
            ClickButton((Button)editingVisit.FindName("Edit"));
            Check(kept != null && Near(Dips(kept), home), "편집 완료 후 호출 위치 대신 저장한 창 위치와 크기로 복원합니다.");
            Escape(kept!);
            Check(XL() is {IsVisible:true} && Near(Dips(kept!),home),"After a launch the XL is a normal window that Esc does not move.");

            controller.ToggleXLSummon(middle);
            var visited = Dips(kept!);
            kept!.Left += 40;
            SendMessage(new WindowInteropHelper(kept).Handle, 0x0232, 0, 0); // WM_EXITSIZEMOVE, as after a user drag
            Escape(kept);
            Check(Math.Abs(Dips(kept).Left-(visited.Left+40))<3 && !kept.Topmost,"Dragging a summoned XL must keep it where the user dropped it.");
            await Task.Delay(700);
            Check(Saved().Item1 is double left && Math.Abs(left-(visited.Left+40))<3,"A dragged visit must become the XL's saved placement.");
        }
        async Task Exercise()
        {
            if(delayed)
            {
                await WaitFor(()=>requests==1 && !controller.SessionRestored,"The synthetic token refresh did not stop at the gate.");
                if (automatic)
                {
                    Check(XL()==null && mainShows==0,"Unattended restoration cannot show an unrequested XL.");
                    await SendManual();
                }
                await WaitFor(()=>XL() is {IsVisible:true},"A direct launch must show an XL before the refresh gate is released.");
                var early=XL()!;
                early.UpdateLayout();
                Check(Visuals<TextBlock>(early).Any(t=>t.IsVisible && AutomationProperties.GetAutomationId(t)=="GeuttunXLStartupStatus") &&
                    !Visuals<GeuttunDeckView>(early).Any() && !Visuals<WebView2>(early).Any() && mainShows==0 &&
                    !OpenFor(null) && !OpenFor(XLStartScreenChecks.Uid),
                    "Before refresh, the native XL window must explain its status without binding keys or committing a speculative open.");
                await SendManual();
                Check(!controller.SessionRestored && ReferenceEquals(early,XL()),"Repeated activation during refresh must reuse the status window.");
                if (phase == "delayed-close")
                {
                    controller.ActivatePanel("geuttun-xl");
                    early.RequestClose();
                    Check(XL() == null, "A pending XL must be closable.");
                }
                if(phase=="delayed-success") gate.SetResult(new(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    { user_id = XLStartScreenChecks.Uid, id_token = "test-id", refresh_token = "fixture-only-refresh", expires_in = "3600" }))
                });
                else if(phase=="delayed-account") gate.SetException(new HttpRequestException("Isolated offline refresh"));
                else gate.SetResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                { Content=new StringContent("""{"error":{"message":"USER_DISABLED"}}""") });
                await WaitFor(()=>controller.SessionRestored,"The initial restore did not settle.");
                if(phase=="delayed-close")
                    Check(XL()==null && !OpenFor(null) && !OpenFor(XLStartScreenChecks.Uid),"A user-closed pending window must stay closed.");
                else if(phase is "delayed-account" or "delayed-success")
                {
                    await WaitFor(()=>HasKey(XL(),XLStartScreenChecks.AccountKey),"The resolved account did not display its own key.");
                    Check(ReferenceEquals(early,XL()) && !HasKey(XL(),XLStartScreenChecks.GuestKey) && OpenFor(XLStartScreenChecks.Uid) && !OpenFor(null),
                        "The stable locally known owner must keep the same single window and its own saved key.");
                    if (phase == "delayed-account")
                    {
                        controller.ActivatePanel("main");
                        app.MainWindow.UpdateLayout();
                        var signOut = Visuals<Button>(app.MainWindow).Single(b => b.IsVisible && Equals(b.Content, "로그아웃"));
                        ClickButton(signOut);
                        await WaitFor(() => !File.Exists(Path.Combine(directory, "session.bin")), "The fixture account did not sign out.");
                        Check(XL() == null && OpenFor(XLStartScreenChecks.Uid) && !OpenFor(null),
                            "A later sign-out must restore the guest layout without replaying the manual start request.");
                    }
                }
                else
                {
                    await WaitFor(()=>HasKey(XL(),XLStartScreenChecks.GuestKey),"Rejected account must restore guest XL only.");
                    Check(!early.IsVisible && !ReferenceEquals(early,XL()) && !HasKey(XL(),XLStartScreenChecks.AccountKey) &&
                        OpenFor(null) && !OpenFor(XLStartScreenChecks.Uid) && !File.Exists(Path.Combine(directory,"session.bin")),
                        "Revocation must retire the account window without committing its open flag or reusing its content.");
                }
                return;
            }
            await WaitFor(()=>controller.SessionRestored,"Guest restore did not finish.");
            if (phase is "deck-first" or "launcher-first")
            {
                Check(XL()?.CurrentDeck != null && Launcher() && mainShows == 0,
                    "Launching both entry points must keep both windows without showing the manager. Order " + phase);
                return;
            }
            if (phase == "activation")
            {
                using (var cold = new PcWidgetWindows.Activation(new DirectoryInfo(directory).Name + "-cold"))
                {
                    using var sender = new PcWidgetWindows.Activation(new DirectoryInfo(directory).Name + "-cold");
                    Check(cold.Primary && !sender.Primary, "The two entry points must elect a single cold-start owner.");
                    List<string> opened = [];
                    await Task.Run(() =>
                    {
                        sender.Forward(PcWidgetWindows.StartScreen);
                        sender.Forward("geuttun-xl/page/next");
                        sender.Forward(WidgetEntry.QuickLauncher.Id);
                    });
                    cold.Listen(app.Dispatcher, opened.Add, new PcWidgetWindows.OpenRequests());
                    await WaitFor(() => opened.Count >= 2, "Both entry points must survive a slow UI start.");
                    Check(opened.SequenceEqual([PcWidgetWindows.StartScreen, WidgetEntry.QuickLauncher.Id]),
                        "Do not replay a hardware request issued before the windows were ready.");
                    Console.WriteLine("PASS cold activation accepts the deck and launcher before UI startup without replaying a device key.");
                }
                var inbox = controller.WindowRequests;
                void Queue(string id) => inbox.Post(app.Dispatcher, controller.ActivatePanel, id);
                async Task Drain() => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                ProPigWindow Dock() => app.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == WidgetEntry.QuickLauncher.Label);
                await WaitFor(() => XL()?.CurrentDeck != null, "Deck must be ready before a close.");
                Queue(PcWidgetWindows.StartScreen);
                Queue("geuttun-xl");
                Queue("mirabox");
                Queue(WidgetEntry.QuickLauncher.Id);
                XL()!.RequestClose();
                await Drain();
                Check(XL() == null && Launcher(), "A queued open resurrected the closed deck or lost the other launch.");
                Queue(WidgetEntry.QuickLauncher.Id);
                Queue(PcWidgetWindows.StartScreen);
                Dock().RequestClose();
                await Drain();
                Check(!Launcher() && XL()?.CurrentDeck != null, "A stale launcher request survived close or a new app request was dropped.");
                Queue(WidgetEntry.QuickLauncher.Id);
                await Drain();
                Check(Launcher(), "A fresh launch must work immediately.");
                // The native window can disappear well before WPF finishes cleanup.
                // A launch from this point on should reopen it, even if a pre-close
                // activation is still in the dispatcher queue.
                async Task ReopenWhileClosing(ProPigWindow window, string id, Func<ProPigWindow?> find)
                {
                    bool queued = false;
                    window.IsVisibleChanged += (_, _) =>
                    {
                        if (window.IsVisible || queued) return;
                        queued = true;
                        Queue(id);
                    };
                    Queue(id);
                    window.RequestClose();
                    await Drain();
                    Check(queued && find() is { IsVisible: true } next && !ReferenceEquals(window, next),
                        $"A new {id} launch after the old window disappeared must survive cleanup.");
                }
                await ReopenWhileClosing(Dock(), WidgetEntry.QuickLauncher.Id, () => Launcher() ? Dock() : null);
                await ReopenWhileClosing(XL()!, PcWidgetWindows.StartScreen, XL);

                var kept = Dock();
                var pending = new List<string>();
                void Cancel(object? sender, System.ComponentModel.CancelEventArgs args) => args.Cancel = true;
                kept.Closing += Cancel;
                inbox.Post(app.Dispatcher, pending.Add, WidgetEntry.QuickLauncher.Id);
                kept.RequestClose();
                kept.Closing -= Cancel;
                await Drain();
                Check(ReferenceEquals(kept, Dock()) && kept.IsVisible &&
                    pending.SequenceEqual([WidgetEntry.QuickLauncher.Id]),
                    "A cancelled close cannot invalidate a pending launch.");
                Console.WriteLine("PASS fresh deck and launcher opens during teardown, and cancelled close preserves queued requests.");
                var deck = XL();
                var dock = Dock();
                for (int i = 0; i < 20; i++) { Queue(PcWidgetWindows.StartScreen); Queue(WidgetEntry.QuickLauncher.Id); }
                await Drain();
                Check(ReferenceEquals(deck, XL()) && ReferenceEquals(dock, Dock()), "Repeated launches replaced existing windows.");
                List<string> delivered = [];
                var separate = new PcWidgetWindows.OpenRequests();
                void Record(string id) => separate.Post(app.Dispatcher, delivered.Add, id);
                Record(PcWidgetWindows.StartScreen);
                Record("geuttun-xl/page/next");
                Record("main");
                Record("settings/quick-launcher");
                Record("geuttun-xl");
                Record(WidgetEntry.QuickLauncher.Id);
                separate.Dismiss(DesktopSurface.GeuttunXL, startInManager: true);
                separate.Dismiss(DesktopSurface.QuickLauncher);
                Record("geuttun-xl");
                await Drain();
                Check(delivered.SequenceEqual([PcWidgetWindows.StartScreen, "geuttun-xl/page/next", "main", "settings/quick-launcher", "geuttun-xl"]),
                    "Closing both surfaces must preserve the manager, explicit settings, hardware actions and a fresh launch.");
                Console.WriteLine("PASS closed windows reject older activations, other and fresh opens survive, and 40 repeats reuse the same windows.");
                return;
            }
            if (phase == "pair")
            {
                await WaitFor(() => XL()?.CurrentDeck != null && Launcher(), "Restore deck and launcher together.");
                Check(mainShows == 0, "Background launch must not open the manager.");
                await ExerciseDesktopPair(app, controller, directory, XL()!);
                return;
            }
            if(phase=="auto")
            {
                Check(Launcher() && XL()==null && mainShows==0,"Windows startup must restore just the saved windows."); return;
            }
            if(phase=="explicit")
            {
                Check(Launcher() && XL()==null,"An explicit widget shortcut must not open XL."); return;
            }
            if(phase=="settings")
            {
                Check(app.Windows.OfType<Window>().Any(w=>w.IsVisible && w.Title.Contains("설정")) && XL()==null,
                    "An explicit widget settings shortcut must retain its settings-only target."); return;
            }
            if(phase=="manager")
            {
                Check(app.MainWindow.IsVisible && Preference().SelectedIndex==1 && XL()==null,
                    "The saved manager start preference must survive a process restart without opening XL.");
                Preference().SelectedIndex=0;
                app.MainWindow.Close();
                await SendManual();
                await WaitFor(()=>HasKey(XL(),XLStartScreenChecks.GuestKey),"Selecting XL must take effect for the next hot launch.");
                return;
            }
            if(phase=="summon") { await ExerciseSummon(); return; }
            if (phase == "edge")
            {
                await WaitFor(() => XL()?.CurrentDeck != null, "Native deck must load for edge checks.");
                await ExerciseDeckEdge(XL()!, directory, controller, Escape);
                return;
            }
            Check(phase=="manual","Unknown XL startup check phase.");
            await WaitFor(()=>HasKey(XL(),XLStartScreenChecks.GuestKey),"Bare manual launch must open the saved guest XL.");
            var xl=XL()!;
            Check(mainShows==0 && !Visuals<WebView2>(xl).Any(),"Bare manual launch must not flash the old manager or initialize WebView.");
            var pixels = ProPigWindow.WidgetScreenBounds(xl);
            var scale = ProPigWindow.WidgetMonitors().First(m => m.Primary).Scale;
            var actual = new Rect(pixels.X/scale,pixels.Y/scale,pixels.Width/scale,pixels.Height/scale);
            Check(expectedBounds is {} want &&
                Math.Abs(actual.Left-want.Left)<3 && Math.Abs(actual.Top-want.Top)<3 &&
                Math.Abs(actual.Width-want.Width)<3 && Math.Abs(actual.Height-want.Height)<3,
                "The first launch must use the preexisting monitor anchor, position and fitted size.");
            xl.SetWidgetCollapsed(true);
            xl.Hide();
            await SendManual();
            Check(ReferenceEquals(xl,XL()) && xl.IsVisible && !xl.IsWidgetCollapsed && xl.WindowState!=WindowState.Minimized,
                "A secondary no-argument process must bring back the single hidden/folded XL.");
            xl.WindowState=WindowState.Minimized;
            await SendManual();
            Check(ReferenceEquals(xl,XL()) && xl.WindowState!=WindowState.Minimized,"A minimized XL must also be revealed.");
            var manage=xl.ContextMenu!.Items.OfType<MenuItem>().Single(i=>i.Header is "위젯 관리" or "위젯 관리…");
            manage.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,manage));
            Check(app.MainWindow.IsVisible && Preference().SelectedIndex==0,"XL must offer a direct route to the manager.");
            SetActiveWindow(new WindowInteropHelper(app.MainWindow).Handle);
            await WaitFor(()=>XLActiveOnThread()==new WindowInteropHelper(app.MainWindow).Handle,"The manager must first own activation on the fixture UI thread.");
            await SendManual();
            await WaitFor(()=>ReferenceEquals(XL(),xl) && Chosen(xl),
                "Reactivation must raise XL above the already active manager on its UI thread.");
            var draft = new TextBox { Text = "작성 중인 검사 초안" };
            var editor = new Window { Owner = xl, Title = "격리된 XL 편집 대화상자", ShowInTaskbar = false,
                Width = 320, Height = 160, Content = draft };
            var modal = app.Dispatcher.InvokeAsync(() => editor.ShowDialog(), DispatcherPriority.Background);
            await WaitFor(() => editor.IsVisible, "The fixture's XL-owned editor did not open.");
            try
            {
                await SendManual();
                await WaitFor(()=>ReferenceEquals(XL(),xl) && editor.IsVisible && Chosen(editor) && draft.Text == "작성 중인 검사 초안",
                    "Reactivating XL must preserve and raise its owned editor without losing the draft.");
            }
            finally { editor.Close(); }
            await modal.Task;
            xl.RequestClose();
            Check(XL()==null && !app.Dispatcher.HasShutdownStarted && !OpenFor(null),"Closing XL must leave the app running and remember the closed state.");
            var choice=Preference();
            var path=Path.Combine(directory,"widget-state.json");
            var old=File.ReadAllBytes(path);
            using(new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                choice.SelectedIndex=1;
                Check(choice.SelectedIndex==0 && Visuals<TextBlock>(app.MainWindow).Any(t=>t.IsVisible && t.Text.Contains("시작 화면을 저장하지 못했습니다")),
                    "On write failure, keep the prior selection and give a visible retry message.");
            }
            Check(File.ReadAllBytes(path).SequenceEqual(old),"A failed preference save cannot change previous state bytes.");
            choice.SelectedIndex=1;
            Check(new WidgetLayoutStore(directory,null).Preferences().StartInManager,"The existing local settings store must persist a successful selection.");
            app.MainWindow.Close();
            await SendManual();
            Check(app.MainWindow.IsVisible && XL()==null,"Manual reactivation must honor the chosen manager without reopening a closed XL.");
        }
    }
}
