static class Program{
[STAThread]static int Main(string[] args){
 string dir=Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\'))!.FullName;
 if(args is ["--verify"])return Check.Verify(dir);
 if(args.Length!=0)return 4;
 using var activation=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Geuttun.Voice.Wake",out bool first);
 if(!first){activation.Set();return 0;}
 ApplicationConfiguration.Initialize();
 Application.Run(new VoicePanel(dir,activation));
 return 0;
}
}
