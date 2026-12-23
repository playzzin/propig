// Windows-only. No window handles, process names, coordinates or commands
// from the widget. Use a fresh title challenge for a newly detached popup,
// or a two-step geometry challenge for an unresponsive existing window.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;

namespace EdgeMusic {
internal static class DisplayHost {
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L,T,R,B; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Monitor {
        public int cb; public Rect bounds,work; public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Device {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string desc;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string key;
    }
    delegate bool ScreenProc(IntPtr h, IntPtr dc, IntPtr r, IntPtr data);
    delegate bool WindowProc(IntPtr h, IntPtr data);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpi);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, ScreenProc fn, IntPtr data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref Monitor m);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string adapter, int i, ref Device d, int flags);
    [DllImport("user32")] static extern bool EnumWindows(WindowProc fn, IntPtr data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int length);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int length);
    [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr h, string prop, IntPtr v);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string prop);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h, string prop);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr where,int x,int y,int w,int d,int flags);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr h,int n);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32")] static extern ulong GetTickCount64();
    static readonly IntPtr Top=new IntPtr(-1),Normal=new IntPtr(-2);
    static Rect area;
    static IntPtr hwnd;
    static int pid;
    static long born;
    static string prop;
    static Process peer;
    static bool active;
#if TEST
    static bool unplug,escapeTest,simulateNoInvoke;
    [DllImport("Shcore")] static extern int GetDpiForMonitor(IntPtr h,int type,out uint x,out uint y);
    static int Screens(){
        EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr h,IntPtr dc,IntPtr rect,IntPtr data){
            Monitor m=new Monitor();m.cb=Marshal.SizeOf(m);uint dx,dy;
            if(GetMonitorInfo(h,ref m) && GetDpiForMonitor(h,0,out dx,out dy)==0)
                Console.WriteLine((m.bounds.R-m.bounds.L)+"x"+(m.bounds.B-m.bounds.T)+"@"+dx);
            return true;
        },IntPtr.Zero);
        return 0;
    }
#endif
    static readonly ConcurrentQueue<string> input=new ConcurrentQueue<string>();
    static ulong deadline;
    const int noActivate=0x10|0x200, noMove=noActivate|1|2;
    static bool matches(Rect a,Rect b) {return a.L==b.L && a.T==b.T && a.R==b.R && a.B==b.B;}
    static bool Locate(out Rect value) {
        Rect result=new Rect();int found=0;bool valid=true;
        bool scanned=EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr h,IntPtr dc,IntPtr rect,IntPtr data) {
            Monitor m=new Monitor();m.cb=Marshal.SizeOf(m);
            if(!GetMonitorInfo(h,ref m)){valid=false;return true;}
            int displays=0;bool edge=false;
            for(int i=0;i<32;i++){
                Device d=new Device();d.cb=Marshal.SizeOf(d);
                if(!EnumDisplayDevices(m.name,i,ref d,0))break;
                if((d.flags&1)==0)continue;
                displays++;
                if((d.id??"").StartsWith(@"MONITOR\CRXED00\",StringComparison.OrdinalIgnoreCase))edge=true;
            }
#if TEST
            if(unplug || Environment.GetEnvironmentVariable("EDGE_TEST_UNPLUG")=="1")edge=false;
#endif
            if(edge){
                found++;result=m.bounds;
                if(displays!=1 || (m.flags&1)!=0 || result.R-result.L!=2560 || result.B-result.T!=720)valid=false;
            }
            return true;
        },IntPtr.Zero);
        value=result;
        return valid && scanned && found==1;
    }
    static bool SameScreen(){Rect now;return Locate(out now)&&matches(now,area);}
    static bool Chrome(IntPtr h){
        StringBuilder name=new StringBuilder(128);
        return GetWindow(h,4)==IntPtr.Zero && GetClassName(h,name,name.Capacity)>0 && name.ToString()=="Chrome_WidgetWin_1";
    }
    static bool KnownBinary(string path) {
#if TEST
        if(String.Equals(path,Environment.GetEnvironmentVariable("EDGE_TEST_CHROMIUM"),StringComparison.OrdinalIgnoreCase))return true;
#endif
        foreach(var key in new[]{"ProgramFiles","ProgramFiles(x86)","LOCALAPPDATA"}){
            string root=Environment.GetEnvironmentVariable(key);
            if(!String.IsNullOrEmpty(root) && String.Equals(path,Path.Combine(root,@"Google\Chrome\Application\chrome.exe"),StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    static bool Owned() {
        int current;
        if(hwnd==IntPtr.Zero || String.IsNullOrEmpty(prop) || !Chrome(hwnd) ||
           GetWindowThreadProcessId(hwnd,out current)==0 || current!=pid ||
           GetProp(hwnd,prop)!=new IntPtr(1))return false;
        try {using(var p=Process.GetProcessById(current))return p.StartTime.ToFileTimeUtc()==born && KnownBinary(p.MainModule.FileName);}
        catch{return false;}
    }
    static bool Tagged(){return Owned() && GetProp(hwnd,prop+"-shown")!=IntPtr.Zero;}
    static void Release(bool minimize) {
        active=false;
        if(!Tagged())return;
        SetWindowPos(hwnd,Normal,0,0,0,0,noMove);
        if(minimize && Owned())ShowWindowAsync(hwnd,7);
        if(Owned())RemoveProp(hwnd,prop+"-shown");
    }
    static void Drop(){
        Release(true);
        if(Owned())RemoveProp(hwnd,prop);
        hwnd=IntPtr.Zero;
        if(peer!=null){peer.StandardInput.Close();peer.Dispose();peer=null;}
    }
    static HashSet<IntPtr> existing;
    static bool Probe(){
        if(!SameScreen())return false;
        if(hwnd!=IntPtr.Zero)return true;
        existing=new HashSet<IntPtr>();
        return EnumWindows(delegate(IntPtr h,IntPtr ignored){
            if(Chrome(h))existing.Add(h);
            return true;
        },IntPtr.Zero);
    }
    // The renderer may be blocked by a browser-owned dialog. Match two
    // independent size changes made via chrome.windows on a single existing
    // Music window. No title, URL, window handle or coordinates cross the pipe.
    static IntPtr measured;
    static int measuredPid;
    static string measurement;
    static bool Measure(string token,bool second,out IntPtr candidate){
        candidate=IntPtr.Zero;
        Guid id;
        if(existing==null || hwnd!=IntPtr.Zero || !SameScreen() ||
           !Guid.TryParseExact(token,"D",out id) || (second && measurement!=token))return false;
        string hex=id.ToString("N");
        int i=second?4:0;
        int width=(second?1100:760)+2*(Convert.ToInt32(hex.Substring(i,2),16)%128);
        int height=(second?560:420)+2*(Convert.ToInt32(hex.Substring(i+2,2),16)%64);
        for(int attempt=0;attempt<18;attempt++){
            int hits=0;IntPtr match=IntPtr.Zero;
            foreach(IntPtr h in existing){
                Rect r;
                if(!Chrome(h) || !IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h,out r))continue;
                uint dpi=GetDpiForWindow(h);
                if(dpi<96 || dpi>480 || Math.Abs((r.R-r.L)-width*dpi/96.0)>2 ||
                   Math.Abs((r.B-r.T)-height*dpi/96.0)>2)continue;
                match=h;hits++;
            }
            if(hits>1)return false;
            if(hits==1){
                int process;
                if(GetWindowThreadProcessId(match,out process)==0)return false;
                if(second){
                    if(match!=measured || process!=measuredPid)return false;
                }else{
                    measured=match;measuredPid=process;measurement=token;
                }
                candidate=match;
                return true;
            }
            Thread.Sleep(20);
        }
        return false;
    }
    static bool Recover(string token){
        IntPtr candidate;
        return Measure(token,true,out candidate) && Attach(candidate);
    }
    static bool HasFocus(){
        // A Chrome dialog can own keyboard focus above the actual browser.
        IntPtr h=GetForegroundWindow();
        for(int i=0;i<8 && h!=IntPtr.Zero;i++){
            if(h==hwnd)return true;
            h=GetWindow(h,4);
        }
        return false;
    }
    static bool Bind(string token) {
        Guid id;
        if(!Guid.TryParseExact(token,"D",out id) || !SameScreen() || hwnd!=IntPtr.Zero)return false;
        string marker="EdgeMusic-"+id.ToString("D");
        if(existing==null)return false;
        // Chrome's tab title can change before Windows receives the caption.
        // Wait only for a missing caption. Never retry an ambiguous match.
        IntPtr candidate=IntPtr.Zero;
        for(int attempt=0;attempt<25;attempt++){
            int hits=0;
            if(!EnumWindows(delegate(IntPtr h,IntPtr ignored){
                if(!Chrome(h))return true;
                var title=new StringBuilder(120);
                GetWindowText(h,title,title.Capacity);
                string value=title.ToString();
                if(value==marker || value.StartsWith(marker+" - ",StringComparison.Ordinal)){candidate=h;hits++;}
                return true;
            },IntPtr.Zero) || hits>1)return false;
            if(hits==1)break;
            Thread.Sleep(20);
        }
        if(candidate==IntPtr.Zero || existing.Contains(candidate) || !SameScreen())return false;
        return Attach(candidate);
    }
    static bool Attach(IntPtr candidate){
        existing=null;
        if(GetWindowThreadProcessId(candidate,out pid)==0)return false;
        using(var p=Process.GetProcessById(pid)){
            if(!KnownBinary(p.MainModule.FileName))return false;
            born=p.StartTime.ToFileTimeUtc();
        }
        prop="XeneonMusic-"+Guid.NewGuid().ToString("N");
        if(!SetProp(candidate,prop,new IntPtr(1)))return false;
        hwnd=candidate;
        if(!Owned())return false;
        // A second, independent process can release a promotion even when
        // this guard is terminated without running finally.
        var info=new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"watch"){
            UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true
        };
        peer=Process.Start(info);
        peer.StandardInput.WriteLine(hwnd.ToInt64()+" "+pid+" "+born+" "+prop);
        peer.StandardInput.Flush();
        return peer.StandardOutput.ReadLine()=="ok";
    }
    static int Watch(){
        string[] fields=Console.ReadLine().Split(' ');
        hwnd=new IntPtr(long.Parse(fields[0]));pid=int.Parse(fields[1]);born=long.Parse(fields[2]);prop=fields[3];
        if(!prop.StartsWith("XeneonMusic-",StringComparison.Ordinal) || !Owned())return 1;
        Console.WriteLine("ok");Console.Out.Flush();
        // EOF is delivered by the OS if the owner disappears. Periodic
        // pings also cover a hung guard that still owns its pipe.
        ReadPipe();ulong last=GetTickCount64();
        for(;;){
            string msg;
            while(input.TryDequeue(out msg)){
                if(msg!="pulse"){Release(true);return 0;}
                last=GetTickCount64();
            }
            if(GetTickCount64()-last>2600){Release(true);return 0;}
            Thread.Sleep(60);
        }
    }
    static void ReadPipe(){
        new Thread(delegate(){
            try { string line;while((line=Console.ReadLine())!=null)input.Enqueue(line); }
            finally{input.Enqueue("quit");}
        }){IsBackground=true}.Start();
    }
    // Cancel only Chrome's own beforeunload dialog on the bound, hidden
    // player. No keyboard emulation, generic dialog handling or page clicks.
    [DllImport("user32")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h,int mode);
    static bool Covered(Rect box){
        IntPtr cover=IntPtr.Zero;
        foreach(int x in new[]{box.L+2,(box.L+box.R)/2,box.R-3})
        foreach(int y in new[]{box.T+2,(box.T+box.B)/2,box.B-3}){
            IntPtr h=GetAncestor(WindowFromPoint(new System.Drawing.Point(x,y)),2);
            if(h==IntPtr.Zero || h==hwnd || (cover!=IntPtr.Zero && h!=cover))return false;
            cover=h;
        }
        int process;
        if(GetWindowThreadProcessId(cover,out process)==0 || (GetWindowLong(cover,-20)&8)==0)return false;
        using(var app=Process.GetProcessById(process))
            return String.Equals(app.MainModule.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Corsair\Corsair iCUE5 Software\iCUE.exe"),StringComparison.OrdinalIgnoreCase);
    }
    static bool HiddenDialog(IntPtr dialog){
        int owner;Rect wr,dr;
        if(!Owned() || active || Tagged() || HasFocus() || !SameScreen() || GetWindow(dialog,4)!=hwnd ||
           GetWindowThreadProcessId(dialog,out owner)==0 || owner!=pid)return false;
        if(IsIconic(hwnd) && (!IsWindowVisible(dialog)||IsIconic(dialog)))return true;
        return GetWindowRect(hwnd,out wr) && GetWindowRect(dialog,out dr) && Covered(wr) && Covered(dr);
    }
    static string CancelConfirmation(){
        try{
            if(!Owned() || active || Tagged() || HasFocus())return "unsafe";
            var dialogs=new List<IntPtr>();
            EnumWindows(delegate(IntPtr w,IntPtr ignored){
                if(GetWindow(w,4)==hwnd){
                    var cls=new StringBuilder(80);
                    if(GetClassName(w,cls,cls.Capacity)>0 && cls.ToString()=="Chrome_WidgetWin_1")dialogs.Add(w);
                }
                return true;
            },IntPtr.Zero);
            if(dialogs.Count==0)return "absent";
            if(dialogs.Count!=1 || !HiddenDialog(dialogs[0]))return "unsafe";
            IntPtr dialog=dialogs[0];
            var frame=AutomationElement.FromHandle(dialog);
            if(frame.Current.ProcessId!=pid || frame.Current.NativeWindowHandle!=dialog.ToInt32())return "unsafe";
            string title=frame.Current.Name;
            bool korean=title=="사이트에서 나가시겠습니까?" || title=="사이트를 새로고침하시겠습니까?" || title=="앱을 종료하시겠습니까?";
            if(!korean && title!="Leave site?" && title!="Reload site?")return "unsafe";
            string accept=korean?(title.Contains("새로고침")?"새로고침":"나가기"):(title.StartsWith("Leave")?"Leave":"Reload");
            string cancel=korean?"취소":"Cancel";
            string body=korean?"변경사항이 저장되지 않을 수 있습니다.":"Changes you made may not be saved.";
            int labels=0,buttons=0,others=0,roots=0;
            AutomationElement target=null;
            foreach(AutomationElement item in frame.FindAll(TreeScope.Descendants,Condition.TrueCondition)){
                var c=item.Current;
                if(c.ProcessId!=pid || c.ControlType==ControlType.Document || c.ControlType==ControlType.Edit)return "unsafe";
                if(c.ClassName=="RootView" && c.Name==title && c.ControlType==ControlType.Window)roots++;
                if(c.ControlType==ControlType.Text && c.ClassName=="Label" && c.Name==body)labels++;
                if(c.ControlType!=ControlType.Button)continue;
                buttons++;
                if(c.ClassName!="MdTextButton" || !c.IsEnabled)return "unsafe";
                if(c.Name==accept)others++;
                if(c.Name==cancel)target=item;
            }
            if(roots!=1 || labels!=1 || others!=1 || buttons!=2 || target==null)return "unsafe";
            object obj;
            if(!HiddenDialog(dialog) || target.Current.Name!=cancel || frame.Current.Name!=title)return "unsafe";
#if TEST
            if(simulateNoInvoke)return "inspect";
#endif
            if(!target.TryGetCurrentPattern(InvokePattern.Pattern,out obj))return "inspect";
            if(!HiddenDialog(dialog) || target.Current.Name!=cancel || frame.Current.Name!=title)return "unsafe";
            try{((InvokePattern)obj).Invoke();}
            catch{return HiddenDialog(dialog)?"inspect":"unsafe";}
            for(int n=0;n<20;n++){
                if(GetWindow(dialog,4)!=hwnd)return "cancelled";
                Thread.Sleep(30);
            }
            return HiddenDialog(dialog)?"inspect":"unsafe";
        }catch{return "unsafe";}
    }
    static string Command(string cmd) {
#if TEST
        if(cmd=="no-invoke"){simulateNoInvoke=true;return "ok";}
        if(cmd=="unplug"){unplug=true;return "ok";}
        if(cmd=="crash")Environment.Exit(9);
        if(cmd=="present")return Tagged() && (GetWindowLong(hwnd,-20)&8)!=0 && !IsIconic(hwnd)?"ok":"bounds";
        if(cmd=="escape"){escapeTest=true;return "ok";}
        if(cmd=="status")return Owned() && (GetWindowLong(hwnd,-20)&8)==0 && IsIconic(hwnd)?"ok":"bounds";
#endif
        if(cmd=="probe")return Probe()?"ok":"monitor";
        if(cmd.StartsWith("measure ",StringComparison.Ordinal)){
            IntPtr h;
            return Measure(cmd.Substring(8),false,out h)?"ok":"identify";
        }
        if(cmd.StartsWith("recover ",StringComparison.Ordinal))return Recover(cmd.Substring(8))?"ok":"identify";
        if(cmd.StartsWith("bind ",StringComparison.Ordinal))return Bind(cmd.Substring(5))?"ok":"identify";
        if(!Owned() || peer==null || peer.HasExited)return "identify";
        if(cmd=="hide" || cmd=="detach"){Release(cmd=="hide");return "ok";}
        if(!SameScreen()){Release(true);return "monitor";}
        if(cmd=="cancel-confirm")return CancelConfirmation();
        if(cmd=="prepare"){
            if(!SetProp(hwnd,prop+"-shown",new IntPtr(1)))return "identify";
            active=true;deadline=GetTickCount64()+4200;
            if(IsIconic(hwnd))ShowWindowAsync(hwnd,4);
            for(int i=0;i<40 && IsIconic(hwnd);i++)Thread.Sleep(10);
            if(!Owned() || !SameScreen() || IsIconic(hwnd))return "monitor";
            Rect now;
            if(!GetWindowRect(hwnd,out now))return "bounds";
            if(!matches(now,area) && !SetWindowPos(hwnd,IntPtr.Zero,area.L+120,area.T+80,980,480,noActivate|4))return "bounds";
            return "ok";
        }
        if(!active || !Tagged())return "closed";
        Rect r;
        if(cmd=="check"){
            if(!GetWindowRect(hwnd,out r) || r.L<area.L-8 || r.T<area.T-8 || r.R>area.R+8 || r.B>area.B+8)return "bounds";
            return "ok";
        }
        if(cmd=="show" || cmd=="beat"){
            if(!GetWindowRect(hwnd,out r) || !matches(r,area) || IsIconic(hwnd) || !IsWindowVisible(hwnd))return "bounds";
            if(cmd=="show" && !SetWindowPos(hwnd,Top,area.L,area.T,area.R-area.L,area.B-area.T,noActivate))return "bounds";
            if((GetWindowLong(hwnd,-20)&8)==0)return "bounds";
            deadline=GetTickCount64()+1800;
            return "ok";
        }
        return "closed";
    }
    static int Main(string[] args){
        if(SetThreadDpiAwarenessContext(new IntPtr(-4))==IntPtr.Zero)return 1;
        try{
#if TEST
            if(args.Length==1 && args[0]=="screens")return Screens();
#endif
            if(args.Length==1 && args[0]=="watch")return Watch();
            if(args.Length!=0)return 1;
            if(!Locate(out area)){Console.WriteLine("monitor");return 2;}
            Console.WriteLine("ok");Console.Out.Flush();
            ReadPipe();
            ulong check=0,ping=0;
            for(;;){
                ulong now=GetTickCount64();
                if(peer!=null && now>=ping){peer.StandardInput.WriteLine("pulse");peer.StandardInput.Flush();ping=now+350;}
                if(active){
                    bool escape=HasFocus() && (GetAsyncKeyState(27)&0x8000)!=0;
#if TEST
                    escape=escape || escapeTest;
#endif
                    if(escape || now>=deadline || (now>=check && (!SameScreen() || !Owned()))){
                        Release(true);
                        Console.WriteLine("!closed");Console.Out.Flush();
                    }
                    if(now>=check)check=now+200;
                }
                string cmd;
                if(input.TryDequeue(out cmd)){
                    if(cmd=="quit")return 0;
#if TEST
                    if(cmd=="focus"){
                        Console.WriteLine(Tagged() && HasFocus()?"ok":"unfocused");
                        Console.Out.Flush();
                        continue;
                    }
#endif
                    string result=Command(cmd);
                    if(result!="ok" && cmd!="check" && cmd!="cancel-confirm")Release(true);
                    Console.WriteLine(result);Console.Out.Flush();
                }else Thread.Sleep(active?12:28);
            }
        }catch{return 3;}
        finally{if(args.Length==0)Drop();}
    }
}
}
