using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint FindWindowExW(nint parent,nint after,string? type,string title);
    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint handle,uint message,nint key,nint data);

    private static void NotifyUsb(nint hwnd, int code)
    {
        // WM_DEVICECHANGE arrival/removal require a valid DEV_BROADCAST_HDR.
        var header = Marshal.AllocHGlobal(12);
        try
        {
            Marshal.Copy(new[] { 12, 0, 0 }, 0, header, 3);
            SendToFixture(hwnd, 0x0219, code, header);
        }
        finally { Marshal.FreeHGlobal(header); }
    }

    private static void CheckRetargetedButton(string root)
    {
        var store = new QuickLauncherStore(root, "retarget-launch");
        store.SaveAppearance(new() { WheelSelection = true });
        var state = store.AddAt(0, 0, "도구", [Web(DockUrl(0))]);
        var id = state.Groups.Single().Id;
        var calls = new ConcurrentQueue<string>();
        var clock = new GeuttunDeckPressLogicChecks.ManualClock();
        int doubleClick = System.Windows.Forms.SystemInformation.DoubleClickTime;
        using var view = new QuickLauncherView(store, () => true, p => calls.Enqueue(p.FileName), _ => 0) { RunClock = clock };
        var window = new Window { Width = 420, Height = 520, ShowInTaskbar = false, Content = view };
        ButtonBase Button() => Find<ButtonBase>(view, "QuickLauncherRun-" + id);
        try
        {
            window.Show();
            Pump();
            var oldButton = Button();
            Popup? Notice() => (Popup?)typeof(QuickLauncherView).GetField("notification",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view);
            Check(view.HandleDockWheel(-120, true), "Select a single wheel target.");
            var hint = Notice();
            Check(hint is { IsHitTestVisible: false, IsOpen: true } && view.PressWheel(), "Launch a single wheel target.");
            Until(() => calls.Count == 1 && oldButton.IsEnabled);
            Check(calls.Single() == DockUrl(0), "First launch targeted an unexpected URL.");
            clock.Advance(doubleClick - 1);
            Click(oldButton);
            Check(oldButton.IsEnabled && calls.Count == 1, "A second tap after dispatch opened the same link.");
            Check(view.HandleDockWheel(-120, true) && ReferenceEquals(hint, Notice()) &&
                AutomationProperties.GetItemStatus(oldButton) == "휠로 선택됨", "A new turn needs the same surface and a fresh ring.");
            Check(view.PressWheel() && oldButton.IsEnabled && calls.Count == 1 && Notice() == null &&
                AutomationProperties.GetItemStatus(oldButton) == "", "A filtered duplicate must retire the pending selection.");
            view.RefreshWorkspaceProfile();
            Pump();
            var unchanged = Button();
            Click(unchanged);
            Check(unchanged.IsEnabled && calls.Count == 1, "Reloading an unchanged profile lost the guard.");
            store.EditItem(state.Revision, id, 0, Web(DockUrl(1)));
            view.RefreshWorkspaceProfile();
            Pump();
            var edited = Button();
            Click(edited);
            Check(!edited.IsEnabled || calls.Count == 2, "A newly assigned target was swallowed as a double click.");
            Until(() => calls.Count == 2 && edited.IsEnabled);
            Check(calls.Last() == DockUrl(1), "The newly assigned target was not used.");
            clock.Advance(doubleClick - 1);
            Click(edited);
            Check(calls.Count == 2 && edited.IsEnabled, "Reassigned button opened twice.");
            clock.Advance(1);
            Click(edited);
            Until(() => calls.Count == 3 && edited.IsEnabled);
            Check(calls.Last() == DockUrl(1), "A deliberate repeat at the threshold lost its target.");
            Console.WriteLine("PASS Launcher wheel to click, completed duplicate, reassigned button, exact expiry.");
        }
        finally { window.Close(); Pump(); }
    }

    private static void CheckWheel(string root)
    {
        CheckRetargetedButton(root);
        var legacy = new QuickLauncherStore(root, "legacy-wheel");
        foreach (bool enabled in new[] { true, false })
        {
            legacy.SaveAppearance(new(KnobEnabled: enabled));
            Check(legacy.ReadAppearance() is { WheelSelection: null } old && old.UseWheel == enabled,
                "Prior versions controlled both devices with KnobEnabled.");
        }
        legacy.SaveAppearance(new(KnobEnabled: true) { WheelSelection = false });
        legacy.SaveFolded(true);
        Check(legacy.ReadAppearance() is { UseWheel: false, KnobEnabled: true, Folded: true },
            "Saving another setting lost the independent wheel choice.");
        const string toggleId = "QuickLauncherWheelSelection";
        foreach (bool rehearsal in new[] { true, false })
        {
            var store = new QuickLauncherStore(root, rehearsal ? "wheel-preview" : "wheel-only");
            var state = store.AddAt(0, 0, "첫째", [Web(DockUrl(0))]);
            state = store.AddAt(state.Revision, 1, "둘째", [Web(DockUrl(1))]);
            var started = new ConcurrentQueue<string>();
            using var view = new QuickLauncherView(store, () => true, p => started.Enqueue(p.FileName), _ => 0)
            {
                PreviewExternal = rehearsal ? name => { started.Enqueue(name); return "확인"; } : null
            };
            var host = new Window { Width = 420, Height = 520, ShowInTaskbar = false, Content = view };
            try
            {
                host.Show();
                Pump();
                view.OpenConfiguration();
                var sheet = Manager(view, "QuickLauncherShowNames");
                var toggle = Locate<ToggleButton>(sheet, toggleId);
                Check(toggle is { IsChecked: false }, "Mouse wheel selection should be available without global hotkeys.");
                Check(Locate<Expander>(sheet, "QuickLauncherKnob") == null &&
                    (Locate<ToggleButton>(sheet, "QuickLauncherReuseApps") == null) == rehearsal,
                    "Wheel selection stays independent of hardware and real app activation is disabled in rehearsal.");
                toggle!.IsChecked = true;
                Pump();
                Check(Find<ToggleButton>(sheet, toggleId).IsChecked == true &&
                    !store.ReadAppearance().KnobEnabled, "Mouse operation registered a global hotkey.");
                GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content,
                    rehearsal ? "launcher-wheel-preview.png" : "launcher-wheel.png");
                SwitchTab(sheet, "Connections");
                Check((Locate<Expander>(sheet, "QuickLauncherKnob") == null) == rehearsal,
                    "Only the regular launcher can configure global hotkeys from Connections.");
                CloseManager(view);
                var saved = new QuickLauncherStore(root, rehearsal ? "wheel-preview" : "wheel-only").ReadAppearance();
                Check(saved is { UseWheel: true, KnobEnabled: false } &&
                    !view.HandleKnob(1), "Wheel setting failed to survive a fresh read or enabled receiver.");
                string Id(int slot) => "QuickLauncherRun-" + state.Groups.Single(g => g.Slot == slot).Id;
                bool Marked(int slot) => AutomationProperties.GetItemStatus(Find<ButtonBase>(view, Id(slot))) == "휠로 선택됨";
                bool Roll(int delta) => view.HandleDockWheel(delta, overButtons: true);
                view.ResetPendingDial(TimeSpan.Zero);
                Check(Roll(-120) && Marked(0) &&
                    GeuttunDeckInspectorChecks.SendKey(host, System.Windows.Input.Key.Escape) && !Marked(0) &&
                    started.IsEmpty, "Escape on initial window focus must clear the wheel selection.");
                Check(Roll(-60) && !Marked(0) && Roll(30) && Roll(-90) && !Marked(0) && Roll(-30) && Marked(0),
                    "Trackpad deltas in opposite directions must not be combined.");
                Check(Roll(-60) && Marked(0), "A half step must not select the second target.");
                view.ResetPendingDial(TimeSpan.Zero);
                Check(!Marked(0) && Roll(-60) && !Marked(0) && Roll(-60) && Marked(0) &&
                    Roll(-120) && Marked(1) && started.IsEmpty, "A reset carried over a stale wheel fragment.");
                Check(view.PressWheel(), "Middle click did not use the wheel selection.");
                Until(() => started.Count == 1 && Find<ButtonBase>(view, Id(1)).IsEnabled);
                Check(started.Single() == (rehearsal ? "둘째" : DockUrl(1)) && !Marked(1),
                    "Wheel press activated an incorrect target or failed to consume the selection.");
                view.PressWheel();
                Pump();
                Check(started.Count == 1, "A second press must not launch another item.");
                Check(Roll(-120) && Marked(0) && GeuttunDeckInspectorChecks.SendKey(host, System.Windows.Input.Key.Enter),
                    "Enter on initial window focus must accept the wheel selection.");
                Until(() => started.Count == 2 && Find<ButtonBase>(view, Id(0)).IsEnabled);
                Check(started.Last() == (rehearsal ? "첫째" : DockUrl(0)) && !Marked(0),
                    "Enter did not consume exactly one target.");
                if (rehearsal)
                {
                    var first = Find<ButtonBase>(view, Id(0));
                    first.Focus();
                    Check(Roll(-120) && Marked(0) &&
                        GeuttunDeckInspectorChecks.SendKey(first, System.Windows.Input.Key.Down) &&
                        Find<ButtonBase>(view, Id(1)).IsKeyboardFocused && !Marked(0) && started.Count == 2,
                        "Moving keyboard focus must disarm the previous wheel target before Enter.");
                    var repeat = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        PresentationSource.FromVisual(first), Environment.TickCount, System.Windows.Input.Key.Enter)
                        { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent, Source = first };
                    typeof(System.Windows.Input.KeyEventArgs).GetMethod("SetRepeat",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(repeat, [true]);
                    first.RaiseEvent(repeat);
                    Check(repeat.Handled && started.Count == 2, "Held Enter must not activate a previous focus.");
                    Check(Roll(-120) && Marked(0), "Expiry preselection.");
                    var wait = Stopwatch.StartNew();
                    while (Marked(0) && wait.Elapsed < TimeSpan.FromSeconds(9))
                    {
                        Thread.Sleep(40);
                        Pump();
                    }
                    Check(!Marked(0) && view.PressWheel() && started.Count == 2,
                        "The timer must disarm the selection and a late press cannot launch the target.");
                    Console.WriteLine($"PASS wheel deadline, ring removed and stale press ignored after {wait.ElapsedMilliseconds} ms.");
                }
                Console.WriteLine($"PASS wheel mode {(rehearsal ? "practice" : "regular")} stores the choice, no global keys, Escape, middle click and Enter.");
            }
            finally { host.Close(); Pump(); }
        }
        Console.WriteLine("PASS launcher wheel, independent global keys, high resolution, cancellation, preview and legacy appearance.");
    }

    private static void CheckKnob(string root)
    {
        var attempts = new List<int>();
        var temporary = new LauncherKnobKeys("Ctrl+Shift+F17", "Ctrl+Shift+F18", "Ctrl+Shift+F19");
        using (var blocker = new QuickLauncherKnobHotkeys(_ => { }, temporary, single: true))
        using (var retry = new QuickLauncherKnobHotkeys(attempts.Add, temporary))
        {
            Check(blocker.Error == null && retry.ErrorFor(1) != null && retry.ErrorFor(2) == null &&
                retry.ErrorFor(3) == null, "Only the first chord conflicts.");
            var handle = retry.Handle;
            retry.RetryMissing();
            SendMessageW(handle, 0x0312, 2, (0x81 << 16) | 6);
            blocker.Dispose();
            retry.RetryMissing();
            retry.RetryMissing();
            Check(retry.Handle == handle && retry.Error == null, "Recover only the missing chord in the same receiver.");
            for (int id = 1; id <= 3; id++) SendMessageW(handle, 0x0312, id, ((0x7f + id) << 16) | 6);
            Check(attempts.SequenceEqual([1,-1,1,0]), "Retries deliver each direction exactly once.");
            retry.Dispose();
            retry.RetryMissing();
            using var next = new QuickLauncherKnobHotkeys(_ => { }, temporary);
            Check(next.Error == null, "No hotkeys may survive disposal.");
        }
        foreach (var layout in DockLayouts)
        {
            var store=new QuickLauncherStore(root,"dial-"+layout);
            var state=store.SetLayout(store.Read().Revision,layout);
            state=store.SetButtonCount(state.Revision,6);
            foreach (var (slot,name) in new[] {(0,"작업"),(2,"노트"),(3,"자료"),(5,"음악"),(7,"다음 화면")})
                state=store.AddAt(state.Revision,slot,name,[Web(DockUrl(slot))]);
            var started=new ConcurrentQueue<ProcessStartInfo>();
            bool current=true;
            using var view=new QuickLauncherView(store,()=>current,started.Enqueue,_=>0);
            var host=new Window {Width=520,Height=540,ShowInTaskbar=false,Content=view};
            string Id(int slot) => "QuickLauncherRun-"+state.Groups.Single(g=>g.Slot==slot).Id;
            bool Selected(int slot) => AutomationProperties.GetItemStatus(Find<ButtonBase>(view,Id(slot)))=="노브 선택됨";
            try
            {
                host.Show();Pump();
                Check(!view.HandleKnob(1),"Knob input must be opt-in.");
                Click(Find<ButtonBase>(view, QuickLauncherArrangement.IsStrip(layout) ? "QuickLauncherProfileName" : "QuickLauncherMascot"));
                var sheet = Manager(view, "QuickLauncherConfigMascot-geuttun-basic");
                SwitchTab(sheet, "Connections");
                Find<Expander>(sheet,"QuickLauncherKnob").IsExpanded=true;Pump();
                Click(Find<ButtonBase>(sheet,"QuickLauncherKnobToggle")); Pump();
                Check(store.ReadAppearance().KnobEnabled,"The opt-in survives a fresh read.");
                if(Locate<TextBlock>(sheet,"QuickLauncherKnobProbe") is {} probe)
                {
                    var handle=FindWindowExW(-3,0,null,"ProPig.LauncherKnob");
                    Check(handle!=0 && System.Windows.Interop.HwndSource.FromHwnd(handle)?.Dispatcher==view.Dispatcher,
                        "The message-only receiver belongs to the isolated test desktop.");
                    using var duplicate=new QuickLauncherKnobHotkeys(_=>throw new InvalidOperationException("Duplicate hotkey received input."));
                    Check(Enumerable.Range(1,3).All(i => duplicate.ErrorFor(i) != null), "All three existing chords conflict individually.");
                    var observed = new List<int>();
                    using (var partial = new QuickLauncherKnobHotkeys(observed.Add,
                        new(Right: "Ctrl+Shift+F20", Press: "Ctrl+Alt+F21")))
                    {
                        Check(partial.ErrorFor(1) != null && partial.ErrorFor(2) == null && partial.ErrorFor(3) == null,
                            "A left-turn conflict leaves the other two directions registered.");
                        SendMessageW(partial.Handle, 0x0312, 1, (0x76 << 16) | 7);
                        SendMessageW(partial.Handle, 0x0312, 2, (0x83 << 16) | 7);
                        SendMessageW(partial.Handle, 0x0312, 2, (0x83 << 16) | 6);
                        SendMessageW(partial.Handle, 0x0312, 3, (0x84 << 16) | 3);
                        Check(observed.SequenceEqual([1,0]), "Dispatch only registered IDs with matching modifier bits.");
                    }
                    Check(Find<GeuttunDeckShortcutField>(sheet, "QuickLauncherRecord1").Value == "Ctrl+Alt+Shift+F7" &&
                        Find<GeuttunDeckShortcutField>(sheet, "QuickLauncherRecord2").Value == "Ctrl+Alt+Shift+F8" &&
                        Find<GeuttunDeckShortcutField>(sheet, "QuickLauncherRecord3").Value == "Ctrl+Alt+Shift+F9",
                        "All three controls reuse the XL recorder.");
                    foreach(var (id,key,label) in new[] {(1,0x76,"왼쪽"),(2,0x77,"오른쪽"),(3,0x78,"누름")})
                    {
                        SendMessageW(handle,0x0312,id,(key<<16)|7);
                        Check(probe.Text.Contains("✓ "+label) && probe.Text.Count(c=>c=='✓')==(int)id && started.IsEmpty,
                            "Setup verifies each WM_HOTKEY without running a target.");
                    }
                    Check(probe.Text.Contains("모두 확인"), "All three inputs were acknowledged.");
                    if(layout=="radial") GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content,"launcher-knob-setup.png");
                    Click(Find<ButtonBase>(sheet,"QuickLauncherKnobTestReset"));
                    Check(!probe.Text.Contains('✓') && started.IsEmpty, "Setup reset cannot launch a group.");
                    if (layout == "radial")
                    {
                        var recorder = Find<GeuttunDeckShortcutField>(sheet, "QuickLauncherRecord2");
                        recorder.BeginRecording();
                        Pump();
                        var capture = ((WrapPanel)recorder.Children[0]).Children.OfType<Button>().Single();
                        GeuttunDeckInspectorChecks.SendKey(capture, System.Windows.Input.Key.F20);
                        Pump();
                        Check(store.ReadAppearance().KnobKeys == new LauncherKnobKeys(Right: "F20") && started.IsEmpty,
                            "Recording changes only the chosen direction and does not execute a target.");
                        Click(Find<ButtonBase>(sheet, "KnobDefaults"));
                        Pump();
                        Check(store.ReadAppearance().KnobKeys == null, "Restore the built-in chords.");
                    }
                }
                CloseManager(view);Pump();
                Check(view.HandleKnob(1) && Selected(0),"KVM preselection");
                var hwnd = new System.Windows.Interop.WindowInteropHelper(host).Handle;
                NotifyUsb(hwnd, 0x8004);
                NotifyUsb(hwnd, 0x8000);
                Pump();
                Check(!Selected(0), "USB switch discards the old selection.");
                Check(!view.HandleKnob(1) && !view.HandleKnob(0) && started.IsEmpty,
                    "USB switch drains both queued rotations and presses.");
                if (layout == "radial")
                {
                    Until(() => view.HandleKnob(1));
                    Check(Selected(0) && started.IsEmpty,"Fresh turns recover after the USB settle period.");
                    NotifyUsb(hwnd, 0x8000);
                    Pump();
                    Check(!Selected(0) && !view.HandleKnob(1) && !view.HandleKnob(0), "Arrival alone clears input.");
                    SendToFixture(hwnd,0x0218,4,0);
                    Pump();
                    view.ResetPendingDial(TimeSpan.Zero);
                    Check(!view.HandleKnob(1), "Suspend remains blocked after the settle interval.");
                    SendToFixture(hwnd,0x0218,18,0);
                    Pump();
                    Check(!view.HandleKnob(0), "Resume requires a fresh selection after settling.");
                }
                view.ResetPendingDial(TimeSpan.Zero);
                Check(view.HandleKnob(0) && started.IsEmpty && view.HandleKnob(1) && Selected(0) &&
                    view.HandleKnob(1) && Selected(2),"Select only populated groups. A cold press never opens anything.");
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                Popup? Tip() => (Popup?)typeof(QuickLauncherView).GetField("notification", flags)!.GetValue(view);
                var feedback = Tip();
                Check(feedback is { IsOpen: true, IsHitTestVisible: false }, "Expected the passive dial hint.");
                var burst = Stopwatch.StartNew();
                int[] slots = [3, 5, 7, 0, 2];
                for (int i = 0; i < 20; i++)
                {
                    Check(view.HandleKnob(1), "All turn events handled.");
                    int active = slots[i % slots.Length];
                    string label = state.Groups.Single(g => g.Slot == active).Name;
                    Check(ReferenceEquals(feedback, Tip()) && feedback!.IsOpen &&
                        feedback.Child is Border { Child: StackPanel body } && body.Children[0] is TextBlock caption &&
                        caption.Text.Contains(label, StringComparison.Ordinal) && Selected(active),
                        "Each turn must refresh the same hint and identify the current button, including across pages.");
                }
                Console.WriteLine($"INFO {layout} 20 turns in {burst.ElapsedMilliseconds} ms, one dial hint.");
                Pump();
                Check(Selected(2) && started.IsEmpty,"20 turns visit five targets four times without launching.");
                GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view),"launcher-"+layout+".png");
                Check(view.HandleKnob(1) && Selected(3), "Preselect a third item.");
                typeof(QuickLauncherView).GetMethod("Say", flags)!.Invoke(view, ["설정을 확인해 주세요.", true, null, false]);
                Check(!feedback!.IsOpen && !Selected(3) && view.HandleKnob(0) && started.IsEmpty,
                    "A warning replacing a dial hint must not leave the hidden selection armed.");
                view.ResetPendingDial(TimeSpan.Zero);
                Check(view.HandleKnob(1) && Selected(0) && view.HandleKnob(1) && Selected(2), "Resume after warning.");
                feedback = Tip();
                Check(view.HandleKnob(-1) && Selected(0) && view.HandleKnob(-1) && Selected(7),"Knob wraps across sparse pages.");
                Check(view.HandleKnob(0),"Selected group can be opened.");
                Check(ReferenceEquals(feedback, Tip()) && feedback!.IsOpen && !feedback.IsHitTestVisible &&
                    feedback.Child is Border { Child: StackPanel { Children.Count: 1 } progress } &&
                    progress.Children[0] is TextBlock running && running.Text.Contains("실행 준비 중", StringComparison.Ordinal) &&
                    !Selected(7), "A committed selection must retire its ring and countdown without replacing the passive window.");
                Until(()=>started.Count==1 && Find<ButtonBase>(view,Id(7)).IsEnabled);
                Check(started.Single().FileName==DockUrl(7),"The real launcher path opens the selected target only.");
                Check(ReferenceEquals(feedback, Tip()) && feedback!.IsOpen &&
                    feedback.Child is Border { Child: StackPanel { Children.Count: 1 } result } &&
                    result.Children[0] is TextBlock done && !done.Text.Contains("실행 준비 중", StringComparison.Ordinal),
                    "A completed launch must replace the pending caption on that same surface.");
                view.HandleKnob(0); Pump();
                Check(started.Count==1,"Press is consumed once.");
                view.HandleKnob(1);
                view.SetDockFolded(true); Pump();
                Check(!view.HandleKnob(0),"Folded launchers cannot dispatch.");
                view.SetDockFolded(false); Pump();
                view.HandleKnob(0); Pump();
                current=false;
                Check(!view.HandleKnob(1) && started.Count==1,"Fold and session change cancel pending selection.");
            }
            finally { host.Close();Pump(); }
        }
        Console.WriteLine("PASS knob: five layouts, test mode, opt-in, sparse page wrap, press, fold and stale session");
    }
}
