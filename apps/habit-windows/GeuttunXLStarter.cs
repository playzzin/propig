using System.IO;

namespace ProPig.Habits;

internal static class GeuttunXLStarter
{
    internal const string Name = "빠른 작업";
    private const string Window = "#254963", Input = "#354869", Local = "#225248", Web = "#23586A";
    private const string Studio = "#573D67", Navigation = "#34434A", Layout = "#285243", Lock = "#71452D";

    internal static GeuttunDeckState Add(GeuttunDeckStore store)
    {
        // Row-major, 0–31. Empty cells are available to the owner. The bottom row is the same on every page.
        GeuttunDeckKey Hot(string title, string chord, string color, string icon) => new(title, "hotkey", chord, color, icon);
        var windows = new GeuttunDeckPage("windows", "Windows", new()
        {
            [0] = Hot("화면 캡처", "Win+Shift+S", Window, "grid"), [1] = Hot("녹화 영역", "Win+Shift+R", Window, "grid"),
            [3] = Hot("작업 보기", "Win+Tab", Window, "app"), [4] = Hot("창 정렬", "Win+Z", Window, "grid"),
            [6] = Hot("탐색기", "Win+E", Window, "folder"), [7] = Hot("작업 관리자", "Ctrl+Shift+Esc", Window, "chart"),
            [8] = Hot("클립보드", "Win+V", Input, "note"), [9] = Hot("이모지", "Win+.", Input, "star"),
            [10] = Hot("음성 입력", "Win+H", Input, "music"),
            [12] = Hot("검색", "Win+S", Window, "app"), [13] = Hot("빠른 설정", "Win+A", Window, "grid"),
            [14] = Hot("실행 창", "Win+R", Window, "app"), [15] = Hot("PC 잠금", "PC 잠금 (Win+L)", Lock, "app"),
            [21] = new(WidgetEntry.QuickLauncher.Label, "widget", WidgetEntry.QuickLauncher.Id, Local, "app")
        });
        // Do not assume optional Windows components exist. Never start an app while creating the profile.
        foreach (var (slot, exe, title, icon) in new[] { (16, "notepad.exe", "메모장", "note"),
            (17, "calc.exe", "계산기", "grid"), (18, "mspaint.exe", "그림판", "star") })
        {
            var path = Path.Combine(Environment.SystemDirectory, exe);
            if (GeuttunDeckLauncher.CanUseTarget("app", path)) windows.Keys[slot] = new(title, "app", path, Local, icon);
        }
        var browser = new GeuttunDeckPage("browser", "브라우저", new()
        {
            [0] = Hot("한 화면 위", "Page Up", Web, "globe"), [8] = Hot("한 화면 아래", "Page Down", Web, "globe"),
            [2] = Hot("새로고침", "Ctrl+R", Web, "globe"),
            [4] = Hot("Enter", "Enter", Web, "app"), [5] = Hot("Esc", "Esc", Web, "app")
        });
        var obs = new GeuttunDeckPage("obs", "OBS", new());
        for (int i = 0; i < 8; i++)
        {
            int n = i + 1, slot = (i / 4) * 8 + i % 4;
            // The user assigns meanings in OBS. Recording, streaming and scene changes have no assumed defaults here.
            obs.Keys[slot] = Hot($"OBS F{n}", $"Ctrl+Alt+Shift+F{n}", Studio, "grid");
        }
        GeuttunDeckPage[] pages = [windows, browser, obs];
        foreach (var page in pages)
        {
            for (var i = 0; i < pages.Length; i++)
                if (page != pages[i]) page.Keys[24 + i] = new(pages[i].Name, "page", pages[i].Id, Navigation, "arrow");
            page.Keys[31] = new("위젯 배치", "layouts", "", Layout, "grid");
        }
        // The store allocates fresh profile/page IDs, remaps page keys, and selects the new profile in one write.
        return store.AddImportedProfile(Name, pages, windows.Id);
    }
}
