using System.IO;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private sealed class Speaker:IGeuttunDeckAudioEndpoint
    {
        public int? Level()=>42;
        public bool GetMute()=>true;
        public void SetMute(bool mute)=>throw new Exception();
        public void Dispose(){}
    }
    private static void TimeKeys()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var store=new GeuttunDeckStore(root.FullName,"clock-user",GeuttunDeckKind.XL);
            var page=store.Read().ActivePageId;
            var timer=new GeuttunDeckKey("집중","timer","25","#2D6755","clock");
            var watch=timer with {Title="측정",Action="stopwatch",Target=""};
            store.SetKey(page,10,timer);
            var state=store.SetKey(page,11,watch);
            Pass(state.Version==11 && GeuttunDeckStore.ValidAction("timer","720") &&
                new[]{"","0","721","1.5","-1"}.All(s=>!GeuttunDeckStore.ValidAction("timer",s)),
                "clock key v11 and minute range");
            var clocks=store.TimeKeys;
            clocks.Toggle("test",page,10,timer,100);
            clocks.Toggle("test",page,11,watch,105);
            clocks=new(store.FilePath);
            Pass(clocks.Read("test",page,10,timer,130).Text.StartsWith("24:30") &&
                clocks.Read("test",page,10,timer,2000).Text.Contains("완료") &&
                clocks.Read("test",page,11,watch,130).Text.StartsWith("00:25"),"deadline and stopwatch across reopen");
            clocks.Toggle("test",page,11,watch,132);
            Pass(clocks.Read("test",page,11,watch,240).Text.StartsWith("00:27") &&
                clocks.Read("other",page,11,watch,240).Text.StartsWith("00:00"),"stopped time and profile isolation");
            string path=Path.Combine(root.FullName,"fixture.geuttun-xl.json");
            GeuttunDeckTransfer.Write(path,store,()=>true);
            var profile=GeuttunDeckTransfer.Read(path);
            var added=store.AddImportedProfile("타이머",profile.Pages,profile.ActivePageId,profile.Grid);
            var keys=added.Pages.Single(p=>p.Id==added.ActivePageId).Keys;
            Pass(keys[10]==timer && keys[11]==watch && store.Run(added.ActivePageId,10,()=>true,_=>throw new Exception()).Contains("시작"),
                "clock export/import and registered action");
            File.WriteAllText(path,File.ReadAllText(path).Replace("\"Version\":8","\"Version\":7"));
            try { GeuttunDeckTransfer.Read(path); throw new Exception(); } catch(InvalidDataException){}
            Pass(new GeuttunDeckAudio(_=>new Speaker()).Volume().GetAwaiter().GetResult()?.Spoken=="음소거 42%" &&
                new GeuttunDeckAudio(_=>null).Volume().GetAwaiter().GetResult()==null,"old export rejected, real read contract and unavailable audio");
        }
        finally {root.Delete(true);}
    }
}
