using System.IO;
using System.Text.Json.Nodes;
using ProPig.Habits;

internal static class GeuttunDeckExperienceChecks
{
    internal static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("propig-xl-experience-");
        try
        {
            var sent = new List<string>();
            var windows = new List<string?>();
            int layouts = 0;
            var store = new GeuttunDeckStore(temp.FullName, "member", GeuttunDeckKind.XL)
            {
                SendHotkey = (key, active) => { if (active()) sent.Add(key.Name); return "✓ 검사"; },
                OpenWidgetOnMonitor = (_, selected, _) => { windows.Add(selected); return "✓ 검사"; },
                OpenSavedLayouts = () => layouts++
            };
            var root = store.Read(); string page = root.ActivePageId;
            var launcher = new GeuttunDeckLauncher();
            var key = new GeuttunDeckKey("시계", "widget", "clock", "#336699", "clock");
            string Click(int slot, GeuttunDeckKey item, bool active = true) =>
                store.RunAsync(page, slot, () => active, _ => throw new InvalidOperationException(), item, launcher, 0).GetAwaiter().GetResult();
            var brand = key with {Action = "web", Icon = "globe", Target = "https://www.youtube.com/watch?v=fixture"};
            Need(GeuttunDeckBrandFace.Brand(brand) == "youtube" && GeuttunDeckBrandFace.Brand(brand with {Icon = "star"}) == null &&
                GeuttunDeckBrandFace.Brand(brand with {Image = "custom"}) == null && GeuttunDeckBrandFace.Brand(brand with
                {Target = "https://youtube.com.example.invalid/watch"}) == null, "Use the bundled face only for the matching web host and default artwork.");
            const string monitor = "abcdef0012345678abcdef0012345678";
            store.SetMonitor(null);
            Need(!File.Exists(store.FilePath), "Merely opening the Auto choice must preserve legacy defaults.");
            store.SetKey(page, 5, key);
            store.SetMonitor(monitor);
            Need(Click(5, key).StartsWith('✓') && windows.SequenceEqual([monitor]), "Widget keys see only the selected XL display.");
            var other = new GeuttunDeckStore(temp.FullName, "member", GeuttunDeckKind.XL);
            other.SetMonitor(null);
            Need(Click(5, key).StartsWith('!') && windows.Count == 1, "Never run a stale display selection.");
            store.Read();
            var hotkey = key with { Action = "hotkey", Target = "Win+E" };
            store.SetKey(page, 6, hotkey);
            Need(Click(6, hotkey).StartsWith('✓') && sent.SequenceEqual(["Win+E"]), "Only one fixed local shortcut is dispatched.");
            Need(Click(6, hotkey, false).StartsWith('!') && sent.Count == 1, "Stale clicks never send input.");
            Need(GeuttunDeckHotkey.Names.Count == 26 && GeuttunDeckHotkey.Named("PC 잠금 (Win+L)")!.NeedsConfirmation, "The lock chord requires a local confirmation.");
            Reject<ArgumentException>(() => store.SetKey(page, 6, hotkey with {Target = "Send arbitrary text"}));
            var layout = key with { Action = "layouts", Target = "" };
            store.SetKey(page, 7, layout);
            Need(Click(7, layout).StartsWith('✓') && layouts == 1, "Layout access uses the existing local picker.");
            var target = store.AddPage("저장할 페이지").ActivePageId;
            store.SelectPage(page);
            var link = key with { Title = "앞면", Action = "page", Target = target };
            store.SetKey(page, 9, link);
            Need(Click(9, link).StartsWith('✓') && store.Read().ActivePageId == target, "Direct page navigation persists.");
            store.SetMonitor(monitor);
            var portable = Path.Combine(temp.FullName, "copy.geuttun-xl.json");
            GeuttunDeckTransfer.Write(portable, store, () => true);
            var previous = File.ReadAllBytes(portable);
            Reject<InvalidOperationException>(() => GeuttunDeckTransfer.Write(portable, store, () => false));
            Need(previous.AsSpan().SequenceEqual(File.ReadAllBytes(portable)), "Cancelled export preserves its destination.");
            var data = GeuttunDeckTransfer.Read(portable);
            store.InspectImport(data);
            var imported = store.AddImportedProfile(data.Name, data.Pages, data.ActivePageId);
            Need(imported.Pages.Single(p => p.Keys.ContainsKey(9)).Keys[9].Target == imported.ActivePageId &&
                imported.ActivePageId != target && imported.SelectedMonitorId == monitor,
                "Portable profiles remap links and leave the host's monitor preference alone.");
            Need(!File.ReadAllText(portable).Contains(monitor) && !File.ReadAllText(portable).Contains("member"),
                "Account and monitor identity are not part of a portable profile.");
            store.RemovePage(imported.ActivePageId);
            Need(store.Read().Pages.Single(p => p.Keys.ContainsKey(9)).Keys[9] is {Title:"앞면", Action:"none", Target:""},
                "Removing a linked page preserves the key face for reassignment.");
            var damaged = JsonNode.Parse(previous)!.AsObject();
            damaged["Version"] = 99;
            File.WriteAllText(portable, damaged.ToJsonString());
            Reject<InvalidDataException>(() => GeuttunDeckTransfer.Read(portable));
            var n4 = new GeuttunDeckStore(temp.FullName, "member", GeuttunDeckKind.N4);
            Reject<InvalidOperationException>(() => n4.SetMonitor(monitor));
            Reject<ArgumentException>(() => n4.SetKey(n4.Read().ActivePageId, 0, hotkey));
            Need(!File.Exists(n4.FilePath), "XL-specific operations never initialize N4.");
        }
        finally { temp.Delete(recursive: true); }
        Console.WriteLine("PASS XL portable files, guarded shortcuts, selected screens, navigation and internal widget actions.");
    }

    private static void Need(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); }
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
