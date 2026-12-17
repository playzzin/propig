using System.IO;
using ProPig.Habits;

namespace Geuttun.Verify;

internal static class Sample
{
    internal static void CreateIfMissing(GeuttunDeckStore store)
    {
        // No imports, production profile lookup or repair on startup.
        bool sampleGroups = !File.Exists(store.LinkedLauncher.FilePath);
        if (sampleGroups)
        {
            var launcher = store.LinkedLauncher;
            var state = launcher.Read();
            state = launcher.SetLayout(state.Revision, "square");
            launcher.SaveAppearance(launcher.ReadAppearance() with { ShowNames = true });
            foreach (var (name, target, icon) in new[] { ("작업실","work","folder"), ("아이디어","ideas","star"),
                ("읽을거리","read","note"), ("휴식","rest","music") })
                state = launcher.Add(state.Revision, null, name, [new(name, "web", "https://example.org/" + target) { Icon = icon }]);
            var originalLauncher = state.ActiveProfileId;
            state = launcher.AddProfile(state.Revision, "자유 연습");
            state = launcher.SetLayout(state.Revision, "square");
            foreach (var (name, icon) in new[] { ("사진첩", "grid"), ("음악", "music"), ("자료실", "folder"),
                ("달력", "clock"), ("할 일", "star"), ("메모", "note") })
                state = launcher.Add(state.Revision, null, name,
                    [new(name, "web", $"https://example.org/slot/{state.Groups.Count}") { Icon = icon }]);
            launcher.SelectProfile(state.Revision, originalLauncher);
        }
        if (File.Exists(store.FilePath)) return;
        var initial = store.Read();
        var original = store.ActiveProfile(initial);
        string web = store.AddPage("웹앱").ActivePageId;
        string more = store.AddPage("웹앱 2").ActivePageId;
        var focusProfile = store.AddProfile("집중");
        var focus = store.ActiveProfile(focusProfile);
        store.SetKey(focusProfile.ActivePageId, 0, new("집중 25분", "timer", "25", "#225248", "clock"));
        store.SetKey(focusProfile.ActivePageId, 1, new("시간 재기", "stopwatch", "", "#28516F", "clock"));
        store.SetKey(focusProfile.ActivePageId, 2, new("기본 화면", "profile", original, "#5C4580", "grid"));
        store.SelectProfile(original);
        foreach (var (id, titles) in new[]
        {
            (web, new[] { "일정", "메일", "문서", "드라이브", "지도", "번역" }),
            (more, new[] { "자료실", "쇼핑", "영상", "라디오", "사진", "뉴스" })
        })
        {
            store.SelectPage(id);
            for (int i = 0; i < titles.Length; i++)
                store.SetKey(id, i, new(titles[i], "web", $"https://example.org/{(web == id ? "first" : "next")}/{i}",
                    i % 2 == 0 ? "#225248" : "#28516F", i % 3 == 0 ? "note" : "globe"));
            store.SetKey(id, 30, new("홈", "page", "home", "#225248", "grid"));
            store.SetKey(id, 31, new(id == web ? "웹앱 2" : "웹앱", "page", id == web ? more : web, "#5C4580", "arrow"));
        }
        store.SelectPage("home");
        store.SetKey("home", 1, new("집중 25분", "timer", "25", "#225248", "clock"));
        store.SetKey("home", 2, new("시간 재기", "stopwatch", "", "#28516F", "clock"));
        store.SetKey("home", 3, new("도구", "page", "tools", "#6C4835", "folder"));
        store.SetKey("home", 4, new("웹앱", "page", web, "#28516F", "globe"));
        store.SetKey("home", 5, new("웹앱 2", "page", more, "#5C4580", "globe"));
        store.SetKey("home", 6, new("집중 모드", "profile", focus, "#504477", "star"));
        store.SetKey("home", 7, new("소리", "audio", "speaker", "#28516F", "music"));
        if (sampleGroups)
        {
            int slot = 8;
            foreach (var choice in store.LinkedLauncher.GroupChoices().Where(c => c.Target.StartsWith(QuickLauncherStore.DefaultProfileId + "/", StringComparison.Ordinal)))
            {
                (string color, string symbol) = choice.Name switch
                {
                    "작업실" => ("#315780", "folder"),
                    "아이디어" => ("#724796", "star"),
                    "읽을거리" => ("#285753", "note"),
                    _ => ("#874855", "music")
                };
                store.SetKey("home", slot++, new(choice.Name, "launcher-group", choice.Target, color, symbol));
            }
        }
        GeuttunDeckHistory.For(store.FilePath).Clear();
    }
}
