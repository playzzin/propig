using System.Windows.Automation;
using System.Runtime.InteropServices;

namespace XeneonDashboard;

// Touch shortcuts for three explicit, manually started routines. Never search the desktop,
// navigate by coordinates, open the editor, or transfer a browser session into the app.
sealed class VacuumControls(Action changed)
{
    static readonly Dictionary<string,string> Names=new(){
        ["iot:x1-start"]="X1 · 청소 시작",["iot:x1-pause"]="X1 · 일시정지",["iot:x1-dock"]="X1 · 충전 복귀"
    };
    sealed record Panel(nint Handle,string Address,Func<bool> Owned,CancellationTokenSource Lifetime);
    Panel? panel;
    bool ready,busy;
    string state="idle";
    string? action;
    long lastPress;
    public bool CanPress=>panel!=null&&ready&&!busy;
    public bool Failed=>panel!=null&&!ready&&state!="loading";
    public object? Status=>panel==null?null:new {ready,busy,state,action};

    public void Detach(){
        var old=panel;
        panel=null;
        old?.Lifetime.Cancel();
        old?.Lifetime.Dispose();
        ready=busy=false;action=null;state="idle";
    }
    public async void Attach(nint handle,string address,Func<bool> owned){
        if(panel?.Handle==handle)return;
        Detach();
        var current=panel=new Panel(handle,address,owned,new());
        var cancel=current.Lifetime.Token;
        state="loading";
        // Read-only readiness checks are bounded. They can never submit a command.
        for(int n=0;n<12;n++){
            try{
                await Task.Delay(n==0?2100:640,cancel);
                var result=await Task.Run(()=>Inspect(current,null,cancel),cancel).WaitAsync(TimeSpan.FromSeconds(3),cancel);
                if(panel!=current)return;
                if(result=="ready"){state=result;ready=true;break;}
                if(n==11)state=result;
            }catch(OperationCanceledException){return;}
            catch(TimeoutException){state="timeout";break;}
        }
        if(panel==current)changed();
    }
    public async void Press(string command,CancellationToken cancel=default){
        if(panel is not {} current||!ready||busy||!Names.TryGetValue(command,out string? label))return;
        long now=Environment.TickCount64;
        if(action==command&&now-lastPress<1600){changed();return;}
        lastPress=now;action=command;state="sending";busy=true;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(current.Lifetime.Token,cancel);
        limit.CancelAfter(3000);
        var token=limit.Token;
        changed();
        string result;
        try{
            result=await Task.Run(()=>Inspect(current,label,token),token).WaitAsync(token);
        }catch(OperationCanceledException){result="unknown";}
        if(panel!=current)return;
        busy=false;
        state=result;
        ready=result is "sent" or "unknown" or "button";
        changed();
    }

    static bool Matches(AutomationElement doc,string address)=>
        doc.TryGetCurrentPattern(ValuePattern.Pattern,out var value)&&
        ((ValuePattern)value).Current.Value==address;
    static AutomationElementCollection Find(AutomationElement root,ControlType type)=>
        root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,type));
    static AutomationElement? PlayButton(AutomationElement title,out string reason){
        // Only walk up to the card. Never use list order to choose a device or action.
        reason="card";
        var row=title;
        for(int i=0;i<6;i++){
            row=TreeWalker.RawViewWalker.GetParent(row);
            if(row==null||row.Current.ControlType==ControlType.Document)return null;
            var buttons=Find(row,ControlType.Button);
            if(buttons.Count==0)continue;
            if(buttons.Count!=1){reason="multiple";return null;}
            if(buttons[0].Current.Name!="자동화 시작"){reason="play";return null;}
            var labels=Find(row,ControlType.Text).Cast<AutomationElement>().Select(t=>t.Current.Name).ToArray();
            if(labels.Count(n=>n.StartsWith("X1 · ",StringComparison.Ordinal))!=1){reason="ambiguous";return null;}
            var summary=string.Concat(string.Concat(labels).Where(char.IsLetterOrDigit));
            if(!summary.EndsWith("시작조건1개작업1개",StringComparison.Ordinal)){reason="summary";return null;}
            return buttons[0];
        }
        return null;
    }
    // UIA providers can block. Do all provider calls on a worker, never the WinForms thread.
    static string Inspect(Panel current,string? requested,CancellationToken token){
        bool submitted=false;
        try{
            if(token.IsCancellationRequested||!current.Owned())return "window";
            var frame=AutomationElement.FromHandle(current.Handle);
            var docs=Find(frame,ControlType.Document);
            if(docs.Count!=1)return "document";
            var doc=docs[0];
            if(!Matches(doc,current.Address))return "address";
            var titles=Find(doc,ControlType.Text).Cast<AutomationElement>().Where(t=>
                Names.ContainsValue(t.Current.Name)).ToLookup(t=>t.Current.Name);
            AutomationElement? selected=null;
            foreach(var label in Names.Values){
                if(titles[label].Count()!=1)return "names";
                var button=PlayButton(titles[label].Single(),out var reason);
                if(button==null)return reason;
                if(requested!=null&&requested!=label)continue;
                if(!button.Current.IsEnabled||button.Current.IsOffscreen||
                   !button.TryGetCurrentPattern(InvokePattern.Pattern,out _))return "button";
                if(label==requested)selected=button;
            }
            if(requested==null)return "ready";
            if(selected==null||!selected.TryGetCurrentPattern(InvokePattern.Pattern,out var pattern)||
               !Matches(doc,current.Address)||!current.Owned()||token.IsCancellationRequested)return "window";
            submitted=true;
            ((InvokePattern)pattern).Invoke();
            return "sent"; // UI request only. This says nothing about motion or charging.
        }catch(Exception e)when(e is COMException or InvalidOperationException or ElementNotAvailableException
            or ElementNotEnabledException or ArgumentException or NotSupportedException or TimeoutException){
            return submitted?"unknown":"unavailable";
        }
    }
}
