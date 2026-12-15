using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Screen = ProPig.Habits.WindowsLaunchMonitor.Display;

namespace ProPig.Habits;

// Relative to rcWork in physical pixels. A placement never contains an HWND, PID or caption.
internal sealed record WorkspaceFrame(string Display, double X, double Y, double Width, double Height, int Show, bool RestoreMax = false)
{
    internal static WorkspaceFrame Capture(Screen d, Rectangle r, int show = 1, bool restoreMax = false) =>
        new(d.Id, (r.Left-d.Work.Left)/(double)d.Work.Width, (r.Top-d.Work.Top)/(double)d.Work.Height,
            r.Width/(double)d.Work.Width, r.Height/(double)d.Work.Height, show, restoreMax);
    internal bool Valid => Display is { Length: 32 } && Display.All(char.IsAsciiHexDigit) &&
        X is >= -8 and <= 8 && Y is >= -8 and <= 8 && Width is > 0 and <= 8 && Height is > 0 and <= 8 && Show is 1 or 2 or 3;

    internal Rectangle Fit(Screen d)
    {
        var w = d.Work;
        int Span(double start,double length,int size) => Math.Clamp(
            (int)Math.Round((start+length)*size)-(int)Math.Round(start*size),1,size);
        int width=Span(X,Width,w.Width);
        int height=Span(Y,Height,w.Height);
        return new(Math.Clamp(w.X+(int)Math.Round(X*w.Width), w.Left, w.Right-width),
            Math.Clamp(w.Y+(int)Math.Round(Y*w.Height), w.Top, w.Bottom-height), width, height);
    }
    // Match the un-clamped rectangle, so dragging a window partly offscreen cannot look like
    // a DPI correction. Only an anchored, exactly scale-proportional resize can be retried.
    internal bool DpiResize(Screen d, Rectangle expected, uint from, uint to)
    {
        if (Show != 1 || Display != d.Id || from == 0 || to == 0 || to == from) return false;
        var work = d.Work;
        return Math.Abs(work.Left + X * work.Width - expected.Left) <= 2 &&
            Math.Abs(work.Top + Y * work.Height - expected.Top) <= 2 &&
            Math.Abs(Width * work.Width - expected.Width * (double)to / from) <= 2 &&
            Math.Abs(Height * work.Height - expected.Height * (double)to / from) <= 2;
    }

    internal static bool Near(Rectangle a, Rectangle b) => Math.Abs(a.X-b.X)<=3 && Math.Abs(a.Y-b.Y)<=3 &&
        Math.Abs(a.Width-b.Width)<=3 && Math.Abs(a.Height-b.Height)<=3;
}

internal sealed record WorkspaceSeat(string TargetKey, string Identity, WorkspaceFrame Frame, string Alias, string? Project=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool ConfirmWindow=false);
internal sealed record WorkspaceDeck(string Profile, string Page, WorkspaceFrame Frame, string Alias);
internal sealed record LauncherWorkspace(string Machine, string Icon, WorkspaceSeat?[] Seats, int Focus,
    WorkspaceDeck? Deck, bool Reconnect, string? SwitchTo=null)
{
    internal static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static string Here => Digest(Environment.MachineName.ToUpperInvariant());
    internal static string Key(LauncherItem item) => Digest(item.Action+"\n"+(item.Action=="web"?item.Target:item.Target.ToUpperInvariant()));
    internal static string Signature(LauncherGroup group) => Digest(JsonSerializer.Serialize(new { group.Id,
        Targets = group.Items.Select(Key), group.Workspace }));
    internal static readonly string[] Icons = ["▦","⌘","✦","▶","◈","☕","★","⚑"];
    internal bool Valid => Machine is {Length:64} && Icons.Contains(Icon) && Seats is {Length: > 0 and <= QuickLauncherStore.MaxItems} &&
        Focus >= -1 && Focus < Seats.Length && Seats.All(s => s == null || s is
            { TargetKey.Length:64, Identity.Length:64, Frame.Valid:true, Alias.Length:<=32 } &&
            (s.Project==null || GeuttunDeckDropTargets.IsLocalShape(s.Project))) &&
        (Deck == null || Deck is { Profile.Length: >0 and <=64, Page.Length: >0 and <=128, Frame.Valid:true, Alias.Length:<=32 });
    internal bool Bound(LauncherGroup group) => Seats.Length == group.Items.Count &&
        Seats.Select((s,i) => s == null || s.TargetKey == Key(group.Items[i])).All(x=>x);

    // The caption stays in the picker. Code changes its first title segment for every active file.
    internal static string Identity(LauncherItem item, string windowClass, string title)
    {
        // WPF registers HwndWrapper[...;thread;guid] separately for every new window, and
        // Windows Forms appends process-specific class suffixes. Neither is a project identity.
        if(windowClass.StartsWith("HwndWrapper[",StringComparison.Ordinal)) windowClass="HwndWrapper";
        if(windowClass.StartsWith("WindowsForms10.Window.",StringComparison.Ordinal)) windowClass="WindowsForms10.Window";
        var discriminator = "";
        if (item.Action == "app")
        {
            var parts = title.Split(" - ", StringSplitOptions.TrimEntries);
            discriminator = Path.GetFileName(item.Target).Equals("code.exe",StringComparison.OrdinalIgnoreCase)
                && parts.Length >= 2 ? parts[^2] : title;
        }
        return Digest(Key(item)+"\n"+windowClass+"\n"+discriminator.Trim().ToUpperInvariant());
    }
}

internal sealed partial class QuickLauncherStore
{
    internal LauncherState SaveWorkspace(long revision, string? existing, int? slot, string name,
        List<LauncherItem> items, LauncherWorkspace plan) => Access(revision, groups =>
    {
        if (items.Count is 0 or > MaxItems) throw new ArgumentException($"창을 1~{MaxItems}개 선택하세요.");
        if (existing == null && groups.Count == MaxGroups) throw new ArgumentException("이 프로필에 빈칸이 없습니다.");
        var original = existing == null ? null : Find(groups,existing);
        if (original == null)
        {
            slot ??= FreeInOrder(groups,1).First();
            RequireEmpty(groups,slot.Value);
        }
        var group = (original ?? new LauncherGroup(Guid.NewGuid().ToString("N"),name,[]) { Slot=slot }) with
            { Name=Name(name), Items=items.ToList(), Workspace=plan };
        if (!plan.Valid || !plan.Bound(group)) throw new InvalidDataException("연결된 창과 실행 대상을 다시 확인하세요.");
        if (original == null) groups.Add(group);
        else groups[groups.IndexOf(original)] = group;
        SortGroups(groups);
        return true;
    }, destructive:true);
}

// Process identity only lives until this run ends.
internal sealed record WorkspaceWindow(nint Handle, uint Pid, DateTime Born, LauncherItem Item, string Identity,
    string Caption, WorkspaceFrame Frame)
{
    internal bool SameLife(WorkspaceWindow other) => Handle==other.Handle && Pid==other.Pid && Born==other.Born &&
        Identity==other.Identity && LauncherWorkspace.Key(Item)==LauncherWorkspace.Key(other.Item);
}
internal sealed record WorkspaceScan(Screen[] Screens, List<WorkspaceWindow> Windows, bool Complete, bool BrowserOpen = false)
{
    internal bool Collides(WorkspaceWindow source) => Windows.Any(w => w.Handle!=source.Handle &&
        w.Identity==source.Identity && LauncherWorkspace.Key(w.Item)==LauncherWorkspace.Key(source.Item));

    // A basename is not proof of an explicit project path. A full root in the title can
    // prove a match, otherwise allow the user to choose but never guess from z-order.
    private static bool? MatchesProject(WorkspaceWindow w,WorkspaceSeat seat)
    {
        if (seat.Project==null) return null;
        var parts=w.Caption.Split(" - ",StringSplitOptions.TrimEntries);
        if (parts.Length<2 || !Path.IsPathFullyQualified(parts[^2])) return null;
        return string.Equals(Path.TrimEndingDirectorySeparator(parts[^2].Replace('/','\\')),
            Path.TrimEndingDirectorySeparator(seat.Project.Replace('/','\\')),StringComparison.OrdinalIgnoreCase);
    }

    internal WorkspaceWindow[] Candidates(WorkspaceSeat seat) => Windows.Where(w =>
        w.Identity==seat.Identity && LauncherWorkspace.Key(w.Item)==seat.TargetKey &&
        MatchesProject(w,seat)!=false).ToArray();

    internal (WorkspaceWindow? Window, bool Ambiguous) Match(LauncherItem item, WorkspaceSeat seat)
    {
        if (!Complete || seat.TargetKey!=LauncherWorkspace.Key(item)) return (null,true);
        var exact=Candidates(seat);
        if (exact is [var one] && (seat.Project==null ? !seat.ConfirmWindow : MatchesProject(one,seat)==true))
            return (one,false);
        return (null,Windows.Any(w=>LauncherWorkspace.Key(w.Item)==seat.TargetKey) || item.Action=="web" && BrowserOpen);
    }
}
