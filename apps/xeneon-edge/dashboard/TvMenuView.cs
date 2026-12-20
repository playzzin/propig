namespace XeneonDashboard;

// Live menu preview only. The remote still uses the normal paired TV buttons.
// No frame is written to disk or exposed to either web page.
internal sealed class TvMenuView : Panel
{
    readonly Func<string?> receiver;
    readonly PictureBox screen=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};
    readonly Label status=new(){TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Top,Height=52,ForeColor=Color.FromArgb(126,239,208)};
    readonly Label guide=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Padding=new Padding(24),AutoEllipsis=true};
    readonly Button action=new(){Text="연결 상태 확인",Dock=DockStyle.Bottom,Height=58,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(31,58,78)};
    readonly System.Windows.Forms.Timer timer=new(){Interval=1200};
    readonly CancellationTokenSource life=new();
    TvScreenSource? source;
    bool pending,mayConnect,openedHere,ended;
    public TvMenuView(Func<string?> receiver)
    {
        this.receiver=receiver;
        Dock=DockStyle.Fill;
        Padding=new Padding(16);
        BackColor=Color.FromArgb(12,24,38);ForeColor=Color.White;
        Font=new Font("Malgun Gothic",12);
        Controls.Add(screen);Controls.Add(guide);Controls.Add(status);Controls.Add(action);
        action.Click+=async (_,_)=>await RefreshFrame(mayConnect);
        timer.Tick+=async (_,_)=>await RefreshFrame(false);
    }
    public void Begin()=>_=RefreshFrame(false);
    void Message(string heading,string message,bool connect=false)
    {
        ClearFrame();timer.Stop();
        status.Text=heading;guide.Text=message;guide.Visible=true;
        mayConnect=connect;action.Text=connect?"시청용 TV에 연결 요청":"연결 상태 다시 확인";action.Visible=true;
    }
    void ClearFrame(){
        screen.Visible=false;
        var old=screen.Image;screen.Image=null;old?.Dispose();
    }
    async Task RefreshFrame(bool connect)
    {
        if(ended||pending)return;
        if(!Visible||FindForm()?.WindowState==FormWindowState.Minimized){
            Message("화면 일시 중지","다시 확인을 누르면 TV 메뉴를 표시해요.");return;
        }
        pending=true;action.Enabled=false;
        var ct=life.Token;
        try{
            string? address=receiver();
            if(!TvScreenSource.PrivateHost(address)||source!=null&&source.Host!=address){
                Message("시청용 TV 확인 필요","시청용 TV와 PC의 네트워크 연결을 확인하세요. 다른 TV로 자동 전환하지 않아요.");return;
            }
            source??=new TvScreenSource(Program.DataFolder,address!);
            if(!timer.Enabled){
                status.Text="시청용 TV 확인 중";
                string state=await source.Status(ct);
                if(ended)return;
                if(state=="missing"&&connect&&receiver()==address){
                    openedHere=true;
                    await source.Connect(ct);
                    state=await source.Status(ct);
                    if(ended)return;
                }
                if(state=="missing"){
                    Message("TV에서 처음 한 번 연결해 주세요",
                        "시청용 TV의 설정 → 시스템 또는 기기 환경설정 → 정보에서\n"+
                        "‘Android TV OS 빌드’를 선택하고 확인을 7번 누르세요.\n\n"+
                        "뒤로 → 개발자 옵션에서 네트워크 ADB를 지원하는지 확인하세요.\n"+
                        "이 기능은 단순 화면 보기보다 넓은 PC 접근 권한을 부여합니다.\n"+
                        "신뢰하는 집 네트워크에서만 사용하고 완료 후 디버깅을 꺼 주세요.\n\n"+
                        "포트 5555를 지원할 때만 연결됩니다. TV에서 내 PC만 승인하세요.\n"+
                        "TV 설정을 바꾸지 않아도 오른쪽 리모컨은 계속 사용할 수 있어요.",true);return;
                }
                if(state!="device"){
                    Message("TV 연결 대기",state=="unauthorized"?
                        "시청용 TV에 뜬 PC 연결 요청을 직접 확인하고 다시 확인을 누르세요.":
                        "TV의 네트워크 연결을 확인하세요. 승인된 기기 한 대에서만 화면을 읽어요.");return;
                }
            }
            if(ended||receiver()!=source.Host)throw new InvalidDataException();
            var bytes=await source.Frame(ct);
            if(ended)return;
            if(receiver()!=source.Host||FindForm()?.WindowState==FormWindowState.Minimized)throw new InvalidDataException();
            using var data=new MemoryStream(bytes,false);
            using var frame=Image.FromStream(data,false,true);
            var old=screen.Image;screen.Image=new Bitmap(frame);old?.Dispose();
            guide.Visible=action.Visible=false;screen.Visible=true;
            status.Text="시청용 TV  ·  "+DateTime.Now.ToString("HH:mm:ss")+" 확인  ·  보호된 영상은 보이지 않을 수 있어요.";
            timer.Start();
        }catch(FileNotFoundException){
            if(!ended)Message("화면 연결 도구가 없어요.","확인된 Android SDK가 필요합니다. 오른쪽 리모컨은 계속 사용할 수 있어요.");
        }catch(Exception){
            if(!ended)Message("TV 화면을 가져오지 못했어요.","TV의 연결 상태와 화면 공유 지원 여부를 확인하세요. 리모컨은 계속 쓸 수 있어요.");
        }finally{pending=false;if(!ended)action.Enabled=true;}
    }
    public void Pause(){
        if(!ended)Message("화면 일시 중지","다시 확인을 누르면 TV 메뉴를 표시해요.");
    }
    void Stop(){
        if(ended)return;
        ended=true;timer.Stop();life.Cancel();ClearFrame();
        if(openedHere&&source!=null)_=Release(source);
    }
    static async Task Release(TvScreenSource own){
        try{await own.Disconnect();}catch(Exception){}
    }
    protected override void Dispose(bool disposing){
        if(disposing&&!ended)Stop();
        if(disposing){timer.Dispose();life.Dispose();}
        base.Dispose(disposing);
    }
}
