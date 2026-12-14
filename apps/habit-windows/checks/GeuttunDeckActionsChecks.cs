using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

// The action table, plus the two actions added with it: profile switch and playback/volume keys.
internal static class GeuttunDeckActionsChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-actions"])
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-actions-child");
        else if (args is ["--xl-actions-child"])
            DesktopLayerChecks.RunSta(Run);
        else return false;
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "격리된 Windows 데스크톱에서 검사합니다.");
        var root = Directory.CreateTempSubdirectory("xl-actions-");
        try
        {
            Table();
            Storage(Path.Combine(root.FullName, "storage"));
            Transfer(Path.Combine(root.FullName, "transfer"));
            View(Path.Combine(root.FullName, "view"));
        }
        finally { try { root.Delete(recursive: true); } catch (IOException) { } }
    }

    private static void Table()
    {
        var actions = GeuttunDeckActions.All;
        Check(actions.Select(action => action.Id).Distinct().Count() == actions.Count && actions[^1].Id == "none",
            "동작 ID는 겹치지 않고 모르는 동작은 ‘동작 없음’으로 표시합니다.");
        foreach (var action in actions)
        {
            Check(action.Name.Length > 0 && action.Group.Length > 0 && action.Example.Length > 0, action.Id + ": 목록에 보일 설명이 있습니다.");
            Check(!action.NeedsTarget || !action.Accepts("") && GeuttunDeckKeyLogic.TargetHint(action.Id, "") == action.MissingHint,
                action.Id + ": 대상이 비면 실행하지 않고 안내합니다.");
            Check(action.TargetCaption == null || action.NeedsTarget, action.Id + ": 대상 칸은 대상이 필요한 동작에만 보입니다.");
            Check(action.FileVersion <= GeuttunDeckStore.ProfileAndMediaVersion, action.Id + ": 파일 버전이 지원 범위 안에 있습니다.");
        }
        Check(!GeuttunDeckStore.ValidAction("made-up", "") && !GeuttunDeckStore.ValidAction("sequence", "") &&
            !GeuttunDeckStore.ValidAction("media", "volume") && GeuttunDeckStore.ValidAction("media", "volume-up") &&
            !GeuttunDeckStore.ValidAction("profile", "../x"), "모르는 동작과 대상은 저장하지 않습니다.");
        Check(GeuttunDeckMedia.Run("made-up", () => true).StartsWith('!') &&
            GeuttunDeckMedia.Run("next", () => false).StartsWith('!'), "모르는 항목이나 바뀐 키는 Windows에 보내지 않습니다.");
        var deck = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        Check(deck is { Id: "geuttun-xl", Label: "그뚠뎃", WindowName: "그뚠xl" } &&
            WidgetEntry.Listed.Where(entry => entry != deck).All(entry => entry.WindowName == entry.Label),
            "화면 이름만 그뚠뎃으로 바꾸고 저장 ID와 작업 환경 복원이 찾는 창 제목은 유지합니다.");
        Console.WriteLine("PASS 그뚠뎃 동작 정의: 고유 ID, 대상 안내, 파일 버전과 알 수 없는 동작 거부");
    }

    private static GeuttunDeckKey ProfileKey(string id, string title = "작업으로") => new(title, "profile", id, "#A78BFA", "folder");

    private static void Storage(string directory)
    {
        Directory.CreateDirectory(directory);
        var sent = new List<string>();
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL)
            { ControlMedia = (id, current) => { Check(current(), "현재 키만 보냅니다."); sent.Add(id); return "✓ " + id; } };
        int Version() => JsonNode.Parse(File.ReadAllText(store.FilePath))!["Version"]!.GetValue<int>();
        string Run(int slot) => store.RunAsync(store.Read().ActivePageId, slot, () => true, _ => throw new InvalidOperationException(),
            store.Read().Pages.Single(p => p.Id == store.Read().ActivePageId).Keys[slot], new GeuttunDeckLauncher(start: _ => throw new InvalidOperationException()), 0).GetAwaiter().GetResult();

        var home = store.ActiveProfile(store.Read());
        var work = store.ActiveProfile(store.AddProfile("작업"));
        store.SelectProfile(home);
        var page = store.Read().ActivePageId;
        store.SetKey(page, 0, new("그뚠 런처", "widget", "quick-launcher", "#335577", "note"));
        var before = Version();
        Check(before < GeuttunDeckStore.ProfileAndMediaVersion, "새 동작이 없는 배치는 이전 앱도 열 수 있는 버전을 유지합니다.");

        store.SetKey(page, 1, ProfileKey(work));
        Check(Version() == GeuttunDeckStore.ProfileAndMediaVersion, "프로필 전환 키를 저장하면 파일 버전 10이 됩니다.");
        Check(Run(1) == "✓ ‘작업’ 프로필로 바꿨습니다." && store.ActiveProfile(store.Read()) == work, "키를 누르면 프로필을 전환합니다.");
        var workPage = store.Read().ActivePageId;
        store.SetKey(workPage, 0, ProfileKey(home, "홈으로"));
        store.SetKey(workPage, 1, ProfileKey(work, "그대로"));
        Check(Run(1).StartsWith("✓ 이미", StringComparison.Ordinal) && store.ActiveProfile(store.Read()) == work, "현재 프로필 키는 배치를 바꾸지 않습니다.");
        Check(Run(0).StartsWith('✓') && store.ActiveProfile(store.Read()) == home && store.Read().ActivePageId == page, "돌아오면 마지막 페이지를 엽니다.");

        // A file that claims an older version must not smuggle in an action older apps cannot read.
        var saved = File.ReadAllText(store.FilePath);
        var forged = JsonNode.Parse(saved)!;
        forged["Version"] = GeuttunDeckStore.LinkedGroupVersion;
        File.WriteAllText(store.FilePath, forged.ToJsonString());
        Reject(() => new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL).Read(), "버전 9라고 적힌 파일의 새 동작을 거부합니다.");
        File.WriteAllText(store.FilePath, saved);

        store.RemoveProfile(work);
        Check(Run(1).StartsWith("! 연결한 프로필이 없습니다", StringComparison.Ordinal) && store.ActiveProfile(store.Read()) == home,
            "삭제한 프로필 키는 이유를 알리고 배치를 유지합니다.");

        foreach (var media in GeuttunDeckMedia.All)
        {
            store.SetKey(page, 2, media.ToKey());
            Check(Run(2) == "✓ " + media.Id && sent[^1] == media.Id, "재생·음량 키가 선택한 항목을 보냅니다.");
        }
        store.SetKey(page, 3, new("재생 후 메모", "sequence", "", "#75BCFF", "music", Hold: new("media", "volume-down"),
            Steps: new([new("media", "play-pause"), new("widget", "quick-launcher", 100)])));
        Check(Version() == GeuttunDeckStore.ProfileAndMediaVersion, "연속 동작과 길게 누르기에도 재생·음량을 쓸 수 있습니다.");
        Reject(() => store.SetKey(page, 4, new("긴 키", "widget", "quick-launcher", "#335577", "note", Hold: new("profile", home))),
            "프로필 전환은 기본 동작에만 지정합니다.");
        Console.WriteLine("PASS 그뚠뎃 프로필 전환·재생·음량 저장: 버전 10, 전환과 복귀, 삭제된 프로필, 연속 동작과 이전 버전 위조 거부");
    }

    private static void Transfer(string directory)
    {
        Directory.CreateDirectory(directory);
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL);
        var home = store.ActiveProfile(store.Read());
        var page = store.Read().ActivePageId;
        var path = Path.Combine(directory, "export.geuttun-xl.json");
        int Version() => JsonNode.Parse(File.ReadAllText(path))!["Version"]!.GetValue<int>();

        store.SetKey(page, 0, ProfileKey(home));
        GeuttunDeckTransfer.Write(path, store, () => true);
        Check(!File.ReadAllText(path).Contains("\"profile\"", StringComparison.Ordinal) && Version() < 7 &&
            GeuttunDeckTransfer.Read(path).Pages[0].Keys[0] is { Action: "none", Target: "", Title: "작업으로" },
            "내보낸 파일에는 이 PC의 프로필 ID를 남기지 않습니다.");
        store.SetKey(page, 1, GeuttunDeckMedia.Find("next")!.ToKey());
        GeuttunDeckTransfer.Write(path, store, () => true);
        Check(Version() == 7 && GeuttunDeckTransfer.Read(path).Pages[0].Keys[1] is { Action: "media", Target: "next" },
            "재생·음량 키는 내보내기 버전 7로 그대로 옮깁니다.");
        Console.WriteLine("PASS 그뚠뎃 프로필 전환·재생·음량 내보내기: 프로필 연결 해제, 재생 키 유지와 버전 7");
    }

    private static void View(string directory)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        Directory.CreateDirectory(directory);
        var sent = new List<string>();
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL)
            { ControlMedia = (id, _) => { sent.Add(id); return "✓ " + GeuttunDeckMedia.Find(id)!.Name; } };
        var home = store.ActiveProfile(store.Read());
        var work = store.ActiveProfile(store.AddProfile("영상 작업"));
        var workPage = store.Read().ActivePageId;
        store.SetKey(workPage, 0, ProfileKey(home, "홈으로"));
        store.SelectProfile(home);
        var page = store.AddPage("소리").ActivePageId;
        for (int i = 0; i < GeuttunDeckMedia.All.Count; i++) store.SetKey(page, i, GeuttunDeckMedia.All[i].ToKey());
        store.SetKey(page, 8, ProfileKey(work, "영상 작업"));
        store.SetKey(page, 9, ProfileKey("deleted-profile", "사라진 프로필"));
        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException("위젯을 열지 않습니다."),
            new GeuttunDeckLauncher(start: _ => throw new InvalidOperationException("프로그램을 실행하지 않습니다.")));
        var window = new ProPigWindow("그뚠뎃 동작 검사", 1180, 640, "그뚠뎃")
            { Content = view, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            Pump();
            var grid = (UniformGrid)view.FindName("Keys");
            var feedback = (TextBlock)view.FindName("Feedback");
            Button Slot(int slot) => (Button)grid.Children[slot];
            bool Shows(int slot, string glyph) => Visuals<TextBlock>(Slot(slot)).Any(text => text.Text == glyph);
            for (int i = 0; i < GeuttunDeckMedia.All.Count; i++)
                Check(Shows(i, GeuttunDeckMedia.All[i].Glyph), "재생·음량 키는 하는 일을 그림으로 보여 줍니다.");
            Check(AutomationProperties.GetName(Slot(9)).Contains("연결 끊김", StringComparison.Ordinal) &&
                !AutomationProperties.GetName(Slot(8)).Contains("연결 끊김", StringComparison.Ordinal), "삭제된 프로필 키만 연결 끊김으로 표시합니다.");
            GeuttunDeckEditorFlowChecks.Capture(view, "deck-actions-run.png");

            Press(Slot(3));
            Until(() => sent.SequenceEqual(["volume-up"]) && feedback.Text == "✓ 음량 올리기", "음량 키를 누르면 한 번만 보냅니다.");
            Press(Slot(8));
            Until(() => store.ActiveProfile(store.Read()) == work && AutomationProperties.GetName(Slot(0)).Contains("홈으로", StringComparison.Ordinal),
                "프로필 키를 누르면 화면도 새 프로필로 바뀝니다.");
            Check(feedback.Text == "✓ ‘영상 작업’ 프로필로 바꿨습니다.", "전환한 프로필 이름을 알립니다.");
            Press(Slot(0));
            Until(() => store.ActiveProfile(store.Read()) == home && Shows(0, GeuttunDeckMedia.All[0].Glyph), "다시 누르면 원래 화면으로 돌아옵니다.");

            Press((Button)view.FindName("Edit"));
            Pump();
            var panel = (GroupBox)view.FindName("InspectorHost");
            ComboBox? Picker(string name) => Visuals<ComboBox>(panel).SingleOrDefault(box => box.IsVisible && AutomationProperties.GetName(box) == name);
            Press(Slot(8));
            Until(() => Picker("전환할 프로필") is { Items.Count: 3 }, "편집 패널에서 프로필을 이름으로 고릅니다.");
            GeuttunDeckEditorFlowChecks.Capture(view, "deck-actions-edit-profile.png");
            Press(Slot(9));
            Until(() => Picker("전환할 프로필") is { Items.Count: 4, SelectedIndex: 1 }, "삭제된 프로필 연결을 지우지 않고 다시 고르게 합니다.");
            Check(store.Read().Pages.Single(p => p.Id == page).Keys[9].Target == "deleted-profile", "열어 보기만 해서는 연결이 바뀌지 않습니다.");
            var choices = Picker("전환할 프로필")!;
            choices.SelectedIndex = 3;
            Until(() => store.Read().Pages.Single(p => p.Id == page).Keys[9].Target == work, "새로 고른 프로필을 자동으로 저장합니다.");
            Press(Slot(0));
            Until(() => Picker("재생·음량 항목") is { Items.Count: 6 }, "편집 패널에서 재생·음량 항목을 고릅니다.");
            Picker("재생·음량 항목")!.SelectedIndex = 2;
            Until(() => store.Read().Pages.Single(p => p.Id == page).Keys[0] is { Target: "next", Title: "다음 곡" },
                "항목을 바꾸면 기본 이름도 함께 바뀝니다.");
            GeuttunDeckEditorFlowChecks.Capture(view, "deck-actions-edit-media.png");
            Console.WriteLine("PASS 그뚠뎃 프로필 전환·재생·음량 화면: 그림, 연결 끊김, 실행과 화면 전환, 편집 패널 선택과 자동 저장");
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }
    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Until(Func<bool> ready, string message)
    {
        var end = DateTime.UtcNow.AddSeconds(3);
        while (!ready() && DateTime.UtcNow < end) { Pump(); Thread.Sleep(10); }
        Check(ready(), message);
    }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException) { return; }
        throw new InvalidOperationException(message);
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
