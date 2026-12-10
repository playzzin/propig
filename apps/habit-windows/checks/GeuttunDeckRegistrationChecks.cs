using System.IO;
using System.Text.Json;
using ProPig.Habits;

internal static class GeuttunDeckRegistrationChecks
{
    internal static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("propig-xl-register-");
        try
        {
            var root = temp.FullName; var events = new List<string>();
            var store = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL)
            {
                SendHotkey = (key, current) => { if (current()) events.Add(key.Name); return "✓ 테스트"; }
            };
            var s = store.AddPage("새 키"); string page = s.ActivePageId, profile = store.ActiveProfile(s);
            var target = Path.Combine(root, "my notes.txt"); File.WriteAllText(target, "fixture");
            var code = Path.Combine(root, "sample.ps1"); File.WriteAllText(code, "# fixture");
            var reveal = GeuttunDeckDropTargets.FromPath(code);
            var folderRequest = WindowsLaunchTarget.ResolveContainingFolder(code)?.StartInfo();
            Need(reveal.Action == "reveal" && reveal.Target == code && folderRequest != null && !folderRequest.UseShellExecute &&
                folderRequest.ArgumentList is [var directory] && directory == root && !GeuttunDeckLauncher.CanUseTarget("file", code),
                "Dropping a script registers only its containing folder, never the script or interpreter.");
            Need(GeuttunDeckDropTargets.FromText("control + shift + k").Target == "Ctrl+Shift+K" &&
                GeuttunDeckDropTargets.FromText("ctrl+c").Action == "hotkey", "Pasted chords accept typical spelling and whitespace.");
            var doc = GeuttunDeckDropTargets.FromPath(target);
            var site = GeuttunDeckDropTargets.FromText("https://example.test/notes");
            var hot = new GeuttunDeckKey("선택 복사", "hotkey", "Ctrl+C", "#154650", "grid");
            var batch = new GeuttunDeckSlotChange[]{new(0,null,doc),new(1,null,site),new(2,null,hot)};
            var copy = store.ApplySlotChanges(profile, page, batch);
            var keys = copy.Pages.Single(p => p.Id == page).Keys;
            Need(keys[0].Action == "file" && keys[1].Action == "web" && keys[2].Target == "Ctrl+C" && events.Count == 0,
                "Register three actions together without running any of them.");
            var reopened = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL);
            Need(reopened.Read().Pages.Single(p => p.Id == page).Keys.Count == 3, "Registration persists across a fresh reader.");
            store.RunAsync(page,2,() => true,_=>throw new Exception(),hot,new(),0).GetAwaiter().GetResult();
            Need(events.SequenceEqual(["Ctrl+C"]), "An explicit activation sends only the registered chord.");
            var before = File.ReadAllBytes(store.FilePath);
            Expect<InvalidOperationException>(() => store.ApplySlotChanges(profile,page,[new(0,doc,site),new(2,site,hot)]));
            Expect<ArgumentException>(() => store.ApplySlotChanges(profile,page,[new(3,null,site),new(3,null,doc)]));
            Expect<ArgumentException>(() => store.ApplySlotChanges(profile,page,[new(3,null,site),new(4,null,doc with {Target=Path.Combine(root,"missing.txt")})]));
            Need(before.AsSpan().SequenceEqual(File.ReadAllBytes(store.FilePath)), "An invalid, duplicate or stale batch writes no part of it.");
            var other = store.AddProfile("다른 작업");
            Expect<InvalidOperationException>(() => store.ApplySlotChanges(profile,page,[new(1,site,doc)]));
            store.SelectProfile(profile); store.SelectPage(page);
            store.ApplySlotChanges(profile,page,[new(0,doc,site)]); File.Delete(target);
            store.ApplySlotChanges(profile,page,[new(0,site,doc)],restoring:true);
            Need(store.Read().Pages.Single(p => p.Id == page).Keys[0] == doc, "Undo also restores a file key whose target was moved.");
            store.SetKey(page,2,hot with {Title="다른 편집"},hot);
            Expect<InvalidOperationException>(() => store.ApplySlotChanges(profile,page,batch.Select(c=>new GeuttunDeckSlotChange(c.Slot,c.Value,c.Expected)).ToArray(),restoring:true));
            Need(store.Read().Pages.Single(p => p.Id == page).Keys.Count == 3 && store.Profiles(other).Count == 2, "Undo never overwrites a subsequent edit.");
            using var legacy = JsonDocument.Parse("""{"Coalesce":true,"hotkeyRadioButtonIndex":0,"Hotkeys":[{"VKeyCode":67,"VKeyCodes":[67],"KeyCtrl":true}]}""");
            var chord = GeuttunDeckHotkey.Read(legacy.RootElement);
            Need(chord is { Name:"Ctrl+C", Target:GeuttunDeckHotkey.Destination.PreviousApp } && chord.InputKeys().SequenceEqual(new ushort[]{0xa2,0x43}), "Legacy single chords capture modifiers and one application key.");
            Need(GeuttunDeckHotkey.Named("Alt+F4")?.NeedsConfirmation == true && GeuttunDeckHotkey.Named("Win+L") is { Name: "PC 잠금 (Win+L)", NeedsConfirmation: true } &&
                GeuttunDeckHotkey.Named("A") is { With: GeuttunDeckHotkey.Modifiers.None } && GeuttunDeckHotkey.Named("Ctrl+Alt+Delete") == null &&
                GeuttunDeckHotkey.Named("Ctrl+C,Ctrl+V") == null && GeuttunDeckHotkey.Named("Ctrl+Ctrl+C") == null,
                "Record a single key and decline macros, reserved chords and duplicate modifiers.");
        }
        finally { temp.Delete(recursive:true); }
        Console.WriteLine("PASS XL registration, attributed targets, atomic updates, stale-guarded undo and single-chord capture.");
    }

    private static void Need(bool b, string message) { if (!b) throw new InvalidOperationException(message); }
    private static void Expect<T>(Action a) where T:Exception { try { a(); } catch(T) { return; } throw new InvalidOperationException(typeof(T).Name); }
}
