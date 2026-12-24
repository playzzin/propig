using System.Globalization;
using System.Media;
using System.Text.Json;
namespace XeneonDashboard;

sealed partial class Briefing
{
    readonly HomeBoard board;
    public bool LayoutReady { get; set; }
    readonly System.Windows.Forms.Timer bellTimer=new(){Interval=1000};
    readonly Dictionary<string,(string title,DateTime start)> dates=new();
    Form? popup;
    Label? message;
    readonly List<Bell> activeAlerts=new();
    DateTime ringStarted,lastChime;
    Func<Rectangle?>? alarmArea;
    string? receipt, refusal;
    public void InitReminders(Func<Rectangle?> screen)
    {
        alarmArea=screen; ReadCalendar();
        bellTimer.Tick+=(_,_)=>TickAlarms();bellTimer.Start();
    }
    void CalendarChanged()
    {
        dates.Clear();
        if(calendar is not {} cal||!cal.TryGetProperty("events",out var list))return;
        foreach(var item in list.EnumerateArray()){
            if(item.ValueKind==JsonValueKind.Object && item.TryGetProperty("start",out var dt)&&dt.ValueKind==JsonValueKind.String&&dt.GetString() is {Length:>10} start&&
               DateTimeOffset.TryParse(start,CultureInfo.InvariantCulture,DateTimeStyles.None,out var time)&&
               item.TryGetProperty("key",out var key)&&key.ValueKind==JsonValueKind.String&&key.GetString() is string id&&
               item.TryGetProperty("title",out var name)&&name.ValueKind==JsonValueKind.String)
                dates[id]=(name.GetString()??"일정",time.LocalDateTime);
        }
    }
    public void UpdatePlanner(string raw)
    {
        if(!enabled||disposed)return;
        var end=raw.IndexOf(':',5);
        if(end<6||end>37||!raw[5..end].All(char.IsAsciiLetterOrDigit))return;
        PlannerEdit(raw[5..end],raw[(end+1)..]);
    }
    void PlannerEdit(string request,string change)
    {
        if(Later(()=>PlannerEdit(request,change)))return;
        var before=board.Data.items.Select(i=>i.id).ToArray();
        receipt=request;
        refusal=board.Change(change,DateTime.Now);
        if(refusal==null){
            try{planner.Forget(before.Except(board.Data.items.Select(i=>i.id)));}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){Feedback("Google에 삭제를 전달하지 못했어요.");}
            Soon();
        }
        Publish();receipt=null;refusal=null;
    }
    void TickAlarms()
    {
        if(disposed||board.Data.items.Count==0&&popup==null)return;
        try{
            var now=DateTime.Now;
            if(!enabled&&now.Second==0&&board.Data.items.Any(i=>i.kind=="reminder"))ReadCalendar();
            var area=alarmArea?.Invoke();
            if(area==null){
                popup?.Hide();
                return;
            }
            if(popup is not null){
                if(now-ringStarted>TimeSpan.FromMinutes(5)){EndRing(false);return;}
                if(!popup.Visible)popup.Show();
                LocatePopup(area.Value);
                if(now-ringStarted<TimeSpan.FromMinutes(1)&&now-lastChime>=TimeSpan.FromSeconds(5))Chime(now);
            }
            if(board.Data.items.Count==0)return;
            var version=board.Data.revision;
            var bells=board.Due(now,dates);
            if(version!=board.Data.revision)Publish();
            if(bells.Count==0)return;
            activeAlerts.AddRange(bells);
            ringStarted=now;
            if(popup is null)OpenRing(area.Value);
            if(message!=null)message.Text=string.Join("    ·    ",activeAlerts.Select(x=>x.when.ToString("HH:mm")+"  "+x.title));
            Chime(now);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){
            if(enabled)Feedback("알람 상태를 저장하지 못했습니다.");
        }
    }
    void Chime(DateTime now){
        lastChime=now;
        try{SystemSounds.Exclamation.Play();}catch{}
    }
    void LocatePopup(Rectangle b)
    {
        var box=new Rectangle(b.Left+(b.Width-1320)/2,b.Top+(b.Height-400)/2,1320,400);
        if(popup!=null&&popup.Bounds!=box)popup.Bounds=box;
    }
    void OpenRing(Rectangle target)
    {
        var navy=Color.FromArgb(14,35,58);
        popup=new Form {Text="XENEON EDGE 알람",StartPosition=FormStartPosition.Manual,TopMost=true,
            FormBorderStyle=FormBorderStyle.None,AutoScaleMode=AutoScaleMode.None,ShowInTaskbar=false,BackColor=navy};
        LocatePopup(target);
        message=new Label {ForeColor=Color.White,Font=new Font("Malgun Gothic",30,FontStyle.Bold),
            TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true,Bounds=new(24,25,1272,154)};
        popup.Controls.Add(message);
        foreach(var later in new[]{true,false}){
            var b=new Button{Text=later?"5분 미루기":"알람 끄기",FlatStyle=FlatStyle.Flat,
                Font=new Font("Malgun Gothic",26,FontStyle.Bold),Bounds=new(later?40:676,210,604,148),
                ForeColor=later?Color.White:navy,BackColor=later?Color.FromArgb(39,70,100):Color.FromArgb(119,244,207)};
            b.FlatAppearance.BorderSize=0;b.Click+=(_,_)=>EndRing(later);popup.Controls.Add(b);
        }
        popup.FormClosed+=(_,_)=>{popup=null;message=null;activeAlerts.Clear();};
        popup.Show();
    }
    void EndRing(bool later)
    {
        if(later){
            try{board.Snooze(activeAlerts,DateTime.Now);Publish();}
            catch{if(message!=null)message.Text="미루기를 저장할 수 없습니다. 다시 눌러 주세요.";return;}
        }
        popup?.Close();
    }
    void StopReminders(){bellTimer.Stop();bellTimer.Dispose();popup?.Close();}
}
