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
                SwitchTab(sheet, "Buttons");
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
                for (int i=0;i<20;i++) Check(view.HandleKnob(1),"All turn events handled.");
                Pump();
                Check(Selected(2) && started.IsEmpty,"20 turns visit five targets four times without launching.");
                GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view),"launcher-"+layout+".png");
                Check(view.HandleKnob(-1) && Selected(0) && view.HandleKnob(-1) && Selected(7),"Knob wraps across sparse pages.");
                Check(view.HandleKnob(0),"Selected group can be opened.");
                Until(()=>started.Count==1 && Find<ButtonBase>(view,Id(7)).IsEnabled);
                Check(started.Single().FileName==DockUrl(7),"The real launcher path opens the selected target only.");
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
