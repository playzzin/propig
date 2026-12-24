using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static readonly string[] DockLayouts = ["vertical", "horizontal", "square", "honeycomb", "radial"];

    private static void CheckProfiles(string root)
    {
        CheckBackupProfiles(root);
        var damaged = new QuickLauncherStore(root, "layout-damaged-backup");
        SeedDock(damaged, 2);
        var previous = File.ReadAllBytes(damaged.FilePath);
        var damagedCopy = Path.Combine(Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(damaged.FilePath)).FullName,
            "groups.json.v1.bak");
        const string bad = "{\"Version\":1}";
        File.WriteAllText(damagedCopy, bad);
        try { damaged.AddProfile(damaged.Read().Revision, "업그레이드"); }
        catch (IOException) { }
        Check(File.ReadAllBytes(damaged.FilePath).SequenceEqual(previous) && File.ReadAllText(damagedCopy) == bad,
            "A version-only backup cannot authorize a launcher upgrade.");
        var store = new QuickLauncherStore(root, "layout-profiles");
        var guest = new QuickLauncherStore(root, null);
        var old = SeedDock(store, 7);
        var bytes = File.ReadAllBytes(store.FilePath);
        var first = store.Read();
        string original = first.ActiveProfileId;
        Check(original == "default" && first.ProfileMascot == null && first.Profiles.Single(p => p.Id == original).Name == "기본" &&
            first.Layout == "vertical" && first.ButtonCount == 4 && first.Version == 1 &&
            first.Groups.Select(x => x.Id).SequenceEqual(old.Select(x => x.Id)) &&
            QuickLauncherStore.SlotOf(first, old[6].Id) == 6, "A v1 list opens as four visible buttons in the default profile.");
        Check(store.SelectProfile(first.Revision, original).Revision == first.Revision &&
            store.SetLayout(first.Revision, "vertical").Revision == first.Revision &&
            store.SetButtonCount(first.Revision, 4).Revision == first.Revision && File.ReadAllBytes(store.FilePath).SequenceEqual(bytes),
            "Reading or re-selecting initial v1 settings never rewrites a user's file.");
        var created = store.AddProfile(first.Revision, "Work");
        string work = created.ActiveProfileId;
        Check(File.ReadAllBytes(Path.Combine(GeuttunDeckSnapshots.FolderFor(store.FilePath), "groups.json.v1.bak")).SequenceEqual(bytes),
            "First launcher promotion backs up the exact old file.");
        Check(work != original && created.Version == 2 && created.Revision == first.Revision + 1 &&
            created.Groups.Count == 0 && created.ProfileMascot == "geuttun-basic" && created.Layout == "vertical" &&
            created.ButtonCount == 4 && created.Profiles.Count == 2,
            "A new, active profile starts empty, while the first deliberate edit upgrades the file once.");
        var versioned = File.ReadAllBytes(store.FilePath);
        Reject(() => store.AddProfile(first.Revision, "Stale"));
        Reject(() => store.AddProfile(created.Revision, "Work"));
        Reject(() => store.RenameProfile(created.Revision, work, "기본"));
        Reject(() => store.SetButtonCount(created.Revision, 0));
        Reject(() => store.SetButtonCount(created.Revision, 13));
        Reject(() => store.SetLayout(created.Revision, "unknown"));
        Reject(() => store.SelectProfile(created.Revision, "missing-id"));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(versioned), "Invalid counts, duplicates and stale profile edits preserve the saved file.");
        var waving = store.SetProfileMascot(created.Revision, "geuttun-wave");
        var faceBytes = File.ReadAllBytes(store.FilePath);
        Reject(() => store.SetProfileMascot(created.Revision, "geuttun-rest"));
        Check(store.SetProfileMascot(waving.Revision, "geuttun-wave").Revision == waving.Revision &&
            File.ReadAllBytes(store.FilePath).SequenceEqual(faceBytes), "An old or unchanged character choice never rewrites the profile.");
        var laid = store.SetLayout(waving.Revision, "radial");
        var sized = store.SetButtonCount(laid.Revision, 12);
        var remote = store.AddAt(sized.Revision, 23, "Far", [Web(FirstUrl)]);
        var far = remote.Groups.Single();
        Check(QuickLauncherStore.SlotOf(remote, far.Id) == 23 && QuickLauncherStore.SlotOf(remote, "missing") == -1,
            "A later page can contain a single item without compacting preceding empty slots.");
        var near = store.AddAt(remote.Revision, 1, "Near", [Web(SecondUrl)]);
        var local = near.Groups.Single(g => g.Id != far.Id);
        var saved = File.ReadAllBytes(store.FilePath);
        Reject(() => store.MoveTo(near.Revision, far.Id, 1));
        Reject(() => store.AddAt(near.Revision, 1, null, [Web(DockUrl(77))]));
        Reject(() => store.MoveTo(near.Revision, local.Id, 24));
        Reject(() => store.MoveTo(remote.Revision, far.Id, 14));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(saved), "Occupied, out-of-range and stale slot operations are atomic.");
        var moved = store.MoveTo(near.Revision, far.Id, 15);
        Check(QuickLauncherStore.SlotOf(moved, far.Id) == 15 && QuickLauncherStore.SlotOf(moved, local.Id) == 1 &&
            moved.Groups.Select(g => g.Id).SequenceEqual([local.Id,far.Id]), "Moving to a later empty slot preserves all existing gaps and their order.");
        var titled = store.RenameProfile(moved.Revision, work, "Focus");
        var restored = new QuickLauncherStore(root, "layout-profiles").Read();
        Check(restored.ActiveProfileId == work && restored.Profiles.Single(p => p.Id == work).Name == "Focus" &&
            restored.Layout == "radial" && restored.ProfileMascot == "geuttun-wave" && restored.ButtonCount == 12 &&
            QuickLauncherStore.SlotOf(restored, far.Id) == 15,
            "The active profile, shape, count and exact slot survive a restart.");
        var home = store.SelectProfile(titled.Revision, original);
        Check(home.Layout == "vertical" && home.ProfileMascot == null && home.ButtonCount == 4 &&
            home.Groups.Select(g => g.Id).SequenceEqual(old.Select(g => g.Id)),
            "The original seven groups and their default shape were never replaced by the second profile.");
        var requests = new ConcurrentQueue<ProcessStartInfo>();
        var stale = Complete(QuickLauncherRunner.RunAsync(store, restored, far.Id, null, () => true, requests.Enqueue,
            _ => throw new InvalidOperationException("Unexpected activation.")));
        Check(stale.Canceled && requests.IsEmpty, "A runner from the old profile cannot dispatch after switching.");
        var third = store.AddProfile(home.Revision, "Projects");
        string projects = third.ActiveProfileId;
        var middle = store.SelectProfile(third.Revision, work);
        var deleted = store.RemoveProfile(middle.Revision, work);
        Check(deleted.ActiveProfileId == projects && deleted.Profiles.All(p => p.Id != work), "Removing the active middle profile selects the next one.");
        var final = store.RemoveProfile(deleted.Revision, projects);
        Check(final.ActiveProfileId == original && final.Groups.Count == 7 && guest.Read().Groups.Count == 0,
            "Removing the final extra profile returns to the original, without sharing any groups with the guest.");
        var last = File.ReadAllBytes(store.FilePath);
        Reject(() => store.RemoveProfile(final.Revision, original));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(last), "The last profile cannot be removed.");
        var linked = store.LinkProfileApp(final.Revision, original, "Code.EXE", true);
        var clone = store.CopyProfile(linked.Revision, original, "원본 복제", "geuttun-wave");
        var cloneId = clone.ActiveProfileId;
        Check(cloneId != original && clone.ProfileMascot == "geuttun-wave" && clone.Groups.Count == final.Groups.Count &&
            clone.Groups.Zip(final.Groups).All(pair => pair.First.Id != pair.Second.Id && pair.First.Slot == pair.Second.Slot &&
                pair.First.Items.SequenceEqual(pair.Second.Items)) && clone.ProfileFor("code.exe") == original &&
            clone.Profiles.Last().Apps.Count == 0, "Clones keep sparse slots and effective art but never steal app links or identities.");
        Reject(() => store.LinkProfileApp(clone.Revision, cloneId, "code.exe", true));
        Reject(() => store.MoveProfile(linked.Revision, original, 1));
        var ordered = store.MoveProfile(clone.Revision, cloneId, -1);
        Check(store.Read().Profiles.First().Id == cloneId && ordered.ActiveProfileId == cloneId, "Profile order persists independently of selection.");
        var automatic = store.SelectProfile(ordered.Revision, original, automatic: true);
        Check(automatic.ProfileFor("other.exe") == cloneId && automatic.Groups[0].Id == final.Groups[0].Id,
            "An unlinked foreground app returns to the last manually chosen layout.");
        var manual = store.SelectProfile(automatic.Revision, cloneId);
        var paused = store.PauseAppSwitch(manual.Revision, true);
        Check(paused.ProfileFor("code.exe") == null && paused.ManualProfileId == null, "Pausing keeps the manual choice.");
        var path = Path.Combine(root, "fixture" + QuickLauncherStore.ProfileExtension);
        store.ExportProfile(path, paused.Revision, "geuttun-wave", () => true);
        var portable = QuickLauncherStore.InspectProfile(path);
        Reject(() => store.ImportProfile(paused.Revision, portable with { Layout = "invalid" }));
        Reject(() => store.ImportProfile(paused.Revision, portable with { Version = 2 }));
        var imported = store.ImportProfile(paused.Revision, portable);
        Check(imported.ActiveProfileId != cloneId && imported.Profiles.Last().Name != portable.Name &&
              imported.Groups.Count == paused.Groups.Count && imported.Profiles.Last().Apps.Count == 0 &&
              imported.Groups.Zip(paused.Groups).All(pair=>pair.First.Id!=pair.Second.Id && pair.First.Slot==pair.Second.Slot &&
                  pair.First.Items.SequenceEqual(pair.Second.Items)), "Backup restore creates an independent profile without foreground hooks.");
        var growing = imported;
        for (int i = growing.Profiles.Count; i < 12; i++) growing = store.AddProfile(growing.Revision, "Fixture " + i);
        var cap = File.ReadAllBytes(store.FilePath);
        Reject(() => store.AddProfile(growing.Revision, "Overflow"));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(cap), "The profile cap leaves all twelve profiles intact.");
    }

    private static void CheckBackupProfiles(string root)
    {
        var clock = new GeuttunDeckHistoryChecks.TestClock();
        var retention = new QuickLauncherStore(root, "retention-launcher", clock);
        SeedDock(retention, 2);
        var initial = retention.Read();
        SnapshotRetentionChecks.CheckExisting17(retention.FilePath, initial.Version, number =>
        {
            clock.Advance(TimeSpan.FromMinutes(3));
            retention.SetButtonCount(retention.Read().Revision, number % 2 == 0 ? 6 : 4);
        });
        var store = new QuickLauncherStore(root,"launcher-backup");
        var data = store.Add(0,null,"도구",[Web(FirstUrl)]);
        var id = data.Groups.Single().Id;
        data = store.AddProfile(data.Revision,"다른 프로필");
        var secondary = data.ActiveProfileId;
        var stamps = store.BackupDates();
        Check(stamps.Length == 1,"The first edit backs up the previous revision.");
        data = store.SelectProfile(data.Revision,QuickLauncherStore.DefaultProfileId,automatic:true);
        Check(stamps.SequenceEqual(store.BackupDates()),"Foreground changes do not rotate backups.");
        data = store.Rename(data.Revision,id,"변경한 이름");
        data = store.RemoveProfile(data.Revision,QuickLauncherStore.DefaultProfileId);
        var recent = store.BackupDates().First();
        Check(recent!=stamps[0] && store.BackupProfiles(recent).Length==2 &&
            !new QuickLauncherStore(root,"unrelated").BackupDates().Any(),"Deletion captures both profiles only for the owner.");
        var copy = store.RestoreBackup(data.Revision,recent,QuickLauncherStore.DefaultProfileId);
        Check(copy.Profiles.Any(p=>p.Id==secondary) && copy.ActiveProfileId!=QuickLauncherStore.DefaultProfileId &&
            copy.Groups.Single().Id!=id && copy.Groups.Single().Name=="변경한 이름" &&
            copy.Groups.Single().Items.Single().Target==FirstUrl, "Restore is a copy with fresh identities and latest content.");
        Reject(()=>store.RestoreBackup(data.Revision,recent,QuickLauncherStore.DefaultProfileId));
        Check(store.Read().Revision==copy.Revision,"Stale recovery dialogs never replace newer work.");
        Console.WriteLine("PASS launcher backups, automatic switching, immediate pre-delete copy, restore isolation and stale guards.");
    }

    private static void CheckLayoutWindows(string root)
    {
        var store = new QuickLauncherStore(root, "real-layout-shapes");
        var state = store.Read();
        for (int i = 0; i < 12; i++) state = store.AddAt(state.Revision, i, "Slot " + (i + 1), [Web(DockUrl(i))]);
        var fixtureGroups = state.Groups.ToArray();
        state = store.SetButtonCount(state.Revision, 12);
        foreach (string layout in DockLayouts)
        {
            for (int n = 1; n <= 12; n++)
            {
                var geometry = QuickLauncherArrangement.Create(layout, n);
                var points = geometry.Slots.Select(slot => slot.Center).ToArray();
                if (geometry.Centered)
                {
                    var multi = QuickLauncherArrangement.Create(layout, n, true);
                    var middle = new Point(multi.Size.Width / 2, multi.Size.Height / 2);
                    var portrait = new EllipseGeometry(middle + new Vector(0, multi.PortraitOffset), multi.HubDiameter / 2, multi.HubDiameter / 2);
                    var plate = new RectangleGeometry(new Rect(middle.X - QuickLauncherArrangement.HubProfileWidth / 2,
                        middle.Y + multi.ProfileOffset - QuickLauncherArrangement.HubProfileHeight / 2,
                        QuickLauncherArrangement.HubProfileWidth, QuickLauncherArrangement.HubProfileHeight));
                    Check(multi.ProfileHeight(true) == 0 && portrait.Bounds.Bottom < plate.Bounds.Top &&
                        new Rect(multi.Size).Contains(plate.Bounds), layout + " includes the profile below the portrait without a top row.");
                    var faces = multi.Slots.Select(cell =>
                    {
                        var face = cell.Face().Clone();
                        face.Transform = new TranslateTransform(cell.Bounds.X, cell.Bounds.Y);
                        return face;
                    }).ToArray();
                    for (int index = 0; index < n; index++)
                        Check(faces.Take(index).Append<Geometry>(portrait).Append(plate).All(other =>
                            Geometry.Combine(faces[index], other, GeometryCombineMode.Intersect, Transform.Identity).GetArea() < .1),
                            $"{layout} count {n} keeps slot {index + 1} clear of other slots, character and profile.");
                    var center = new Point(geometry.Size.Width/2,geometry.Size.Height/2);
                    var hub = new EllipseGeometry(center,geometry.HubDiameter/2,geometry.HubDiameter/2);
                    foreach (var cell in geometry.Slots)
                    {
                        var face = cell.Face().Clone();
                        face.Transform = new TranslateTransform(cell.Bounds.X,cell.Bounds.Y);
                        Check(hub.FillContainsWithDetail(face)==IntersectionDetail.Empty,
                            $"{layout} count {n} reserves the complete center control including its edges.");
                    }
                }
                var xs = points.Select(p => Math.Round(p.X, 1)).Distinct().Count();
                var ys = points.Select(p => Math.Round(p.Y, 1)).Distinct().Count();
                Check(points.Length == n && points.Distinct().Count() == n && geometry.Size.Width > 0 && geometry.Size.Height > 0 &&
                    geometry.Slots.All(slot => slot.Bounds.Contains(slot.Center) && slot.Bounds.Width >= 30 && slot.Bounds.Height >= 30 &&
                        slot.Bounds.Left >= -.01 && slot.Bounds.Top >= -.01 &&
                        slot.Bounds.Right <= geometry.Size.Width + .01 && slot.Bounds.Bottom <= geometry.Size.Height + .01),
                    layout + " keeps every slot within its measured area at count " + n);
                foreach (var slot in geometry.Slots)
                    Check(points.All(p => p == slot.Center || !slot.Bounds.Contains(p)), layout + " does not cover a neighbor's center.");
                for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    var x = geometry.Slots[a];
                    var y = geometry.Slots[b];
                    if (!x.Bounds.IntersectsWith(y.Bounds)) continue;
                    Geometry xf = x.Face().Clone(), yf = y.Face().Clone();
                    xf.Transform = new TranslateTransform(x.Bounds.X, x.Bounds.Y);
                    yf.Transform = new TranslateTransform(y.Bounds.X, y.Bounds.Y);
                    var overlap = Geometry.Combine(xf, yf, GeometryCombineMode.Intersect, Transform.Identity).GetArea();
                    Check(overlap < .1, layout + " has no overlapping actionable face area at count " + n);
                }
                if (layout == "vertical") Check(xs == 1 && ys == n, "Vertical slots form a single column.");
                if (layout == "horizontal") Check(ys == 1 && xs == n, "Horizontal slots form a single row.");
                if (n >= 7 && layout is "honeycomb" or "radial" or "square")
                    Check(xs >= 2 && ys >= 2, layout + " occupies two dimensions rather than a straight strip.");
                if (n >= 3 && layout == "radial")
                {
                    var origin = new Point(points.Average(p => p.X), points.Average(p => p.Y));
                    var distances = points.Select(p => (p - origin).Length).ToArray();
                    Check(distances.Max() - distances.Min() < .02 && points[0].Y <= points.Min(p => p.Y) + .01 && points[1].X > points[0].X,
                        "The radial layout leaves its center free and places buttons clockwise from the top.");
                }
            }
            state = store.SetLayout(state.Revision, layout);
            var dispatched = new ConcurrentQueue<ProcessStartInfo>();
            using var view = new QuickLauncherView(store, () => true, dispatched.Enqueue,
                _ => throw new InvalidOperationException("Unexpected activation."));
            var window = new Window { Content = view, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Width = 840, Height = 850 };
            try
            {
                window.Show();
                Until(() => Locate<ButtonBase>(view, "QuickLauncherRun-" + fixtureGroups[^1].Id)?.IsVisible == true);
                var canvas = Find<Canvas>(view, "QuickLauncherDockSlots");
                var geometry = QuickLauncherArrangement.Create(layout, 12);
                if (geometry.Centered)
                {
                    var mascot=Find<ButtonBase>(view,"QuickLauncherMascot");
                    var center = mascot.TranslatePoint(new Point(mascot.ActualWidth/2,mascot.ActualHeight/2),canvas);
                    Check((center-new Point(canvas.ActualWidth/2,canvas.ActualHeight/2)).Length < 1.5 &&
                        Find<Image>(view,"QuickLauncherHub-geuttun-basic").IsVisible &&
                        !Find<FrameworkElement>(view,"QuickLauncherSkinFront-geuttun-basic").IsVisible,
                        layout+" has one central character, including after a full 12-slot layout.");
                    Check(TargetButton(view,canvas.TranslatePoint(center,view))==mascot,layout+" hub clicks reach settings.");
                    Click(mascot);
                    var sheet = Manager(view, "QuickLauncherConfigMascot-geuttun-basic");
                    Check(Locate<ButtonBase>(view, "QuickLauncherProfileName")?.IsVisible != true,
                        "Centered character replaces a lone profile heading.");
                    GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view), "launcher-solo-" + layout + ".png");
                    Click(Find<ButtonBase>(sheet,"QuickLauncherSheetClose")); Pump();
                }
                for (int i = 0; i < geometry.Slots.Count; i++)
                {
                    var slot = geometry.Slots[i];
                    var id = fixtureGroups[i].Id;
                    var element = Find<FrameworkElement>(canvas, "QuickLauncherSlot-" + (i + 1));
                    var visualCenter = element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), canvas);
                    Check((visualCenter - slot.Center).Length < 1.25, layout + " measures and renders slot " + (i + 1) + " at the same position.");
                    foreach (var delta in new[] { new Vector(0,0), new Vector(6,0), new Vector(0,6), new Vector(-6,-6) })
                        Check(HitOwner(canvas, slot.Center + delta, "QuickLauncherGroup-") == id,
                            layout + " pointer hit belongs to the intended slot " + (i + 1));
                    if (layout is "radial" or "honeycomb")
                        Check(HitOwner(canvas, slot.Bounds.TopLeft + new Vector(.6,.6), "QuickLauncherGroup-") != id,
                            layout + " tile corners outside the painted shape cannot intercept a neighboring click.");
                }
                var lastCenter = geometry.Slots[^1].Center;
                var last = TargetButton(canvas, lastCenter);
                Check(AutomationProperties.GetAutomationId(last) == "QuickLauncherRun-" + fixtureGroups[^1].Id,
                    "The last center reaches the actual launch button through its icon artwork.");
                Click(last);
                Until(() => dispatched.Count == 1);
                Check(dispatched.Single().FileName == DockUrl(11), "The final visible slot launches the intended item in " + layout);
            }
            finally { window.Close(); }
        }
        CheckProfileHubs(root);
        CheckSparsePage(root);
        CheckLauncherInteraction(root);
        CheckLayoutConfig(root);
        CheckAppSwitching(root);
    }

    private static void CheckProfileHubs(string root)
    {
        foreach (var layout in new[] { "honeycomb", "radial" })
        {
            var store = new QuickLauncherStore(root, "profiles-" + layout);
            var name = layout == "honeycomb" ? "작업용 긴 프로필 이름" : "쇼핑";
            var data = store.AddProfile(0, name);
            data = store.SetLayout(data.Revision, layout);
            data = store.SetButtonCount(data.Revision, layout == "honeycomb" ? 12 : 10);
            string[] icons = ["star", "folder", "clock", "grid", "music", "globe", "note", "chart", "app", "arrow"];
            for (int i = 0; i < data.ButtonCount; i++)
                data = store.AddAt(data.Revision, i, "ABCDEFGHJKLM"[i].ToString(), [Web(DockUrl(i)) with { Icon = icons[i % icons.Length] }]);
            using var view = new QuickLauncherView(store, () => true, _ => throw new InvalidOperationException("No launches from the hub."));
            var window = new Window { Content = view, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Width = 430, Height = 430 };
            try
            {
                window.Show(); Pump();
                var portrait = Find<ButtonBase>(view, "QuickLauncherMascot");
                var profile = Find<ButtonBase>(view, "QuickLauncherProfileName");
                var previous = Find<ButtonBase>(view, "QuickLauncherProfilePrevious");
                var next = Find<ButtonBase>(view, "QuickLauncherProfileNext");
                Point Center(ButtonBase b) => b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), view);
                Check(Math.Abs(Center(portrait).X - Center(profile).X) < 1.5 &&
                    portrait.TranslatePoint(new Point(0, portrait.ActualHeight), view).Y <= profile.TranslatePoint(new Point(), view).Y &&
                    profile.ToolTip?.ToString()?.Contains(name) == true, layout + " shows a centered profile under the mascot with its full name on hover.");
                foreach (var button in new[] { previous, profile, next, portrait })
                    Check(button.IsVisible && TargetButton(view, Center(button)) == button, layout + " hits " + AutomationProperties.GetAutomationId(button));
                foreach (var action in new[] { previous, profile, next })
                {
                    Check(Math.Min(action.ActualWidth, action.ActualHeight) >= 23.2,
                        layout + " needs a 24 DIP profile target at the default size.");
                    foreach (double share in new[] { .1, .9 })
                    {
                        var point = action.TranslatePoint(new Point(action.ActualWidth * share, action.ActualHeight / 2), view);
                        Check(TargetButton(view, point) == action, layout + " profile edge should remain clickable.");
                    }
                }
                GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view), "launcher-profiles-" + layout + ".png");
                Click(previous);
                Until(() => store.Read().ActiveProfileId == QuickLauncherStore.DefaultProfileId);
                Click(Find<ButtonBase>(view, "QuickLauncherProfileNext"));
                Until(() => store.Read().ActiveProfileId == data.ActiveProfileId && profile.IsVisible);
                Pump();
                Check(Center(profile).Y > Center(portrait).Y && TargetButton(view, Center(profile)) == profile,
                    layout + " restores the same center selector after switching to a strip and back.");
            }
            finally { window.Close(); }
        }
        Console.WriteLine("PASS launcher profiles beneath honeycomb and radial characters, click targets and switching.");
    }

    private static void CheckSparsePage(string root)
    {
        var store = new QuickLauncherStore(root, "sparse-page");
        var one = store.AddAt(0, 8, "Page three", [Web(DockUrl(8))]);
        string id = one.Groups.Single().Id;
        using var view = new QuickLauncherView(store, () => true, _ => throw new InvalidOperationException("A drop must never launch."),
            _ => throw new InvalidOperationException("Unexpected activation."));
        var window = new Window { Content = view, Width = 480, Height = 660, WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        try
        {
            window.Show(); Pump();
            for (int i = 0; i < 2; i++) Click(Find<ButtonBase>(view, "QuickLauncherPageNext"));
            Until(() => Locate<ButtonBase>(view, "QuickLauncherRun-" + id)?.IsVisible == true);
            var empty = Find<ButtonBase>(view, "QuickLauncherEmpty-12");
            Check(Drag(empty, Browser(), DragDrop.DropEvent) != DragDropEffects.None, "A later-page empty slot accepts an external drop.");
            Until(() => store.Read().Groups.Count == 2);
            var added = store.Read().Groups.Single(g => g.Id != id);
            Check(QuickLauncherStore.SlotOf(store.Read(), added.Id) == 11 && added.Items.Select(item => item.Target).SequenceEqual([FirstUrl,SecondUrl]),
                "External registration on page three uses exactly slot twelve, retaining all preceding gaps.");
            var gap = Find<ButtonBase>(view, "QuickLauncherEmpty-10");
            view.DragGroup(id, data => Drag(gap, data, DragDrop.DropEvent, DragDropEffects.Move));
            Until(() => QuickLauncherStore.SlotOf(store.Read(), id) == 9);
            var again = new QuickLauncherStore(root, "sparse-page").Read();
            Check(QuickLauncherStore.SlotOf(again, added.Id) == 11 && Find<ButtonBase>(view, "QuickLauncherEmpty-9").IsVisible,
                "Dragging onto an explicitly empty destination leaves the old slot empty and restores the exact slots after restart.");
        }
        finally { window.Close(); }
    }

    private static string? HitOwner(FrameworkElement canvas, Point point, string prefix)
    {
        for (var hit = canvas.InputHitTest(point) as DependencyObject; hit != null && hit != canvas;)
        {
            var name = AutomationProperties.GetAutomationId(hit);
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return name[prefix.Length..];
            hit = hit is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
        }
        return null;
    }

    private static ButtonBase TargetButton(FrameworkElement canvas, Point point)
    {
        for (var hit = canvas.InputHitTest(point) as DependencyObject; hit != null && hit != canvas; hit =
                 hit is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit))
            if (hit is ButtonBase b) return b;
        throw new InvalidOperationException("The physical slot center does not hit a button.");
    }

    private static void CheckAppSwitching(string root)
    {
        var store = new QuickLauncherStore(root,"launch-auto-check");
        var original = store.Read().ActiveProfileId;
        var work = store.AddProfile(0,"업무");
        var linked = store.LinkProfileApp(work.Revision,work.ActiveProfileId,"editor.exe",true);
        store.SelectProfile(linked.Revision,original);
        var source = new GeuttunDeckAutoProfilesChecks.FakeForeground();
        using var view = new QuickLauncherView(store,()=>true,profileSource:source);
        var window = new Window { Content = view, ShowInTaskbar = false, Width = 440, Height = 490 };
        try
        {
            window.Show();
            Until(()=>source.IsWatching);
            void Foreground(string exe) => source.Show(new(uint.MaxValue,"FixtureApp",Path.Combine(root,exe)));
            Foreground("editor.exe");
            Until(()=>store.Read().ActiveProfileId == work.ActiveProfileId);
            Foreground("other.exe");
            Until(()=>store.Read().ActiveProfileId == original);
            ChooseDockMenu(view, "QuickLauncherConfigure");
            var sheet = Manager(view, "QuickLauncherTab-Profiles");
            SwitchTab(sheet, "Profiles");
            Find<Expander>(sheet,"QuickLauncherConfigManagement").IsExpanded=true;Pump();
            Click(Find<ButtonBase>(sheet,"QuickLauncherProfileCopyStart"));
            Find<TextBox>(sheet,"QuickLauncherProfileNameInput").Text = "디자인";
            Click(Find<ButtonBase>(view, "QuickLauncherProfileNext"));
            Check(store.Read().ActiveProfileId == original && Find<TextBox>(sheet, "QuickLauncherProfileNameInput").Text == "디자인",
                "Manual profile navigation keeps the name being drafted.");
            Foreground("editor.exe");
            var clock = Stopwatch.StartNew();
            Until(()=>clock.ElapsedMilliseconds>430);
            Check(store.Read().ActiveProfileId==original, "An app change must not dismiss profile editing.");
            Click(Find<ButtonBase>(sheet,"QuickLauncherProfileCreate"));
            Until(()=>store.Read().Profiles.Count==3);
            var copy = store.Read().ActiveProfileId;
            Click(Find<ButtonBase>(sheet,"QuickLauncherProfileEarlier"));
            Until(()=>store.Read().Profiles.First().Id==copy);
            Check(store.Read().Profiles.First().Apps.Count==0, "A manually selected copy never inherits a link.");
            CheckProfileReorder(view, sheet, store);
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-multiple-profiles.png");
            sheet.Close();Pump();
            Foreground("other.exe");
            Foreground("editor.exe");
            Until(()=>store.Read().ActiveProfileId==work.ActiveProfileId);
            Foreground("other.exe");
            Until(()=>store.Read().ActiveProfileId==copy);
            view.SetDockFolded(true);
            Check(!source.IsWatching, "A folded launcher releases foreground observation.");
            view.SetDockFolded(false);
            Until(()=>source.IsWatching);

            var xl = new GeuttunDeckStore(root, "launch-auto-check", GeuttunDeckKind.XL);
            var home = xl.ActiveProfile(xl.Read());
            var focus = xl.ActiveProfile(xl.AddProfile("집중"));
            xl.SetProfileApps(focus, ["editor.exe"]);
            xl.SetLauncherProfile(focus, original);
            xl.SelectProfile(home);
            Pump();
            Foreground("editor.exe");
            Until(()=>store.Read().ActiveProfileId==original);
            Check(store.Read().Profiles.Single(p=>p.Id==work.ActiveProfileId).Apps.Contains("editor.exe"),
                "The XL route wins without deleting an older launcher association.");
            Foreground("other.exe");
            Until(()=>store.Read().ActiveProfileId==copy);
            xl.SetAutoProfilesLocked(true);
            Until(()=>!source.IsWatching);
            Foreground("editor.exe");
            Check(store.Read().ActiveProfileId==copy && xl.ProfileForApp(xl.Read(),"editor.exe")==null, "Lock affects both widgets.");
            xl.SetAutoProfilesPaused(true);
            xl.SetAutoProfilesLocked(false);
            Pump();
            Check(!source.IsWatching, "Unlock must not resume a disabled app switch.");
            ChooseDockMenu(view, "QuickLauncherConfigure");
            sheet = Manager(view,"QuickLauncherTab-Profiles");
            SwitchTab(sheet, "Profiles");
            Find<Expander>(sheet,"QuickLauncherProfileLinks").IsExpanded=true;Pump();
            Click(Find<ButtonBase>(sheet,"QuickLauncherPauseSwitch"));
            Until(()=>source.IsWatching && !xl.Read().SwitchingBlocked);
            sheet.Close();
            Until(()=>store.Read().ActiveProfileId==original);
            Foreground("other.exe");
            Until(()=>store.Read().ActiveProfileId==copy);
            xl.SelectProfile(focus);
            Until(()=>store.Read().ActiveProfileId==original);
            Check(store.Read().ManualProfileId == null, "A manual XL selection links once and becomes the new manual launcher profile.");
            var unrelated = new GeuttunDeckStore(root, "other-account", GeuttunDeckKind.XL);
            unrelated.SetAutoProfilesLocked(true);
            Pump();
            Check(source.IsWatching, "Shared routing must stay inside the current account.");
            Console.WriteLine("PASS linked XL / launcher app association, shared lock, pause, manual selection and account boundary.");
        }
        finally { view.ManagerWindow?.Close(); window.Close(); }
        Check(!source.IsWatching && source.Stops == source.Starts,"Every app hook must be released on close.");
        Console.WriteLine("PASS launcher foreground switching, manual return, editor protection, copy, order and hook lifetime.");
    }

    private static void CheckProfileReorder(QuickLauncherView view, Window sheet, QuickLauncherStore store)
    {
        var baseline = store.Read();
        var order = baseline.Profiles.Select(p => p.Id).ToArray();
        Check(order.Length == 3 && order[0] == baseline.ActiveProfileId &&
            Find<Button>(sheet,"QuickLauncherProfileLater").ToolTip?.ToString()?.Contains("프로필 순서 바꾸기") == true,
            "Ordering arrows are labeled separately from profile navigation.");
        Button Chip(string id) => Find<Button>(sheet, "QuickLauncherProfileSelect-" + id);
        void Drag(string from, string target, bool after, bool cancel)
        {
            var origin = Chip(from);
            var destination = Chip(target);
            var guide = Find<Border>(sheet, "QuickLauncherInsertProfile-" + target);
            bool entered = false;
            view.DragProfile(origin, payload =>
            {
                entered = true;
                var side = after ? .8 : .2;
                Check(Hit(destination, payload, DragDrop.DragOverEvent, .5, DragDropEffects.Move, side) == DragDropEffects.Move &&
                    guide.IsVisible && guide.HorizontalAlignment == (after ? HorizontalAlignment.Right : HorizontalAlignment.Left),
                    "The insertion line must match the drop position.");
                return cancel ? DragDropEffects.None : Hit(destination, payload, DragDrop.DropEvent, .5, DragDropEffects.Move, side);
            });
            Pump();
            Check(entered && !guide.IsVisible && origin.Opacity == 1, "Cancel and drop both clear the drag preview.");
        }
        var bytes = File.ReadAllBytes(store.FilePath);
        Drag(order[2], order[0], false, true);
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(bytes), "Cancel must not write or select the dragged chip.");
        Drag(order[2], order[0], false, false);
        var reordered = store.Read();
        Check(reordered.Revision == baseline.Revision + 1 && reordered.ActiveProfileId == baseline.ActiveProfileId &&
            reordered.Profiles.Select(p => p.Id).SequenceEqual([order[2],order[0],order[1]]),
            "Move across two chips in one revision and preserve the current profile.");
        Drag(order[2], order[1], true, false);
        var restored = store.Read();
        Check(restored.Revision == baseline.Revision + 2 && restored.ActiveProfileId == baseline.ActiveProfileId &&
            restored.Profiles.Select(p => p.Id).SequenceEqual(order), "Drop after the last chip to restore order.");
        Console.WriteLine("PASS launcher profile chip drag: before, after, cancel, one revision per drop and no unintended activation.");
    }

    private static void CheckLayoutConfig(string root)
    {
        var store = new QuickLauncherStore(root, "layout-config");
        var seeded = store.Add(0, null, "Original", [Web(FirstUrl)]);
        var original = seeded.ActiveProfileId;
        var group = seeded.Groups.Single().Id;
        var dispatched = new ConcurrentQueue<ProcessStartInfo>();
        using var view = new QuickLauncherView(store, () => true, dispatched.Enqueue, _ => throw new InvalidOperationException());
        var window = new Window { Content = view, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Width = 690, Height = 730 };
        try
        {
            window.Show();
            Until(() => Locate<ButtonBase>(view, "QuickLauncherRun-" + group)?.IsVisible == true);
            var oldButton = Find<ButtonBase>(view, "QuickLauncherRun-" + group);
            ChooseDockMenu(view, "QuickLauncherConfigure");
            var sheet = Manager(view, "QuickLauncherConfigLayout-square");
            ToggleButton ReuseSwitch() => Find<ToggleButton>(sheet, "QuickLauncherReuseApps");
            void CheckReuse(bool enabled)
            {
                var control = ReuseSwitch();
                var label = enabled ? "켜짐" : "꺼짐";
                Check(control.IsVisible && control.IsChecked == enabled && store.ReadAppearance().ReuseApps == enabled &&
                    AutomationProperties.GetItemStatus(control) == label &&
                    control.Template.FindName("State", control) is TextBlock stateText && stateText.Text == label,
                    "The switch, visible state, accessible state and saved setting must agree.");
            }
            CheckReuse(false);
            var oldSwitch = ReuseSwitch();
            oldSwitch.IsChecked = true; Pump();
            CheckReuse(true);
            oldSwitch.IsChecked = false; Pump();
            CheckReuse(true);
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-reuse-apps.png");
            ReuseSwitch().IsChecked = false; Pump();
            CheckReuse(false);
            Console.WriteLine("PASS launcher reuse switch: off/on/off, persisted state, accessibility and stale control rejection.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-profiles.png");
            Click(Find<ButtonBase>(sheet, "QuickLauncherConfigLayout-square"));
            Until(() => store.Read().Layout == "square");
            Click(Find<ButtonBase>(sheet, "QuickLauncherSlotsMore"));
            Until(() => store.Read().ButtonCount == 5);
            Click(Find<ButtonBase>(sheet, "QuickLauncherSlotsLess"));
            Until(() => store.Read().ButtonCount == 4);
            Check(Locate<FrameworkElement>(sheet, "QuickLauncherConfigProfile") == null &&
                Locate<FrameworkElement>(sheet, "QuickLauncherConfigMascot-geuttun-basic") == null,
                "Button settings keep unrelated choices out of the way.");
            SwitchTab(sheet, "Profiles");
            Check(!Find<Expander>(sheet,"QuickLauncherConfigManagement").IsExpanded &&
                Locate<FrameworkElement>(sheet,"QuickLauncherProfileConfirmDelete")==null, "Profile removal requires explicit confirmation.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-profile-single.png");
            Click(Find<ButtonBase>(sheet,"QuickLauncherProfileCreateStart"));
            Find<TextBox>(sheet, "QuickLauncherProfileNameInput").Text = "Alternate";
            Click(Find<ButtonBase>(sheet, "QuickLauncherProfileCreate"));
            Until(() => store.Read().Profiles.Count == 2);
            var active = store.Read();
            string second = active.ActiveProfileId;
            Check(second != original && active.Groups.Count == 0 && active.Layout == "vertical" && active.ButtonCount == 4,
                "Creating a profile from settings activates an independent, empty default dock.");
            var chip = Find<ButtonBase>(sheet, "QuickLauncherProfileSelect-" + second);
            Check(chip.ToolTip?.ToString()?.Contains("Alternate") == true && PressDock(chip, Key.F2),
                "Each chip exposes its full name and keyboard rename.");
            Find<TextBox>(sheet, "QuickLauncherProfileNameInput").Text = "Conference";
            Click(Find<ButtonBase>(sheet, "QuickLauncherProfileRename"));
            Until(() => store.Read().Profiles.Any(p => p.Id == second && p.Name == "Conference"));
            SwitchTab(sheet, "Buttons");
            Click(Find<ButtonBase>(sheet, "QuickLauncherConfigLayout-radial"));
            Until(() => store.Read().Layout == "radial");
            SwitchTab(sheet, "Character");
            Click(Find<ButtonBase>(sheet, "QuickLauncherConfigMascot-geuttun-wave"));
            Until(() => store.Read().ProfileMascot == "geuttun-wave");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-character.png");
            SwitchTab(sheet, "Profiles");
            SelectConfigProfile(sheet,original);
            Until(() => store.Read().ActiveProfileId == original && store.Read().Layout == "square");
            SelectConfigProfile(sheet,second);
            Until(() => store.Read().ActiveProfileId == second && store.Read().Layout == "radial");
            Click(Find<ButtonBase>(sheet, "QuickLauncherSheetClose"));
            Until(() => view.ManagerWindow?.IsVisible != true);
            Click(oldButton);
            Pump();
            Check(dispatched.IsEmpty, "A stale rendered button from the former profile no longer dispatches its saved URL.");
            Click(Find<ButtonBase>(view, "QuickLauncherProfilePrevious"));
            Until(() => store.Read().ActiveProfileId == original);
            Check(store.Read().Layout == "square" && Find<ButtonBase>(view, "QuickLauncherRun-" + group).IsVisible &&
                Find<FrameworkElement>(view, "QuickLauncherSkinFront-geuttun-basic").IsVisible,
                "The compact profile selector restores the original layout and mascot, without sharing the other profile's choice.");
            Click(Find<ButtonBase>(view, "QuickLauncherProfileNext"));
            Until(() => store.Read().ActiveProfileId == second && store.Read().ProfileMascot == "geuttun-wave" &&
                Locate<Image>(view, "QuickLauncherHub-geuttun-wave")?.IsVisible == true);
            Click(Find<ButtonBase>(view,"QuickLauncherProfileName"));
            sheet=Manager(view,"QuickLauncherConfigManagement");
            Find<Expander>(sheet,"QuickLauncherConfigManagement").IsExpanded=true;Pump();
            var recovery = Find<Expander>(sheet, "LauncherBackupHistory");
            recovery.IsExpanded = true; Pump();
            var history = Find<ComboBox>(sheet, "LauncherBackupDate");
            var daily = history.Items.OfType<ComboBoxItem>().Single(item => item.Tag is BackupPoint { Day: not null });
            history.SelectedItem = daily;
            Until(() => Find<ButtonBase>(sheet, "LauncherBackupRestore").IsEnabled);
            Check(daily.Content.ToString()!.Contains("일별") && Find<ComboBox>(sheet, "LauncherBackupProfile").Items.Count > 0,
                "Launcher daily copy is selectable and can be restored.");
            recovery.IsExpanded = false; Pump();
            var secondary = Find<ButtonBase>(sheet, "QuickLauncherProfileSelect-" + second).ContextMenu!;
            secondary.IsOpen = true;
            Pump();
            Check(secondary.Items.OfType<MenuItem>().Select(i => i.InputGestureText)
                .ToHashSet().IsSupersetOf(["Ctrl+C", "Ctrl+X", "Ctrl+V", "F2", "Delete"]) &&
                Locate<ButtonBase>(sheet, "QuickLauncherProfileConfirmDelete") == null,
                "Opening the context menu offers rename and deletion without immediately entering the destructive flow.");
            var removeProfile = secondary.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "프로필 삭제…"));
            secondary.IsOpen = false;
            removeProfile.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, removeProfile));
            Pump();
            Check(store.Read().Profiles.Count == 2, "Opening delete confirmation leaves both profiles in place.");
            Until(()=>Locate<ButtonBase>(sheet,"QuickLauncherProfileConfirmDelete")?.IsVisible==true);
            var staleConfirm=Find<ButtonBase>(sheet,"QuickLauncherProfileConfirmDelete");
            Click(Find<ButtonBase>(sheet,"QuickLauncherProfileCancelDelete"));Pump();Click(staleConfirm);Pump();
            Check(store.Read().Profiles.Count==2,"A canceled destructive control cannot be invoked after the form changes.");
            var deck = store.LinkedDeck;
            var deckId = deck.ActiveProfile(deck.Read());
            var page = deck.LinkPages().First(p => p.Vacant.Length != 0);
            int slot = page.Vacant[0];
            deck.SetKey(page.Page, slot, new("연결", "launcher-group", original + "/" + group, "#23584F", "grid"));
            PressDock(Find<ButtonBase>(sheet, "QuickLauncherProfileSelect-" + original), Key.Delete);
            Until(() => Locate<TextBlock>(sheet, "QuickLauncherProfileLinked")?.IsVisible == true);
            Check(Find<TextBlock>(sheet,"QuickLauncherProfileLinked").Text.Contains($"{slot+1}번") &&
                Find<TextBlock>(sheet,"QuickLauncherActiveSummary").Text.Contains(seeded.Profiles.Single().Name) &&
                (SystemParameters.HighContrast || Locate<Image>(sheet, "QuickLauncherSheetPortrait-geuttun-basic")?.IsVisible == true) &&
                store.Read().ActiveProfileId == second, "Name the selected inactive profile, the page and the key without switching.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-linked-key.png");
            Click(Find<ButtonBase>(sheet, "QuickLauncherProfileCancelDelete"));Pump();
            deck.SetKey(page.Page, slot, null);
            deck.SetLauncherProfile(deckId, second);
            PressDock(Find<ButtonBase>(sheet, "QuickLauncherProfileSelect-" + second), Key.Delete);
            Until(() => Locate<TextBlock>(sheet, "QuickLauncherProfileLinked")?.IsVisible == true);
            var recheck = Find<ButtonBase>(sheet, "QuickLauncherProfileRecheck");
            Check(Locate<ButtonBase>(sheet, "QuickLauncherProfileConfirmDelete") == null &&
                Find<TextBlock>(sheet, "QuickLauncherProfileLinked").Text.Contains("연결 안 함") &&
                (SystemParameters.HighContrast || Locate<Image>(sheet, "QuickLauncherSheetPortrait-geuttun-wave")?.IsVisible == true) &&
                recheck.ActualHeight >= 44 && recheck.ActualWidth >= 100 &&
                Find<ButtonBase>(sheet, "QuickLauncherProfileCancelDelete").ActualHeight >= 44,
                "Show the link and retry path instead of offering a destructive command.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-linked-profile.png");
            deck.SetLauncherProfile(deckId, null);
            Click(recheck);
            Until(() => Locate<ButtonBase>(sheet, "QuickLauncherProfileConfirmDelete")?.IsVisible == true);
            Check(store.Read().Profiles.Count == 2, "Rechecking never implies delete.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-unlinked-profile.png");
            var confirmation = Find<ButtonBase>(sheet, "QuickLauncherProfileConfirmDelete");
            deck.SetLauncherProfile(deckId, second);
            Click(confirmation);
            Until(() => Locate<TextBlock>(sheet, "QuickLauncherConfigStatus")?.Text.Contains("연결") == true);
            Check(store.Read().Profiles.Count == 2, "A link added after confirmation appeared is still protected.");
            deck.SetLauncherProfile(deckId, null);
            Find<Expander>(sheet,"QuickLauncherConfigManagement").IsExpanded=true;Pump();
            Console.WriteLine("PASS linked profile blocks Delete, retry only prompts, linking during confirmation blocks the save.");
            PressDock(Find<ButtonBase>(sheet, "QuickLauncherProfileSelect-" + second), Key.Delete);
            Until(()=>Locate<ButtonBase>(sheet,"QuickLauncherProfileConfirmDelete")?.IsVisible==true);
            Click(Find<ButtonBase>(sheet, "QuickLauncherProfileConfirmDelete"));
            Until(() => store.Read().Profiles.Count == 1);
            Find<Expander>(sheet,"QuickLauncherConfigManagement").IsExpanded=true;Pump();
            PressDock(Find<ButtonBase>(sheet, "QuickLauncherProfileSelect-" + original), Key.Delete);
            Check(store.Read().ActiveProfileId == original && Locate<ButtonBase>(sheet, "QuickLauncherProfileConfirmDelete") == null,
                "The last profile is protected in the settings sheet.");
        }
        finally { view.ManagerWindow?.Close(); window.Close(); }
    }
}
