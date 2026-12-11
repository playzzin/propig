using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using ProPig.Habits;

internal static class GeuttunDeckDropTargetChecks
{
    internal static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("propig-xl-drop-");
        try
        {
            Exception? error = null;
            var sta = new Thread(() => { try { CheckTargets(temp.FullName).GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; } });
            sta.SetApartmentState(ApartmentState.STA); sta.Start(); sta.Join();
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckTargets(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "사진 폴더")).FullName;
        var doc = Path.Combine(root, "요약 25%.txt");
        var second = Path.Combine(root, "다른 문서.txt");
        var url = Path.Combine(root, "즐겨찾기.url");
        var app = Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe");
        File.WriteAllText(doc, "fixture"); File.WriteAllText(second, "second");
        var folderLink = MakeLink(root, "탐색", folder);
        var docLink = MakeLink(root, "회의", doc);
        var appLink = MakeLink(root, "내 앱", app);
        var argLink = MakeLink(root, "인수", app, "--unused");
        static void Same(GeuttunDeckKey key, string action, string value) => Require(key.Action == action && key.Target == value && GeuttunDeckTargets.ValidLabel(key.Title));
        Same(GeuttunDeckDropTargets.FromPath(doc), "file", doc);
        Same(GeuttunDeckDropTargets.FromText($"\"{doc}\""), "file", doc);
        Same(GeuttunDeckDropTargets.FromPath(folder), "folder", folder);
        Same(GeuttunDeckDropTargets.FromPath(folderLink), "folder", folderLink);
        Same(GeuttunDeckDropTargets.FromPath(docLink), "file", docLink);
        Same(GeuttunDeckDropTargets.FromPath(app), "app", app);
        Same(GeuttunDeckDropTargets.FromPath(appLink), "app", appLink);
        var picture = Path.Combine(root, "테스트 사진.png");
        using (var bmp = new System.Drawing.Bitmap(18, 12))
        {
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.Clear(System.Drawing.Color.Coral);
            bmp.Save(picture, System.Drawing.Imaging.ImageFormat.Png);
        }
        var pic = GeuttunDeckDropTargets.FromPath(picture);
        var document = GeuttunDeckDropTargets.FromPath(doc);
        var appFace = GeuttunDeckDropTargets.FromPath(appLink);
        Require(pic.Image != null && pic.Image == GeuttunDeckArtwork.Import(picture) &&
            document.Image != null && GeuttunDeckArtwork.IsThumbnail(document.Image) && document.Image != pic.Image &&
            appFace.Image != null && GeuttunDeckArtwork.IsThumbnail(appFace.Image) && appFace.Image != document.Image);
        foreach (string chord in new[] { "Ctrl+C", "Ctrl+Shift+K", "F8", "Win+Shift+S", "Page Up" })
            Same(GeuttunDeckDropTargets.FromText(chord), "hotkey", GeuttunDeckHotkey.Named(chord)!.Name);
        Reject(() => GeuttunDeckDropTargets.FromText("회의 준비")); Reject(() => GeuttunDeckDropTargets.FromText("C"));
        const string address = "https://example.invalid/guide?q=1#part";
        Same(GeuttunDeckDropTargets.FromText(address), "web", address);
        File.WriteAllText(url, "[InternetShortcut]\nURL=" + address + "\nIconFile=\\\\unavailable.invalid\\never-read\\icon.ico", Encoding.Unicode);
        var web = GeuttunDeckDropTargets.FromPath(url);
        Same(web, "web", address);
        Require(web.Image == null && web.Title == "즐겨찾기");
        foreach (var body in new[] { "[InternetShortcut]\nURL=file:///C:/test", "[other]\nURL=" + address,
            "[InternetShortcut]\nURL=" + address + "\nURL=" + address, new string('x', 33000) })
        { File.WriteAllText(url, body); Reject(() => GeuttunDeckDropTargets.FromPath(url)); }
        Reject(() => GeuttunDeckDropTargets.FromPath(argLink));
        Reject(() => GeuttunDeckDropTargets.FromText("https://u:p@example.invalid/"));
        Reject(() => GeuttunDeckDropTargets.FromText("\"" + app + "\" --unused"));
        Reject(() => GeuttunDeckDropTargets.FromText("https://example.invalid/\nF8"));
        Reject(() => GeuttunDeckDropTargets.FromPath(@"\\unavailable.invalid\share\report.txt"));
        Reject(() => GeuttunDeckDropTargets.FromPath(@"C:\fixture\NUL.txt"));
        Reject(() => GeuttunDeckDropTargets.FromPath(doc + ":stream.txt"));
        foreach (var end in new[] { ".ps1", ".cmd", ".bat", ".vbs", ".hta", ".reg", ".docm", ".msi", ".js", ".scr" })
        {
            var path = Path.Combine(root, "plain" + end); File.WriteAllText(path, "fixture");
            Require(!GeuttunDeckDropTargets.IsFileShape(path) && !GeuttunDeckLauncher.CanUseTarget("file", path));
            Same(GeuttunDeckDropTargets.FromPath(path), "reveal", path);
        }
        foreach (var ext in new[] { ".txt", ".pdf", ".docx", ".jpg", ".flac", ".mp4", ".blend", ".fixturedata", ".lnk" })
            Require(GeuttunDeckDropTargets.IsFileShape(Path.Combine(root, "absent" + ext)));
        Require(!GeuttunDeckLauncher.CanUseTarget("file", appLink) && !GeuttunDeckLauncher.CanUseTarget("app", docLink) &&
            WindowsLaunchTarget.Resolve(doc) == null && WindowsLaunchTarget.Resolve(docLink) == null);
        var reparse = Path.Combine(root, "symbolic.txt");
        try { File.CreateSymbolicLink(reparse, doc); Reject(() => GeuttunDeckDropTargets.FromPath(reparse)); }
        catch (Exception e) when (e is UnauthorizedAccessException || e is IOException && (e.HResult & 0xffff) == 1314)
        { /* A standard Windows runner may lack SeCreateSymbolicLinkPrivilege. */ }
        finally { if (File.Exists(reparse)) File.Delete(reparse); }
        var computer = MakeLink(root, "내 PC", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:MyComputerFolder");
        Same(GeuttunDeckDropTargets.FromPath(computer), "folder", computer);
        var known = WindowsLaunchTarget.ResolveDeckPath(computer)!;
        Require(known.ComputerFolder && known.StartInfo().ArgumentList.SequenceEqual(["shell:MyComputerFolder"]));
        if (WindowsLaunchTarget.Resolve(@"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel") != null)
        {
            var nativeApp = MakeLink(root, "로컬 앱", known.Executable,
                @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel");
            Same(GeuttunDeckDropTargets.FromPath(nativeApp), "app", nativeApp);
            Require(WindowsLaunchTarget.ResolveDeckPath(nativeApp) is { Packaged: true, Arguments: null });
        }

        // Observe the actual request built for the installed .txt association without opening any user's app.
        var screen = new WindowsLaunchMonitor.Display(new string('a', 32), "fixture", "시험 화면", 1, true);
        int placed = 0, ordinary = 0;
        var monitored = new WindowsLaunchMonitor(() => [screen], place: (request, target, current) =>
        {
            Require(request.UseShellExecute && request.Verb == "open" && request.FileName == doc && request.Arguments.Length == 0 &&
                request.ArgumentList.Count == 0 && target.Id == screen.Id && current());
            // During the dispatch the verified document may be opened by its viewer, but not renamed to a different target.
            bool pinned = false;
            try { File.Move(doc, doc + ".renamed"); File.Move(doc + ".renamed", doc); }
            catch (IOException) { pinned = true; }
            Require(pinned); placed++; return Task.FromResult(true);
        });
        var launcher = new GeuttunDeckLauncher(monitored, _ => ordinary++);
        var fileKey = GeuttunDeckDropTargets.FromPath(docLink);
        var result = await launcher.RunAsync(fileKey, screen.Id, 0, () => true);
        if (WindowsLaunchTarget.DocumentOpenProblem(doc) == null) { if (!result.StartsWith("✓ ") || placed != 1) throw new InvalidOperationException($"Expected the verified file dispatch. {result}, placed={placed}"); }
        else Require(result.StartsWith("! ") && placed == 0); // Windows image without any eligible .txt registration.
        Require(ordinary == 0);
        using (File.Open(doc, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Require(!GeuttunDeckLauncher.CanUseTarget("file", docLink));
            var locked = await launcher.RunAsync(fileKey, null, 0, () => true);
            Require(locked.StartsWith("! ") && locked.Contains("잠겨"));
        }
        if (WindowsLaunchTarget.DocumentOpenProblem(doc) == null)
        {
            bool changed = false;
            var reroute = new GeuttunDeckLauncher(new WindowsLaunchMonitor(() =>
            {
                if (!changed) { changed = true; MakeLink(root, "회의", second); } return [screen];
            }, place: (_, _, _) => throw new Exception("A replacement target was opened.")), _ => throw new Exception("Unexpected fallback."));
            Require((await reroute.RunAsync(fileKey, null, 0, () => true)).Contains("대상이 바뀌었습니다"));
        }
        var instant = DateTime.UtcNow;
        Require(!WindowsLaunchMonitor.NewDocumentProcess(instant, null) && !WindowsLaunchMonitor.NewDocumentProcess(instant, instant.AddSeconds(-1)) &&
            WindowsLaunchMonitor.NewDocumentProcess(instant, instant.AddMilliseconds(20)));
        Console.WriteLine("PASS local file, app, folder, HTTP(S) links, Windows shortcuts, keyboard chords, locks, identities and one verified document dispatch.");
    }

    private static string MakeLink(string directory, string name, string target, string args = "")
    {
        var path = Path.Combine(directory, name + ".lnk");
        // Use the same Unicode shell interfaces as Explorer. WScript.Shell can reject Korean fixture
        // names on Windows hosts with a different system code page, before the app opens the shortcut.
        Marshal.ThrowExceptionForHR(SHParseDisplayName(target, 0, out var pidl, 0, out _));
        try
        {
            var link = new FixtureShellLink();
            try
            {
                var item = (IFixtureShellLinkW)link;
                item.SetIdList(pidl);
                if (args.Length > 0) item.SetArguments(args);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
        return path;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class FixtureShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFixtureShellLinkW
    {
        void GetPath(nint path, int length, nint data, uint flags);
        void GetIdList(out nint pidl);
        void SetIdList(nint pidl);
        void GetDescription(nint text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);
        void GetWorkingDirectory(nint path, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments(nint text, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string name, nint context, out nint pidl, uint attributes, out uint outputAttributes);

    private static void Require(bool ok, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    { if (!ok) throw new Exception($"XL drop check failed at line {line}."); }
    private static void Reject(Action action)
    { try { action(); } catch (ArgumentException e) when (e.Message.Length > 5) { return; } throw new InvalidOperationException("Expected a specific refusal."); }
}
