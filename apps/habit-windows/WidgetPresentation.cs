using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ProPig.Habits;

internal sealed record WidgetPart(string Key, string Label);

internal static class WidgetPresentation
{
    internal const string Toolbar = "toolbar";
    internal const string CustomSystemView = "내 설정";
    internal const string FullSystemView = "전체 정보";
    internal static readonly int[] Scales = [85, 100, 115, 125];
    internal static int ValidScale(int value) => value is >= 25 and <= 400 ? value : 100;

    internal static Grid WithInputFocusOutline(TextBox input)
    {
        var frame = new Grid { Margin = input.Margin };
        input.Margin = new Thickness(0);
        input.SetResourceReference(Control.ForegroundProperty, "HabitText");
        input.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushChromeControlFill");
        input.SetResourceReference(Control.BorderBrushProperty, "HabitControlLine");
        input.SetResourceReference(TextBox.CaretBrushProperty, "HabitText");
        var outline = new Border { Margin = new Thickness(0), CornerRadius = new CornerRadius(2) };
        outline.SetResourceReference(FrameworkElement.StyleProperty, "WidgetFocusOutline");
        outline.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(UIElement.IsKeyboardFocused))
            { Source = input, Converter = new BooleanToVisibilityConverter() });
        frame.Children.Add(input);
        frame.Children.Add(outline);
        return frame;
    }

    internal static readonly double[] CalendarHeights = [490, 623, 632];
    // Only the supplied sizes follow the calendar. Never guess at a user's custom rectangle.
    internal static Size? ClockDisclosureSize(Size current, bool expanded)
    {
        var sizes = Sizes(WidgetEntry.ForSurface(DesktopSurface.Clock));
        for (var i = 0; i < sizes.Length; i++)
        {
            var preset = sizes[i].Size;
            if (Math.Abs(current.Width - preset.Width) <= 1 &&
                Math.Abs(current.Height - (expanded ? preset.Height : CalendarHeights[i])) <= 1)
                return expanded ? new Size(preset.Width, CalendarHeights[i]) : preset;
        }
        return null;
    }
    internal static Size DefaultSize(WidgetEntry entry) => entry.Id switch
    {
        "memo" or "memo-note" => new(338, 418),
        "todo" => new(330, 430),
        "clock" => new(414, 316),
        "calculator" => new(292, 300),
        "system" => new(344, 462),
        "geuttun-xl" => new(818, 528),
        "quick-launcher" => ProPigWindow.LauncherBaseSize(),
        "market" => new(560, 560),
        _ when entry.UsesMenuPage => new(690, 565),
        _ => new(332, 430)
    };

    internal static (string Label, Size Size)[] Sizes(WidgetEntry entry)
    {
        Size small = entry.Id switch
        {
            "clock" => new(340, 308),
            "calculator" => new(240, 230),
            "geuttun-xl" => new(578, 374),
            "quick-launcher" => ProPigWindow.LauncherBaseSize(.85),
            _ => new(288, 324)
        };
        return [("작게", small), ("기본", DefaultSize(entry)), ("넓게", WideSize(entry))];
    }

    internal static Size FitSize(WidgetEntry entry, Size requested, Size work)
    {
        if (entry.Surface == DesktopSurface.QuickLauncher)
        {
            var baseline=ProPigWindow.LauncherBaseSize();
            double w=requested.Width / baseline.Width, h=requested.Height / baseline.Height;
            bool preset=double.IsFinite(w) && double.IsFinite(h) && w is >= .49 and <= 3.01 && Math.Abs(w-h)<.06;
            return ProPigWindow.FitLauncherRectangle(preset ? requested : baseline,work);
        }
        if (!GeuttunDeckRoutes.IsDeck(entry.Surface))
            return new(Math.Min(requested.Width, work.Width), Math.Min(requested.Height, work.Height));
        var scale = Math.Min(1, Math.Min(work.Width / requested.Width, work.Height / requested.Height));
        return new(requested.Width * scale, requested.Height * scale);
    }

    private static Size WideSize(WidgetEntry entry) => entry.Id switch
    {
        "calculator" => new(690, 565),
        "clock" => new(560, 320),
        "system" => new(520, 510),
        "geuttun-xl" => new(1019, 657),
        "quick-launcher" => ProPigWindow.LauncherBaseSize(1.3),
        "market" => new(900, 680),
        _ when entry.IsFullScreenTool => new(900, 680),
        _ => new(510, 570),
    };

    // Only registered parts take effect. Layout files from older or newer versions remain readable.
    internal static WidgetPart[] Parts(string id) => id switch
    {
        "memo" => [new("memo-body", "본문 미리보기"), new("memo-checklist", "체크리스트 진행률"), new("memo-pin", "목록에서 메모 고정 버튼 표시")],
        "memo-note" => [new("memo-editor-color", "메모 색상 선택"), new("memo-editor-status", "저장 상태")],
        "todo" => [new("todo-date", "오늘 날짜"), new("todo-completed", "완료한 할 일"), new("todo-anytime", "상시 할 일"), new("todo-details", "할 일 목록에 시간·분류 표시")],
        "system" => [new("motherboard", "메인보드"), new("memory", "메모리"), new("memory-details", "RAM 종류·용량·속도"),
            new("thermal-cards", "CPU·GPU 온도 카드"), new("cpu", "CPU"), new("gpu", "GPU"),
            new("commit", "커밋 메모리"),
            new("operating-system", "Windows 정보"), new("disks", "드라이브 용량"),
            new("network", "네트워크 사용량"), new("speed-test", "인터넷 속도 측정"), new("sensors", "센서 출처와 측정 시각")],
        "clock" => [new("date", "날짜"), new("weather", "현재 날씨"), new("forecast", "7일 예보"),
            new("weekends", "주말"), new("adjacent-dates", "이전·다음 달 날짜")],
        "usage" => [new("history", "7일 토큰 사용량"), new("credits", "Codex 초기화권")],
        "geuttun-xl" => [new("key-labels", "키 이름"), new("page-name", "페이지 이름")],
        "quick-launcher" => [new("drop-hint", "드롭 안내 문구")],
        "market" => [new("indices", "관심 종목의 코스피·코스닥 지수"), new("search", "관심 종목의 종목 검색"), new("chart", "관심 종목의 전체 차트")],
        "dashboard" => [new("date", "오늘 날짜"), new("progress", "오늘 루틴 진행률")],
        "store" => [new("summary", "앱 요약"), new("description", "앱 상세 설명")],
        "memo-workspace" => [new("metadata", "목록의 날짜·태그·상태")],
        "sticky-notes" => [new("counts", "메모 개수"), new("shortcut", "단축키 안내")],
        "todo-planner" => [new("summary", "현재 보기 요약"), new("progress", "완료율 막대")],
        "habit-daily" => [new("metadata", "기록 방식과 목표")],
        "calculator" => [new("result", "마지막 계산 결과")],
        "bookmarks" => [new("view-switch", "목록·카드 보기 전환")],
        "guide" => [new("mobile", "휴대폰 위젯 안내"), new("features", "위젯과 연결 기능")],
        _ => []
    };

    // Presets change only system content. Window size, scale and toolbar have their own controls.
    internal static readonly (string Label, string[] Visible)[] SystemViews =
    [
        ("하드웨어 요약", ["motherboard", "memory", "memory-details", "thermal-cards", "cpu"]),
        ("레인미터", ["thermal-cards", "cpu", "gpu", "memory", "commit", "disks"]),
        ("성능 중심", ["cpu", "gpu", "memory", "network"]),
        ("저장 공간·통신", ["disks", "network", "speed-test"]),
        (FullSystemView, Parts("system").Select(part => part.Key).ToArray()),
    ];

    internal static string SelectedSystemView(DesktopWidgetPlacement placement)
    {
        if (placement.UsesCustomSystemView) return CustomSystemView;
        var parts = Parts("system");
        return SystemViews.FirstOrDefault(view => parts.All(part =>
            placement.IsVisible(part.Key) == view.Visible.Contains(part.Key))).Label ?? CustomSystemView;
    }

    internal static bool HasCustomSystemView(DesktopWidgetPlacement placement) =>
        placement.CustomSystemHiddenParts != null || SelectedSystemView(placement) == CustomSystemView;

    private static HashSet<string> HiddenSystemParts(DesktopWidgetPlacement placement) =>
        Parts("system").Where(part => !placement.IsVisible(part.Key)).Select(part => part.Key).ToHashSet();

    internal static void SetCustomSystemPart(DesktopWidgetPlacement placement, string part, bool visible)
    {
        placement.SetVisible(part, visible);
        placement.CustomSystemHiddenParts = HiddenSystemParts(placement);
        placement.UsesCustomSystemView = true;
    }

    internal static void ApplySystemView(DesktopWidgetPlacement placement, string label)
    {
        // Layouts saved before presets remembered their active hand-picked parts only.
        if (placement.CustomSystemHiddenParts == null && SelectedSystemView(placement) == CustomSystemView)
            placement.CustomSystemHiddenParts = HiddenSystemParts(placement);

        if (label == CustomSystemView)
        {
            if (placement.CustomSystemHiddenParts is not { } hidden) return;
            foreach (var part in Parts("system")) placement.SetVisible(part.Key, !hidden.Contains(part.Key));
            placement.UsesCustomSystemView = true;
            return;
        }

        var visible = SystemViews.Single(view => view.Label == label).Visible;
        foreach (var part in Parts("system")) placement.SetVisible(part.Key, visible.Contains(part.Key));
        placement.UsesCustomSystemView = false;
    }

    internal static string WebScript(WidgetEntry entry, DesktopWidgetPlacement placement, bool backdrop = false)
    {
        var hidden = Parts(entry.Id).Where(part => !placement.IsVisible(part.Key)).Select(part => part.Key).ToArray();
        var rules = string.Join("\n", hidden.Select(key => $"[data-widget-part=\"{key}\"]{{display:none!important}}"));
        return $$"""
            (() => {
                const root = document.documentElement;
                if (!root || !document.head) return;
                root.dataset.desktopWidget = {{JsonSerializer.Serialize(entry.Id)}};
                root.dataset.widgetBackdrop = {{JsonSerializer.Serialize(backdrop ? "material" : "solid")}};
                root.dataset.widgetHidden = {{JsonSerializer.Serialize(string.Join(" ", hidden))}};
                let style = document.getElementById('geuttun-widget-presentation');
                if (!style) {
                    style = document.createElement('style');
                    style.id = 'geuttun-widget-presentation';
                    document.head.appendChild(style);
                }
                style.textContent = {{JsonSerializer.Serialize(rules)}};
            })();
            """;
    }
}
