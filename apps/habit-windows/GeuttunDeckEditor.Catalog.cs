using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal static partial class GeuttunDeckEditor
{
    private sealed record ActionKind(string Id, string Name, string Group, string Keywords, string Example);
    private static readonly ActionKind[] Catalog =
    [
        new("widget","그뚠뎃 위젯 열기","그뚠뎃","시계 날씨 메모 할 일 달력 시스템","아래에서 열 위젯을 선택하세요."),
        new("launcher-group","실행 그룹 연결","그뚠뎃","그뚠런처 그룹 바로가기 한 번에 실행","런처에서 그룹을 편집하면 이 키에도 반영됩니다."),
        new("layouts","저장한 위젯 배치 열기","그뚠뎃","레이아웃 작업 환경","저장한 위젯 배치 목록을 엽니다."),
        new("web","웹 열기","파일·앱·웹","주소 링크 브라우저 사이트 URL HTTP HTTPS","https://로 시작하는 웹 주소를 입력하세요."),
        new("app","앱 열기","파일·앱·웹","Windows 프로그램 실행 바로가기 exe lnk","이 PC의 앱 또는 Windows 바로가기를 선택하세요."),
        new("file","파일 열기","파일·앱·웹","문서 이미지 사진 자료","연결된 프로그램으로 열 파일을 선택하세요."),
        new("folder","폴더 열기","파일·앱·웹","디렉터리 탐색기","파일 탐색기에서 열 폴더를 선택하세요."),
        new("reveal","파일 위치 열기","파일·앱·웹","디렉터리 탐색기 경로","위치를 볼 파일을 선택하세요."),
        new("hotkey","단축키","키보드","기록 키 조합 Windows 브라우저 OBS Ctrl Alt Shift Win","키보드로 조합을 입력하거나 목록에서 고르세요."),
        new("group","키 폴더","페이지","묶기 모음 페이지","누르면 안쪽 키 화면을 엽니다."),
        new("page","지정한 페이지로 이동","페이지","특정 페이지 전환 이동","이 프로필에서 이동할 페이지를 선택하세요."),
        new("next-page","다음 페이지","페이지","다음으로 넘기기 전환","이 프로필의 다음 페이지로 이동합니다."),
        new("previous-page","이전 페이지","페이지","뒤로 이동 전환","이 프로필의 이전 페이지로 이동합니다."),
        new("audio","음소거 전환","기타","오디오 스피커 마이크 소리 음량 음성 mute","스피커 또는 마이크를 선택하세요."),
        new("sequence","연속 동작","기타","순서 단계 대기 여러 동작","실행할 동작과 대기 시간을 순서대로 정하세요."),
        new("none","동작 없음","기타","미지정 비우기 빈 키","키 이름과 모양을 표시합니다.")
    ];
    private static ActionKind Kind(string id) => Catalog.FirstOrDefault(k=>k.Id==id) ?? Catalog[^1];
    private static readonly (string Id, string Name)[] AudioTargets =
    [
        ("speaker", "스피커 음소거 전환"), ("mic", "마이크 음소거 전환")
    ];

    private static GeuttunDeckKey AudioKey(string target) =>
        new(target == "mic" ? "마이크 음소거" : "스피커 음소거", "audio", target, "#75BCFF", "music");

    internal static string StepName(GeuttunDeckStep step, IReadOnlyList<GeuttunDeckPage> pages)
    {
        var target = step.Action switch
        {
            "widget" => GeuttunDeckStore.WidgetTargets.GetValueOrDefault(step.Target),
            "launcher-group" => "실행 그룹",
            "page" => pages.FirstOrDefault(page => page.Id == step.Target)?.Name,
            "audio" => AudioTargets.FirstOrDefault(choice => choice.Id == step.Target).Name,
            "app" or "file" or "folder" or "reveal" => Path.GetFileName(step.Target.TrimEnd('\\', '/')),
            _ => step.Target
        };
        return string.IsNullOrEmpty(target) ? Kind(step.Action).Name : target;
    }
    private sealed record Pick(string Action, string? Target, string Name, string Group, string Words, bool Quick = false);

    internal static readonly (string Id, string Label, string Glyph)[] QuickActions =
    [
        ("app","앱","\uE71D"), ("folder","폴더","\uE8B7"), ("file","파일","\uE7C3"),
        ("web","링크","\uE71B"), ("hotkey","단축키","\uE765"), ("widget","위젯","\uECA5")
    ];

    internal sealed record CatalogPlacement(GeuttunDeckKey? Key);

    internal static CatalogPlacement? FindCatalogPlacement(GeuttunDeckCatalogDrag.ActionId id, IReadOnlyList<GeuttunDeckPage> pages)
    {
        var kind = Catalog.FirstOrDefault(action => action.Id == id.Action);
        if (kind == null) return null;
        GeuttunDeckKey DefaultKey(string title, string target) =>
            new(title, kind.Id, target, Swatches[0].Color, Symbols[0].Id);

        if (id.Target is not { } target)
        {
            var key = kind.Id is "layouts" or "next-page" or "previous-page" or "none" ? DefaultKey(kind.Name, "") : null;
            return new(key);
        }

        if (kind.Id == "audio")
        {
            var audio = AudioTargets.FirstOrDefault(choice => choice.Id == target);
            return audio.Name == null ? null : new(AudioKey(target));
        }

        var name = kind.Id switch
        {
            "widget" => GeuttunDeckStore.WidgetTargets.GetValueOrDefault(target),
            "page" => pages.FirstOrDefault(page => !page.IsGroup && page.Id == target)?.Name,
            "hotkey" when GeuttunDeckHotkey.Named(target)?.Name == target =>
                GeuttunDeckShortcutField.Presets.FirstOrDefault(preset => preset.Chord == target)?.Title ?? target,
            _ => null
        };
        return name == null ? null : new(DefaultKey(name, target));
    }

    private static ComboBox ActionChoices(string name, string selected, bool step)
    {
        var values = Catalog.Where(kind => (kind.Id != "group" || selected == "group") &&
            (!step || kind.Id == "none" || GeuttunDeckKeyLogic.StepAction(kind.Id)))
            .Select(kind => (kind.Id, kind.Name));
        var combo = Choices(name, values, selected);
        var options = combo.Items.OfType<ComboBoxItem>().ToList();
        combo.Items.Clear();
        foreach (var item in options) item.Uid = Kind((string)item.Tag).Group;
        // Real collection-view groups keep headings out of the selectable action list.
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        label.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        label.SetValue(TextBlock.FontSizeProperty, 11d);
        label.SetValue(FrameworkElement.MarginProperty, new Thickness(6,6,3,1));
        label.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
        combo.GroupStyle.Add(new GroupStyle {HeaderTemplate = new DataTemplate { VisualTree=label }});
        var grouped = new ListCollectionView(options);
        grouped.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FrameworkElement.Uid)));
        combo.ItemsSource = grouped;
        combo.SelectedItem = options.FirstOrDefault(i => Equals(i.Tag, selected)) ?? options[0];
        return combo;
    }

    private static void Choose(ComboBox field, string id) =>
        field.SelectedItem = field.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, id));

    private static TextBox AddSearch(Panel parent, IReadOnlyList<GeuttunDeckPage> pages, Action<Pick> select, Style chip,
        bool includeGroups, Func<string> currentAction, out Action refreshTiles)
    {
        var actions = Catalog.Where(kind => kind.Id != "group" || includeGroups).Select(k => new Pick(k.Id, null, k.Name, k.Group, k.Name+" "+k.Keywords+" "+k.Group)).ToArray();
        var widgets = GeuttunDeckStore.WidgetTargets.Select(kv => new Pick("widget", kv.Key, kv.Value, "위젯 열기",
            kv.Value+" 위젯 그뚠뎃 "+kv.Key)).ToArray();
        var audio = AudioTargets.Select(target => new Pick("audio", target.Id, target.Name, "오디오",
            target.Name + " 오디오 소리 mute")).ToArray();
        var browseRows = actions.Concat(widgets).Concat(audio).ToArray();
        var index = browseRows
            .Concat(pages.Where(page => !page.IsGroup).Select(p => new Pick("page", p.Id, p.Name, "페이지 이동", p.Name+" 페이지 이동")))
            .Concat(GeuttunDeckShortcutField.Presets.Select(preset =>
                new Pick("hotkey", preset.Chord, preset.Title, preset.Group, $"{preset.Title} {preset.Chord} 키보드 단축키")))
            .ToArray();
        var field = Field("동작 또는 대상 검색", "", 80);
        var box = new Grid { Margin = new Thickness(0,0,0,4) };
        box.Children.Add(field);
        var example = new TextBlock { Text = "동작·대상 검색  (시계, 폴더, Ctrl+C 등)", Margin = new Thickness(8,0,5,0),
            VerticalAlignment=VerticalAlignment.Center, IsHitTestVisible=false, TextTrimming=TextTrimming.CharacterEllipsis };
        example.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
        AutomationProperties.SetHelpText(field, "시계, 폴더, Ctrl+C 같은 이름으로 찾을 수 있습니다.");
        box.Children.Add(example); parent.Children.Add(box);
        var buttons = new StackPanel();
        var results = new List<Button>();
        var scroll = new ScrollViewer { Content=buttons, MaxHeight=122, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, Focusable=false, Visibility=Visibility.Collapsed };
        scroll.SetResourceReference(FrameworkElement.StyleProperty, "HabitScrollViewer");
        var note = new TextBlock { FontSize=11, Margin=new Thickness(2,0,0,3),Visibility=Visibility.Collapsed };
        note.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
        AutomationProperties.SetLiveSetting(note,AutomationLiveSetting.Polite);
        parent.Children.Add(note); parent.Children.Add(scroll);
        bool browsing = false;
        var browse = Command("모든 동작 보기", null, secondaryStyle: chip);
        browse.HorizontalAlignment = HorizontalAlignment.Stretch;
        browse.Padding = new Thickness(4, 2, 4, 2);
        browse.Margin = new Thickness(2, 2, 2, 4);
        AutomationProperties.SetAutomationId(browse, "XLBrowseActions");
        parent.Children.Add(browse);
        var tiles = new Dictionary<string, Button>();
        void RefreshTiles()
        {
            foreach (var (id, button) in tiles)
            {
                bool current = currentAction() == id;
                button.SetResourceReference(Control.BackgroundProperty, current ? "GeuttunBrushAccentSoft" : "GeuttunBrushSurfaceRaised");
                button.SetResourceReference(Control.BorderBrushProperty, current ? "HabitMint" : "HabitControlLine");
                AutomationProperties.SetItemStatus(button, current ? "현재 동작" : "");
            }
        }
        refreshTiles = RefreshTiles;
        bool composing = false;
        field.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler((_, _) => composing=true), true);
        field.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent,
            new TextCompositionEventHandler((_, _) => composing=true), true);
        field.AddHandler(TextCompositionManager.TextInputEvent,
            new TextCompositionEventHandler((_, _) => composing=false), true);
        field.LostKeyboardFocus += (_,_)=>composing=false;
        void UseResult(Pick value)
        {
            if (browsing) { browsing = false; Update(); }
            field.Clear();
            select(value);
        }
        void AddResult(Pick row, bool showGroup, UniformGrid? grid = null)
        {
            var button = Command(row.Name + " · " + row.Group, () => UseResult(row), secondaryStyle: chip);
            button.Padding = new Thickness(7, 3, 7, 3);
            button.Margin = new Thickness(0, 1, 3, 1);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var content = new DockPanel();
            if (showGroup)
            {
                var group = new TextBlock { Text = row.Group, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                group.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
                DockPanel.SetDock(group, Dock.Right);
                content.Children.Add(group);
            }
            content.Children.Add(new TextBlock { Text = row.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold });
            button.Content = content;
            AutomationProperties.SetAutomationId(button, "XLActionResult-" + row.Action + "-" + (row.Target ?? "action"));
            AutomationProperties.SetAcceleratorKey(button, "Ctrl+Enter");
            AutomationProperties.SetHelpText(button, "키에 끌어다 놓거나 Ctrl+Enter로 선택한 키에 적용합니다.");
            GeuttunDeckCatalogDrag.Wire(button, new(row.Action, row.Target));
            if (grid == null) buttons.Children.Add(button);
            else
            {
                var item = QuickActions.First(a => a.Id == row.Action);
                var face = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var icon = new TextBlock { Text = item.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,0,0,3) };
                icon.SetResourceReference(TextBlock.ForegroundProperty, "HabitMint");
                face.Children.Add(icon);
                face.Children.Add(new TextBlock { Text = item.Label, FontSize = 11, TextAlignment = TextAlignment.Center });
                button.Content = face;
                button.Padding = new Thickness(1,2,1,2);
                button.Margin = new Thickness(2,1,2,1);
                button.ToolTip = Kind(item.Id).Example + "  ·  다른 키로 끌어 놓기";
                AutomationProperties.SetName(button, item.Label + " 빠른 등록");
                tiles.Add(item.Id, button);
                grid.Children.Add(button);
            }
            results.Add(button);
        }

        void Update()
        {
            var query = field.Text.Trim();
            example.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            buttons.Children.Clear();
            tiles.Clear();
            results.Clear();
            scroll.ScrollToTop();
            bool quick = query.Length == 0 && !browsing;
            browse.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            browse.Content = browsing ? "‹  빠른 등록으로" : "모든 동작 보기  ›";
            AutomationProperties.SetName(browse, browsing ? "빠른 등록으로" : "모든 동작 보기");
            scroll.VerticalScrollBarVisibility = quick ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            scroll.MaxHeight = quick ? double.PositiveInfinity : 122;
            if (query.Length == 0)
            {
                note.Visibility = Visibility.Collapsed;
                scroll.Visibility = Visibility.Visible;
                if (quick)
                {
                    var grid = new UniformGrid { Columns = 3 };
                    AutomationProperties.SetAutomationId(grid, "XLQuickActions");
                    AutomationProperties.SetName(grid, "빠른 등록");
                    buttons.Children.Add(grid);
                    foreach (var item in QuickActions)
                        AddResult(actions.Single(a => a.Action == item.Id) with { Quick = true }, false, grid);
                    RefreshTiles();
                    return;
                }
                foreach (var group in browseRows.GroupBy(row => row.Group))
                {
                    var heading = Label(buttons, group.Key);
                    heading.Margin = new Thickness(2, 3, 0, 1);
                    heading.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
                    foreach (var row in group) AddResult(row, showGroup: false);
                }
                return;
            }
            var tokens = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var matches = index.Where(row => tokens.All(t => row.Words.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
            if (GeuttunDeckHotkey.Named(query) is { } shortcut && matches.All(p => p.Action != "hotkey" || p.Target != shortcut.Name))
                matches.Add(new("hotkey", shortcut.Name, shortcut.Name, "단축키", shortcut.Name));
            foreach (var row in matches.OrderBy(x => x.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 :
                x.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2))
                AddResult(row, showGroup: true);
            note.Visibility = Visibility.Visible;
            scroll.Visibility = matches.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            note.Text = matches.Count == 0 ? "검색 결과가 없습니다. 아래에서 동작을 직접 고를 수 있습니다." : $"검색 결과 {matches.Count}개";
        }

        browse.Click += (_, _) =>
        {
            browsing = !browsing;
            Update();
            if (results.Count > 0) results[0].Focus();
        };
        field.TextChanged += (_, _) => { browsing = false; Update(); };
        field.PreviewKeyDown += (_, e) =>
        {
            if (composing || e.Key == Key.ImeProcessed || Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == Key.Down && results.Count > 0) { results[0].Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                if (!string.IsNullOrWhiteSpace(field.Text) && results.Count > 0)
                    results[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                e.Handled = true;
            }
        };
        buttons.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is not Button focused) return;
            if (tiles.ContainsValue(focused) && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                int next = results.IndexOf(focused) + (e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -3, _ => 3 });
                if (next < 0) field.Focus();
                else if (next < results.Count) results[next].Focus();
                else if (e.Key == Key.Down) browse.Focus();
                e.Handled = true;
            }
            else if (e.Key is Key.Up or Key.Down)
            {
                var at = results.IndexOf(focused) + (e.Key == Key.Up ? -1 : 1);
                if (at < 0) field.Focus();
                else if (at < results.Count) results[at].Focus();
                e.Handled = true;
            }
        };
        Update();
        return field;
    }
}
