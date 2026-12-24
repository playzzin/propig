using System.Drawing;
using System.Windows.Forms;

namespace XeneonDashboard;

// The message loop must outlive a temporary loss of the monitor. Only a real
// close of the dashboard (or the end of the Windows session) exits the loop.
sealed class DisplaySession : ApplicationContext
{
    readonly System.Windows.Forms.Timer probe = new();
    readonly Func<Rectangle?> locate;
    DashboardWindow? dashboard;
    Rectangle? candidate;
    int failures;
    bool ended;

    public DisplaySession(bool atLogon, Func<Rectangle?> locate)
    {
        this.locate=locate;
        probe.Tick+=(_,_)=>Check();
        if(atLogon)Program.Report(new{status="starting-at-login",updated=DateTimeOffset.Now});
        Schedule(atLogon?8500:70);
    }

    void Schedule(int ms)
    {
        if(ended)return;
        probe.Stop();
        probe.Interval=ms;
        probe.Start();
    }

    // Windows sends several notifications while the adapter is rebuilding
    // the monitor layout. Wait for a fresh, stable target before showing it.
    void Changed()
    {
        if(ended)return;
        candidate=null;
        failures=0;
        Schedule(160);
    }

    void Check()
    {
        probe.Stop();
        if(ended)return;
        Rectangle? bounds;
        string? reason=null;
        try{bounds=locate();}
        catch(Exception ex){bounds=null;reason=ex.GetType().Name;}
        if(ended)return;

        if(bounds is not Rectangle target||target.Width!=2560||target.Height!=720)
        {
            candidate=null;
            dashboard?.Park();
            if(failures==0||failures%25==0)
                Program.Report(new{status="waiting-for-unique-display",monitor="XENEON EDGE",
                    retrying=true,page=dashboard?.SelectedPage,reason,updated=DateTimeOffset.Now});
            ++failures;
            Schedule(failures<5?500:2000);
            return;
        }
        failures=0;
        if(candidate!=target)
        {
            candidate=target;
            if(dashboard!=null&&dashboard.Bounds!=target)dashboard.Park();
            Schedule(350);
            return;
        }
        if(dashboard==null)
        {
            dashboard=new DashboardWindow(target,Changed);
            MainForm=dashboard;
            dashboard.Show();
        }
        else if(!dashboard.IsDisposed)dashboard.Attach(target);
        // Covers missed notifications after standby and driver reconfiguration.
        Schedule(30000);
    }

    protected override void ExitThreadCore()
    {
        ended=true;
        probe.Stop();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){ended=true;probe.Dispose();}
        base.Dispose(disposing);
    }
}
