using NAudio.Wave;
using System.Diagnostics;

sealed class VoicePanel : Form
{
    readonly string root;
    readonly Label state=new(),hint=new();
    readonly Button run=new();
    readonly System.Windows.Forms.Timer watch=new(){Interval=650};
    WaveInEvent? capture;
    volatile bool listening;
    bool transition,executing;
    long last;
    public VoicePanel(string root,EventWaitHandle signal){
        this.root=root;
        Text="그뚠뎃 · PC 음성 대기";
        AutoScaleMode=AutoScaleMode.None;
        float scale=Math.Clamp(DeviceDpi/96f,1.0f,2.0f);
        int S(int n)=>(int)Math.Round(n*scale);
        BackColor=Color.FromArgb(13,25,40);ForeColor=Color.White;
        Font=new Font("Malgun Gothic",11);
        ClientSize=new Size(S(500),S(466));MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedSingle;
        StartPosition=FormStartPosition.CenterScreen;
        var green=Color.FromArgb(129,234,206);var faint=Color.FromArgb(185,205,223);
        Label Line(int y,string txt,float size,Color c,int height=43,Label? source=null){
            var label=source??new Label();
            label.SetBounds(S(20),S(y),S(460),S(height));
            label.TextAlign=ContentAlignment.MiddleCenter;label.Text=txt;label.Font=new Font("Malgun Gothic",size*1.34f*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            label.ForeColor=c;Controls.Add(label);return label;
        }
        Line(15,"그뚠뎃   /   SKYDIVE",11,green);
        Line(57,"PC 음성 대기 꺼짐",19,Color.White,50,state);
        Line(112,"“스카이다이브 시작”\n“스카이다이브 종료”",16,green,88);
        Line(205,"PC에서 기본 마이크로 두 명령을 구분합니다.\n이 대기 창은 음성을 저장하거나 보내지 않습니다.",10.5f,faint,62);
        Line(269,"화면 공유는 Skydive에서 직접 선택합니다.",10,Color.White,46,hint);
        run.SetBounds(S(43),S(327),S(414),S(60));run.FlatStyle=FlatStyle.Flat;run.FlatAppearance.BorderSize=0;
        run.Font=new Font("Malgun Gothic",17*scale,FontStyle.Bold,GraphicsUnit.Pixel);run.BackColor=green;run.ForeColor=BackColor;
        run.Text="마이크 켜고 명령 듣기";run.Click+=(_,_)=>{if(listening)Stop();else Start();};Controls.Add(run);
        Line(399,"최소화하면 계속 듣고, 이 창을 닫으면 멈춥니다.",10,faint);
        watch.Tick+=(_,_)=>{if(signal.WaitOne(0)){WindowState=FormWindowState.Normal;Activate();}};
        watch.Start();
        FormClosing+=(_,_)=>Stop();
        FormClosed+=(_,_)=>watch.Dispose();
    }
    void Stop(){
        listening=false;
        if(capture==null)return;
        run.Enabled=false;
        try{capture.StopRecording();}catch(Exception){capture.Dispose();capture=null;}
    }
    async void Start(){
        if(transition||listening||capture!=null)return;
        transition=true;run.Enabled=false;state.Text="한국어 인식 준비 중";
        hint.Text="잠시 기다려 주세요.";
        Command? model=null;
        try{
            model=await Task.Run(()=>new Command(root));
            if(IsDisposed){model.Dispose();return;}
            var engine=model;
            var device=new WaveInEvent{WaveFormat=new WaveFormat(16000,16,1),BufferMilliseconds=100,NumberOfBuffers=8};
            capture=device;
            device.DataAvailable+=(_,e)=>{
                if(!listening)return;
                try{
                    long stamp=Environment.TickCount64;
                    int result=engine.Push(e.Buffer,e.BytesRecorded);
                    if(result!=0&&listening&&!IsDisposed)
                        BeginInvoke(()=>{if(capture==device&&Environment.TickCount64-stamp<3000)Execute(result);});
                }catch(Exception){
                    listening=false;if(!IsDisposed&&IsHandleCreated)BeginInvoke(Stop);
                }finally{Array.Clear(e.Buffer);}
            };
            device.RecordingStopped+=(_,e)=>{
                listening=false;device.Dispose();engine.Dispose();
                if(IsDisposed)return;
                capture=null;run.Text="마이크 켜고 명령 듣기";run.Enabled=true;
                Text="그뚠뎃 · PC 음성 대기";state.Text="PC 음성 대기 꺼짐";
                hint.Text=e.Exception==null?"화면 공유는 Skydive에서 직접 선택합니다.":"기본 마이크를 확인해 주세요.";
            };
            listening=true;
            device.StartRecording();
            state.Text="PC 음성 대기 중";run.Text="마이크 대기 중지";
            Text="그뚠뎃 · 마이크 사용 중";hint.Text="다른 소리가 멈춘 뒤 명령을 한 번 말씀하세요.";
        }catch(Exception){
            listening=false;capture?.Dispose();capture=null;model?.Dispose();
            if(!IsDisposed){state.Text="마이크를 열 수 없어요";hint.Text="기본 입력 장치와 한국어 모델을 확인하세요.";}
        }finally{transition=false;if(!IsDisposed)run.Enabled=true;}
    }
    async void Execute(int code){
        long now=Environment.TickCount64;
        if(!listening||executing||now-last<1600||code is not (1 or 2))return;
        executing=true;last=now;
        try{
            string exe=Path.GetFullPath(Path.Combine(root,"..","VoiceBridge","ProPig.Habits.exe"));
            string desk=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XeneonPage56","Dashboard","Run","XeneonDashboard.exe");
            hint.Text=code==1?"스카이다이브를 여는 중":"스카이다이브 작업을 멈추는 중";
            using var p=Process.Start(new ProcessStartInfo(exe,code==1?"--skydive-start":"--skydive-stop"){UseShellExecute=false});
            if(p==null)throw new IOException();
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if(IsDisposed||!listening)return;
            if(p.ExitCode!=0){hint.Text="작업 상태를 확인할 수 없어요. Skydive를 확인하세요.";return;}
            hint.Text=code==1?"Skydive 음성 작업 중":"Skydive 음성 작업이 중지됐어요.";
            if(code==1&&File.Exists(desk)){using var hub=Process.Start(new ProcessStartInfo(desk,"--roomdesk"){UseShellExecute=false});}
        }catch(Exception){if(!IsDisposed)hint.Text="그뚠뎃 음성 연결을 확인해 주세요.";}
        finally{executing=false;}
    }
}
