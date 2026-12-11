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

    private static void CheckKnob(string root)
    {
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
                Click(Find<ButtonBase>(view,layout is "radial" or "honeycomb" ? "QuickLauncherMascot" : "QuickLauncherProfileName"));
                var sheet=Manager(view,"QuickLauncherConfigProfile");
                Find<Expander>(sheet,"QuickLauncherKnob").IsExpanded=true;Pump();
                Click(Find<ButtonBase>(sheet,"QuickLauncherKnobToggle")); Pump();
                Check(store.ReadAppearance().KnobEnabled,"The opt-in survives a fresh read.");
                if(Locate<TextBlock>(sheet,"QuickLauncherKnobProbe") is {} probe)
                {
                    var handle=FindWindowExW(-3,0,null,"ProPig.LauncherKnob");
                    Check(handle!=0 && System.Windows.Interop.HwndSource.FromHwnd(handle)?.Dispatcher==view.Dispatcher,
                        "The message-only receiver belongs to the isolated test desktop.");
                    using var duplicate=new QuickLauncherKnobHotkeys(_=>throw new InvalidOperationException("Duplicate hotkey received input."));
                    Check(duplicate.Error!=null,"A conflict does not leave partially registered shortcuts.");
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
                }
                CloseManager(view);Pump();
                Check(view.HandleKnob(0) && started.IsEmpty && view.HandleKnob(1) && Selected(0) &&
                    view.HandleKnob(1) && Selected(2),"Select only populated groups. A cold press never opens anything.");
                for (int i=0;i<20;i++) Check(view.HandleKnob(1),"All turn events handled.");
                Pump();
                Check(Selected(2) && started.IsEmpty,"20 turns visit five targets four times without launching.");
                var hostHandle = new System.Windows.Interop.WindowInteropHelper(host).Handle;
                SendMessageW(hostHandle,0x0219,7,0);
                Check(!Selected(2) && view.HandleKnob(0) && started.IsEmpty,"Device changes disarm the previous selection.");
                Check(view.HandleKnob(1) && view.HandleKnob(1) && Selected(2),"A turn can select again after reconnect.");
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
