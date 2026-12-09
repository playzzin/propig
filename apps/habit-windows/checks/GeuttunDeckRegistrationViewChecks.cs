using System.IO;
using System.Reflection;
using Ole = System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckRegistrationViewChecks
{
    internal static void Run(bool child)
    {
        if (!child) { DesktopLayerChecks.RunOnFixtureDesktop("--xl-registration-view-child"); return; }
        Check(DesktopLayerChecks.OnFixtureDesktop(), "A private unswitched Windows desktop is required.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var dir = Directory.CreateTempSubdirectory("xl-registration-wpf-");
        var store = new GeuttunDeckStore(dir.FullName, null, GeuttunDeckKind.XL);
        var first = store.AddPage("등록 확인"); var page = first.ActivePageId;
        var old = new GeuttunDeckKey("기존 시계", "widget", "clock", "#244533", "clock");
        store.SetKey(page,1,old);
        var calls = 0; var clipboardReads=0; bool current = true;
        IDataObject clip = Data(DataFormats.UnicodeText, "https://example.test/paste");
        var clipboardWrites = 0;
        var view = new GeuttunDeckView(store, () => current, _ => calls++,
            new GeuttunDeckLauncher(start: _ => calls++), () => { clipboardReads++; return clip; }, data => { clipboardWrites++; clip = data; });
        var host = new Window { Width=670,Height=420,Content=view,ShowInTaskbar=false,Title="XL registration fixture" };
        host.Show();host.Activate();Pump();
        T Named<T>(string name) where T:FrameworkElement => (T)view.FindName(name);
        Button Slot(int n) => (Button)((UniformGrid)view.FindName("Keys")).Children[n];
        GeuttunDeckKey? Get(int n) => store.Read().Pages.Single(p=>p.Id==page).Keys.GetValueOrDefault(n);
        var prompt=Named<Border>("RegistrationPrompt"); var status=Named<TextBlock>("Feedback");
        var undo=Named<Button>("UndoRegistration");
        try
        {
            Check(((UniformGrid)view.FindName("Keys")).Children.Count == 32 && Slot(31).AllowDrop, "All 32 XL keys accept drops.");
            var probe=new MetadataOnly();
            var hover=Send(Slot(0),DragDrop.PreviewDragOverEvent,probe);
            Check(hover.Effects==DragDropEffects.Link && GeuttunDeckView.GetDropHint(Slot(0))=="add" && probe.Reads==0, "Hover negotiates only formats and highlights the entire key.");
            Send(Slot(0),DragDrop.PreviewDragLeaveEvent,probe);Check(GeuttunDeckView.GetDropHint(Slot(0))==null,"DragLeave clears highlight.");
            var moveOnly=Send(Slot(0),DragDrop.PreviewDragOverEvent,probe,DragDropEffects.Move);
            Check(moveOnly.Effects==DragDropEffects.None && probe.Reads==0, "External registration never asks Explorer to move a source.");
            var foreign=Data("ProPig.GeuttunDeck.Move","key");foreign.SetData(DataFormats.UnicodeText,"https://example.test/wrong");
            Check(Send(Slot(0),DragDrop.PreviewDragOverEvent,foreign).Effects==DragDropEffects.None,"Foreign internal-move markers do not register.");

            var path=Path.Combine(dir.FullName,"보고서.txt"); File.WriteAllText(path,"fixture");
            var folder=Directory.CreateDirectory(Path.Combine(dir.FullName,"자료 모음")).FullName;
            var drop=Data(DataFormats.FileDrop,new[]{path,folder});drop.SetData(DataFormats.UnicodeText,"https://example.test/not-duplicated");
            Send(Slot(0),DragDrop.PreviewDropEvent,drop);
            Until(()=>Get(0)!=null && undo.IsVisible,"batch registration");
            Check(Get(0)?.Action=="file" && Get(0)?.Target==path && Get(1)==old && Get(2)?.Action=="folder" && Get(3)==null && calls==0,
                "Batch uses empty slots from the drop point, retains occupied keys, ignores duplicate formats, and launches nothing.");
            Press(undo);Check(Get(0)==null && Get(1)==old && Get(2)==null && !undo.IsVisible,"One undo reverses the complete drop.");

            var web=Data("UniformResourceLocatorW",new MemoryStream(Encoding.Unicode.GetBytes("https://example.test/first\0")));
            web.SetData(DataFormats.UnicodeText,"https://different.test/");
            Send(Slot(1),DragDrop.PreviewDropEvent,web);Until(()=>prompt.IsVisible,"replacement confirmation");
            Check(Get(1)==old && Named<TextBlock>("ReplacementText").Text.Contains(old.Title) && Named<TextBlock>("ReplacementText").Text.Contains("example.test"),
                "Existing and proposed names are visible before saving.");
            Press(Named<Button>("KeepKey"));Check(Get(1)==old && !prompt.IsVisible,"Cancel preserves the original key.");
            Send(Slot(1),DragDrop.PreviewDropEvent,web);Until(()=>prompt.IsVisible,"second confirmation");Press(Named<Button>("ReplaceKey"));
            Check(Get(1)?.Target=="https://example.test/first"&&undo.IsVisible,"Explicit replacement uses exact Unicode shell URL.");
            Press(undo);Check(Get(1)==old,"Single replacement undo restores old binding.");

            var list=Data("text/uri-list", new MemoryStream(Encoding.UTF8.GetBytes("# browser\r\nhttps://example.test/a\r\nhttps://example.test/b\r\n")));
            Send(Slot(31),DragDrop.PreviewDropEvent,list);Until(()=>status.Text.Contains("빈 자리가"),"capacity feedback");
            Check(Get(31)==null&&!undo.IsVisible,"Not enough remaining slots leaves the entire batch unchanged.");
            Press(Named<Button>("Edit"));Check(Named<Button>("Edit").Content as string=="편집 완료","edit mode enabled");
            Send(Slot(4),DragDrop.PreviewDropEvent,list);Until(()=>Get(5)!=null,"edit-mode drop");
            Check(Get(4)?.Target=="https://example.test/a" && Get(5)?.Target=="https://example.test/b","URI list order is preserved in edit mode.");
            var edited = new GeuttunDeckKey("나중에 바꾼 키","widget","clock","#244533","clock");
            store.SetKey(page,5,edited);
            Press(undo);Check(Get(4)?.Target=="https://example.test/a"&&Get(5)==edited,"Stale undo cannot partially roll back another edit.");
            Press(Named<Button>("Edit"));

            var edit=Named<Button>("Edit"); edit.Focus();Pump();
            Check(!ApplicationCommands.Paste.CanExecute(null,edit)&&clipboardReads==0,"Toolbar/editor focus does not consume or read the clipboard.");
            Check(Slot(7).Focus(),"native keyboard focus");Pump();
            Check(ApplicationCommands.Paste.InputGestures.OfType<KeyGesture>().Any(g=>g.Key==Key.V&&g.Modifiers==ModifierKeys.Control)&&
                ApplicationCommands.Paste.CanExecute(null,Slot(7)), "Ctrl+V is routed to the focused slot.");
            ApplicationCommands.Paste.Execute(null,Slot(7));Until(()=>Get(7)!=null,"focused paste command");
            Check(clipboardReads==1 && Get(7)?.Target=="https://example.test/paste","A single clipboard read registers on the focused key.");
            ApplicationCommands.Undo.Execute(null,Slot(7));Check(Get(7)==null,"Focused Ctrl+Z uses the same undo transaction.");

            void Copy(int slot)
            {
                Check(Slot(slot).Focus(), "Focus the source key."); Pump();
                Check(ApplicationCommands.Copy.CanExecute(null, Slot(slot)), "Copy enabled on an assigned focused key.");
                ApplicationCommands.Copy.Execute(null, Slot(slot)); Pump();
            }
            void Paste(int slot)
            {
                Check(Slot(slot).Focus(), "Focus the destination key."); Pump();
                ApplicationCommands.Paste.Execute(null, Slot(slot)); Pump();
            }
            var referenceProfile = store.ActiveProfile(store.Read());
            var sourceKey = new GeuttunDeckKey("테스트 자료", "file", path, "#334455", "note", GeuttunDeckDropTargets.FromPath(path).Image);
            store.SetKey(page, 11, sourceKey);
            var copyPage = store.AddPage("복사 대상").ActivePageId;
            store.SelectPage(page); view.ReloadProfiles(); Pump();
            Copy(11);
            MemoryStream? token = null;
            Check(clipboardWrites == 1 && clip.GetFormats(false) is ["ProPig.XL.KeyReference.v1"] &&
                clip.TryGetData<MemoryStream>("ProPig.XL.KeyReference.v1",false,out token) && token?.Length == 16,
                "An opaque reference, never a path, URL, image or title, leaves the view.");
            // Re-wrap the provider as OLE IDataObject, as a Windows clipboard reader sees it.
            // This exercises HGLOBAL transfer without replacing anything on the user's clipboard.
            clip = new DataObject(new OleProvider((Ole.IDataObject)clip));
            Check(clip.GetDataPresent("ProPig.XL.KeyReference.v1",false) &&
                clip.TryGetData<MemoryStream>("ProPig.XL.KeyReference.v1",false,out var wire) && wire != null &&
                wire.ToArray().AsSpan().SequenceEqual(token!.ToArray()), "Opaque references survive OLE transport.");
            File.Delete(path);
            store.SelectPage(copyPage); view.ReloadProfiles(); Pump();
            GeuttunDeckKey? Copied(int index) => store.Read().Pages.Single(p=>p.Id==copyPage).Keys.GetValueOrDefault(index);
            Paste(2); Check(Copied(2) == sourceKey && calls == 0 && undo.IsVisible,"Copy target and appearance across pages even while its file is absent.");
            Press(undo); Check(Copied(2) == null, "Undo removes only the pasted key.");
            store.SetKey(copyPage, 2, old); view.ReloadProfiles(); Pump(); Paste(2);
            Check(prompt.IsVisible && Copied(2)==old, "Key paste asks before replacing.");
            Press(Named<Button>("KeepKey")); Check(Copied(2)==old, "Cancel preserves the existing action.");
            Paste(2); Press(Named<Button>("ReplaceKey")); Check(Copied(2)==sourceKey, "Explicit replacement restores the full key.");
            Press(undo); Check(Copied(2)==old,"Undo restores the previous binding.");
            store.AddProfile("별개 프로필"); view.ReloadProfiles(); Pump();
            Paste(2); Check(status.Text.StartsWith('!') && !prompt.IsVisible, "References never cross profiles.");
            store.SelectProfile(referenceProfile); store.SelectPage(page); view.ReloadProfiles(); Pump();
            Paste(11); Check(status.Text.StartsWith('!') && !prompt.IsVisible,"Re-entering the previous profile does not revive a stale reference.");
            var alien = new DataObject(); alien.SetData("ProPig.XL.KeyReference.v1", new MemoryStream(new byte[16]), false);
            clip = alien; Paste(9); Check(Get(9)==null && status.Text.StartsWith('!'),"An unrecognised clipboard marker is harmless.");
            clip = Data(DataFormats.UnicodeText, "https://example.test/later"); Paste(9);
            Until(()=>Get(9)?.Target=="https://example.test/later","An external copy takes precedence normally after a deck copy.");
            Check(calls==0, "Copy and paste never run the target.");

            // A delayed OLE provider can re-enter message processing. The captured page/account may no longer own the result.
            var restorePage=store.AddPage("다른 페이지").ActivePageId;store.SelectPage(page);view.ReloadProfiles();Pump();
            var pending=view.RegisterFrom(8,()=>{store.SelectPage(restorePage);view.ReloadProfiles();return web;});
            Until(()=>pending.IsCompleted,"reentrant drop");Check(Get(8)==null,"A page change during data transfer aborts registration.");
            store.SelectPage(page);view.ReloadProfiles();
            Send(Slot(1),DragDrop.PreviewDropEvent,web);Until(()=>prompt.IsVisible,"session confirmation");
            current=false;Press(Named<Button>("ReplaceKey"));current=true;Check(Get(1)==old,"A changed session cannot confirm a stale replacement.");

            var localhost=GeuttunDeckDropData.Capture(Data("text/uri-list","file://localhost/C:/Documents/a%20b.txt"));
            Check(localhost is [{IsPath:true}] && localhost[0].Value==@"C:\Documents\a b.txt","Local file URIs decode without treating the host as a network share.");
            bool refused=false;
            try {GeuttunDeckDropData.Capture(Data("text/uri-list","file://some-host/share/a.txt"));}catch(ArgumentException){refused=true;}
            Check(refused&&calls==0,"Network file URIs are declined and registering has no launch side effects.");
            Console.WriteLine("PASS XL WPF drops, OLE copy/paste across pages, no payload disclosure, replacement/undo, focus and stale session/profile checks.");
        }
        catch { Console.WriteLine("WPF status: "+status.Text+" / fileKey="+Get(0)+" / prompt="+prompt.IsVisible);throw; }
        finally {host.Close();app.Shutdown();dir.Delete(true);}
    }

    private static DataObject Data(string format, object value) { var d=new DataObject();d.SetData(format,value,false);return d; }
    private static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));
    private static DragEventArgs Send(Button target,RoutedEvent type,IDataObject data,DragDropEffects allowed=DragDropEffects.Copy|DragDropEffects.Move|DragDropEffects.Link)
    {
        // WPF exposes these routed events but constructs DragEventArgs internally for OLE.
        var ctor=typeof(DragEventArgs).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,
            [typeof(IDataObject),typeof(DragDropKeyStates),typeof(DragDropEffects),typeof(DependencyObject),typeof(Point)],null)!;
        var args=(DragEventArgs)ctor.Invoke([data,DragDropKeyStates.None,allowed,target,new Point(4,4)]);
        args.RoutedEvent=type;target.RaiseEvent(args);return args;
    }
    private static void Until(Func<bool> yes,string what)
    {
        var stop=DateTime.UtcNow.AddSeconds(8);
        while(!yes()&&DateTime.UtcNow<stop){Pump();Thread.Sleep(10);}Check(yes(),what);
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);}
    private sealed class OleProvider(Ole.IDataObject inner) : Ole.IDataObject
    {
        public void GetData(ref Ole.FORMATETC format, out Ole.STGMEDIUM medium) => inner.GetData(ref format, out medium);
        public void GetDataHere(ref Ole.FORMATETC format, ref Ole.STGMEDIUM medium) => inner.GetDataHere(ref format, ref medium);
        public int QueryGetData(ref Ole.FORMATETC format) => inner.QueryGetData(ref format);
        public int GetCanonicalFormatEtc(ref Ole.FORMATETC input, out Ole.FORMATETC output) => inner.GetCanonicalFormatEtc(ref input, out output);
        public void SetData(ref Ole.FORMATETC format, ref Ole.STGMEDIUM medium, bool release) => throw new NotSupportedException();
        public Ole.IEnumFORMATETC EnumFormatEtc(Ole.DATADIR direction) => inner.EnumFormatEtc(direction);
        public int DAdvise(ref Ole.FORMATETC format, Ole.ADVF flags, Ole.IAdviseSink sink, out int connection) => inner.DAdvise(ref format,flags,sink,out connection);
        public void DUnadvise(int connection) => inner.DUnadvise(connection);
        public int EnumDAdvise(out Ole.IEnumSTATDATA? data) => inner.EnumDAdvise(out data);
    }

    private sealed class MetadataOnly : IDataObject
    {
        internal int Reads;
        public object GetData(string format,bool autoConvert){Reads++;throw new InvalidOperationException("Unexpected payload read.");}
        public object GetData(string format)=>GetData(format,false);
        public object GetData(Type format)=>GetData(format.Name,false);
        public bool GetDataPresent(string f,bool a)=>f==DataFormats.FileDrop;
        public bool GetDataPresent(string f)=>GetDataPresent(f,false);
        public bool GetDataPresent(Type type)=>false;
        public string[] GetFormats(bool autoConvert)=>[DataFormats.FileDrop];
        public string[] GetFormats()=>GetFormats(false);
        public void SetData(string f,object value,bool a)=>throw new NotSupportedException();
        public void SetData(string f,object value)=>throw new NotSupportedException();
        public void SetData(Type f,object value)=>throw new NotSupportedException();
        public void SetData(object value)=>throw new NotSupportedException();
    }
}
