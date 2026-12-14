using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    internal static bool TryRunXLSettings(string[] args)
    {
        if (args is not ["--xl-widget-settings" or "--xl-widget-settings-child"]) return false;
        try
        {
            if (args[0] == "--xl-widget-settings") DesktopLayerChecks.RunOnFixtureDesktop("--xl-widget-settings-child", 60000);
            else DesktopLayerChecks.RunSta(ExerciseXLSettings);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static void ExerciseXLSettings()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "위젯 탭 검사는 격리된 Windows 데스크톱을 사용합니다.");
        HabitApp.EnablePerMonitorDpi();
        var profile = Directory.CreateTempSubdirectory("xl-widget-setting-");
        var root = profile.FullName;
        try
        {
            var legacy = JsonSerializer.Deserialize<DesktopWidgetPlacement>(
                """{"Window":{"AlwaysOnTop":false,"HideFromTaskbar":true,"LockPosition":false,"OpacityPercent":100,"Backdrop":0},"ScalePercent":115,"HiddenParts":["weather"]}""")!;
            Check(legacy.Window.HideFromTaskbar && legacy.ScalePercent == 115 && legacy.ClockOptions == null &&
                !JsonSerializer.Serialize(legacy).Contains("\"ClockOptions\"", StringComparison.Ordinal),
                "기존 위젯 설정과 기본 시계 표시를 읽고 새 기본 필드는 쓰지 않습니다.");
            Check(GeuttunDeckStore.KnownWidgetTargets.ContainsKey("sticky-notes") &&
                GeuttunDeckRoutes.CurrentId("sticky-notes") == "sticky-notes", "이전 스티커 메모의 저장 ID를 읽을 수 있습니다.");
            var unlocked = new GeuttunDeckStore(root, "xl-sticky-fixture", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            var sticky = new GeuttunDeckKey("스티커 메모", "widget", "sticky-notes", "#355267", "note");
            unlocked.SetKey("home", 17, sticky);
            string? opened = null;
            unlocked.Run("home", 17, () => true, id => opened = id);
            Check(opened == "sticky-notes", "계정의 스티커 메모 키가 기존 위젯 열기 경로를 호출합니다.");

            var layoutStore = new WidgetLayoutStore(root, null);
            layoutStore.ReadOrUpdate(layout => layout.GuestWidgets.UnionWith(["clock", "system"]));
            var store = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            var clockKey = new GeuttunDeckKey("시계 검사", "widget", "clock", "#355267", "clock");
            store.SetKey("home", 16, clockKey);
            var layoutKey = new GeuttunDeckKey("저장한 배치", "layouts", "", "#355267", "grid");
            var state = store.SetKey("home", 17, layoutKey);
            var group = store.CreateGroup(store.ActiveProfile(state), "home",
                new Dictionary<int, GeuttunDeckKey?> { [16] = clockKey, [17] = layoutKey });
            var groupId = group.Pages.Single(page => page.IsGroup).Id;

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
            });
            var controller = new HabitApp(root, (_, _) => throw new InvalidOperationException("검사에서 로그인 세션을 요청했습니다."), widgetCatalog: LegacyWidgetFixtures.Catalog);
            controller.QueueStartupPanel("geuttun-xl");
            controller.Attach(app, startup: true);
            Exception? failure = null;
            app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await WaitFor(() => controller.SessionRestored, "게스트 복원");
                    await ExercisePanel(app, controller, store, layoutStore, root, groupId);
                }
                catch (Exception error) { failure = error; }
                finally { app.Shutdown(); }
            }, DispatcherPriority.ApplicationIdle);
            app.Run();
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        finally { profile.Delete(recursive: true); }
    }

    private static async Task ExercisePanel(Application app, HabitApp controller, GeuttunDeckStore store, WidgetLayoutStore layoutStore, string root, string groupId)
    {
        ProPigWindow? FindWindow(string id) => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window =>
            window.SurfaceName == WidgetEntry.ById(id)?.Label);
        await WaitFor(() => FindWindow("geuttun-xl")?.IsVisible == true && FindWindow("clock")?.IsVisible == true, "그뚠뎃과 시계 열기");
        var xl = FindWindow("geuttun-xl")!;
        var clock = FindWindow("clock")!;
        var view = Visuals<GeuttunDeckView>(xl).Single();
        var slots = (System.Windows.Controls.Primitives.UniformGrid)view.FindName("Keys");
        var slot = (Button)slots.Children[1];
        var panel = (GroupBox)view.FindName("InspectorHost");
        var keyMode = (Button)view.FindName("KeyMode");
        var prefs = new NativeWeatherForecast(root);

        async Task Paint() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        async Task Press(Button control)
        {
            control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, control));
            await Paint();
        }

        T Named<T>(DependencyObject node, string name) where T : FrameworkElement =>
            Visuals<T>(node).Single(item => item.IsVisible && AutomationProperties.GetName(item) == name);
        Button Card(string id) => Visuals<Button>(view).Single(button => AutomationProperties.GetAutomationId(button) == "XLWidget-" + id);
        DesktopWidgetPlacement ClockPlacement() => layoutStore.ReadOrUpdate().Placement("clock");
        async Task Pick(ComboBox field, string label)
        {
            field.SelectedItem = field.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Content, label));
            await Paint();
        }

        Check(xl.Title == "그뚠뎃 그뚠xl 위젯" && xl.SurfaceName == "그뚠뎃", "장치용 XL 제목을 유지합니다.");
        view.OpenEditor();
        await Press((Button)slots.Children[16]);
        await Press(Named<Button>(panel, "키 폴더 열어 편집"));
        await Press(slot);
        var nameField = Named<TextBox>(panel, "키 이름");
        nameField.Text = "시계 검사 편집";
        Check(view.FlushInspectorEdit(), "키 이력을 만듭니다.");
        var groupFile = File.ReadAllBytes(store.FilePath);
        await Press(Named<Button>(panel, "이 위젯 설정 →"));
        Check(view.InWidgetSettings && ((FrameworkElement)view.FindName("GroupLocation")).Visibility == Visibility.Collapsed &&
            Visuals<WidgetSettingsPanel>(panel).Single().Entry.Id == "clock" &&
            !xl.OwnedWindows.OfType<Window>().Any(window => window.IsVisible),
            "키의 링크는 같은 창의 위젯 탭으로 이동합니다.");

        var settingsMethod = typeof(HabitApp).GetMethod("ShowWidgetSettings", BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null, types: [typeof(WidgetEntry), typeof(Window)], modifiers: null)!;
        settingsMethod.Invoke(controller, [WidgetEntry.ById("clock"), clock]);
        await Paint();
        var gear = app.Windows.OfType<ProPigWindow>().Single(window => window.Title == WidgetEntry.ById("clock")!.WindowName + " · 위젯 설정");
        var renderPanel = Visuals<WidgetSettingsPanel>(panel).Single();
        var compactView = Named<RadioButton>(renderPanel,"간편형");
        compactView.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,compactView));
        await Paint();
        Check(!ClockPlacement().IsVisible("date") && ClockPlacement().IsVisible("forecast") &&
            ClockPlacement().IsVisible("weather") && Named<RadioButton>(gear,"간편형").IsChecked==true,
            "시계 간편형은 7일 예보를 유지하고 그뚠뎃과 설정창을 함께 갱신합니다.");
        var detailView = Named<RadioButton>(gear,"상세형");
        detailView.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,detailView));
        await Paint();
        Check(WidgetPresentation.Parts("clock").All(p=>ClockPlacement().IsVisible(p.Key)) &&
            Named<RadioButton>(renderPanel,"상세형").IsChecked==true,"상세형은 같은 저장 경로로 적용합니다.");
        var part = WidgetPresentation.Parts("clock").First();
        var xlPart = Named<CheckBox>(renderPanel, part.Label);
        var gearPart = Named<CheckBox>(gear, part.Label);
        var initial = xlPart.IsChecked == true;
        xlPart.IsChecked = !initial;
        xlPart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, xlPart));
        await Paint();
        Check(ClockPlacement().IsVisible(part.Key) != initial && gearPart.IsChecked == !initial, "그뚠뎃의 표시 변경을 ⚙ 창에 즉시 반영합니다.");
        gearPart.IsChecked = initial;
        gearPart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, gearPart));
        await Paint();
        Check(ClockPlacement().IsVisible(part.Key) == initial && xlPart.IsChecked == initial, "⚙의 표시 변경을 그뚠뎃이 즉시 읽습니다.");
        gear.Close();
        xl.Activate();
        await Paint();

        var sizes = WidgetPresentation.Sizes(WidgetEntry.ById("clock")!);
        var sizeOption = sizes.Last();
        var size = Named<RadioButton>(renderPanel, sizeOption.Label);
        size.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, size));
        await Paint();
        Check(Math.Abs(ClockPlacement().Width!.Value - sizeOption.Size.Width) < 2, "창 크기 선택을 즉시 저장합니다.");
        await Pick(Named<ComboBox>(renderPanel, "배경"), "반투명 85%");
        Check(ClockPlacement().Window is { OpacityPercent: 85, Backdrop: WidgetBackdrop.Solid } && LayeredOpacity(clock) == 217,
            "불투명도와 배경 적용을 한 선택으로 요청합니다.");
        // Use both actual settings entry points and re-read the account file after each click.
        var recipient = "system";
        var beforeCopy = layoutStore.ReadOrUpdate().Placement(recipient).Window;
        Check(beforeCopy.OpacityPercent != 85, "복사 대상과 원본의 불투명도를 구분합니다.");
        async Task CopyAndUndo(WidgetSettingsPanel settings)
        {
            var copy = Visuals<WidgetAppearanceCopyPanel>(settings).Single();
            Check(copy.IsVisible && copy.Header.ToString()!.Contains("85%"), "같은 모양 설정에서 원본의 불투명도를 표시합니다.");
            copy.IsExpanded = true;
            await Paint();
            T ActionById<T>(string id) where T : FrameworkElement =>
                Visuals<T>(copy).Single(c => AutomationProperties.GetAutomationId(c) == id);
            ActionById<CheckBox>("WidgetCopyTarget-" + recipient).IsChecked = true;
            await Press(ActionById<Button>("WidgetCopyApply"));
            var changed = layoutStore.ReadOrUpdate().Placement(recipient).Window;
            Check(changed.OpacityPercent == 85 && changed.ClickThrough == beforeCopy.ClickThrough &&
                changed.LockPosition == beforeCopy.LockPosition && ClockPlacement().Window.OpacityPercent == 85,
                "두 경로 모두 저장된 대상 위젯의 투명도를 변경하고 원본과 조작 설정을 보호합니다.");
            var undo = ActionById<Button>("WidgetCopyUndo");
            Check(undo.IsVisible, "저장 후에도 같은 패널에서 되돌리기를 찾을 수 있습니다.");
            await Press(undo);
            Check(layoutStore.ReadOrUpdate().Placement(recipient).Window == beforeCopy, "저장된 원래 모양으로 복원합니다.");
            copy.IsExpanded = false;
        }
        await CopyAndUndo(renderPanel);
        settingsMethod.Invoke(controller, [WidgetEntry.ById("clock"), clock]);
        await Paint();
        var otherGear = app.Windows.OfType<ProPigWindow>().Single(w => w.Title == WidgetEntry.ById("clock")!.WindowName + " · 위젯 설정");
        var otherPanel = Visuals<WidgetSettingsPanel>(otherGear).Single();
        otherPanel.SelectTab(WidgetSettingsTab.Appearance);
        await Paint();
        await CopyAndUndo(otherPanel);
        otherGear.Close();
        xl.Activate();
        await Paint();
        Console.WriteLine("PASS XL and standalone WidgetSettingsPanel share opacity copy, durable undo and original window titles.");
        renderPanel.RefreshCompactAppearance(ClockPlacement(), highContrast: true);
        Check(!Named<ComboBox>(renderPanel, "배경").IsEnabled &&
            Visuals<TextBlock>(renderPanel).Any(text => text.Text.Contains("고대비 모드", StringComparison.Ordinal)),
            "고대비에서는 배경 선택과 이유를 표시합니다.");
        renderPanel.RefreshCompactAppearance(ClockPlacement(), highContrast: false);
        await Pick(Named<ComboBox>(renderPanel, "테마"), "차분");
        Check(ClockPlacement().ControlTheme?.Theme == "calm" && clock.HasControlTheme, "로컬 테마는 원격과 같은 필드로 실제 창에 적용됩니다.");

        var format = Named<ComboBox>(renderPanel, "시계 형식");
        format.SelectedIndex = 1;
        var seconds = Visuals<CheckBox>(renderPanel).Single(box => Equals(box.Content, "초 표시"));
        seconds.IsChecked = false;
        seconds.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, seconds));
        await Paint();
        var widgetClock = Visuals<LocalPcWidgetView>(clock).Single();
        var painted = Visuals<TextBlock>(widgetClock).Single(text => AutomationProperties.GetName(text) == "한국 표준시");
        Check(ClockPlacement().ClockOptions is { TwelveHour: true, HideSeconds: true } &&
            (painted.Text.StartsWith("오전", StringComparison.Ordinal) || painted.Text.StartsWith("오후", StringComparison.Ordinal)),
            "시계가 12시간 형식으로 즉시 바뀌고 초 표시 옵션을 저장합니다.");
        var weatherPicker = Named<ComboBox>(renderPanel, "예보 지역");
        var weather = widgetClock.Weather!;
        var desired = NativeWeatherForecast.Cities.First(city => city != weather.CurrentCity);
        weatherPicker.SelectedItem = desired;
        await Paint();
        Check(weather.CurrentCity == desired && prefs.ReadCity(null) == desired, "그뚠뎃에서 고른 예보 지역을 시계와 같은 저장소에서 읽습니다.");
        var revised = NativeWeatherForecast.Cities.First(city => city != desired);
        Check(weather.SelectForecastCity(revised), "시계 본문에서 예보 지역을 바꿉니다.");
        await Paint();
        Check(Equals(weatherPicker.SelectedItem, revised) && prefs.ReadCity(null) == revised, "시계 지역 변경을 그뚠뎃에 즉시 표시합니다.");

        var behavior = Visuals<Expander>(renderPanel).Single(expander => AutomationProperties.GetAutomationId(expander) == "XLWidgetBehavior");
        behavior.IsExpanded = true;
        await Paint();
        var pass = Named<CheckBox>(renderPanel, "클릭 통과");
        pass.IsChecked = true;
        pass.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, pass));
        await Paint();
        var note = (TextBlock)view.FindName("LayoutNoticeText");
        Check(ClockPlacement().Window.ClickThrough && note.IsVisible &&
            note.Text == "그뚠뎃 위젯 탭에서 언제든 끌 수 있어요 ·", "클릭 통과를 켜면 같은 위치에 실행 취소가 나타납니다.");
        var clockCard = Card("clock");
        clockCard.Focus();
        Check(GeuttunDeckInspectorChecks.SendKey(clockCard, Key.Z, ModifierKeys.Control), "위젯 모드 Ctrl+Z");
        await Paint();
        Check(!ClockPlacement().Window.ClickThrough && File.ReadAllBytes(store.FilePath).SequenceEqual(groupFile),
            "위젯 되돌리기는 키 이력에 영향을 주지 않습니다.");
        Check(GeuttunDeckInspectorChecks.SendKey(clockCard, Key.Down) &&
            Keyboard.FocusedElement is Button { Tag: WidgetEntry next } && next.Id != "clock", "방향키로 카드 사이를 이동합니다.");
        var selected = (Button)Keyboard.FocusedElement;
        Check(GeuttunDeckInspectorChecks.SendKey(selected, Key.Enter) && panel.IsKeyboardFocusWithin,
            "Enter로 위젯 패널 첫 항목에 초점을 옮깁니다.");

        await Press((Button)view.FindName("SaveWidgetLayout"));
        var layoutName = Named<TextBox>(panel, "배치 이름");
        Check(layoutName.Text == "배치 1", "현재 배치는 자동으로 이름을 짓습니다.");
        layoutName.Text = "나의 위젯 배치";
        Check(GeuttunDeckInspectorChecks.SendKey(layoutName, Key.Enter), "배치 이름을 같은 패널에서 저장합니다.");
        await Paint();
        var chip = Visuals<Button>(view).Single(button => AutomationProperties.GetAutomationId(button) == "XLWidgetLayout-나의 위젯 배치");
        await Press(chip);
        Check(layoutStore.ReadPresets(null).Any(preset => preset.Name == "나의 위젯 배치") && view.InWidgetSettings &&
            note.IsVisible && note.Text.Contains("배치를 적용했어요", StringComparison.Ordinal), "저장한 배치 칩을 적용하고 실행 취소를 표시합니다.");

        await Press(Card("clock"));
        var remote = layoutStore.ReadOrUpdate(layout => layout.Placement("clock").Window = layout.Placement("clock").Window with
        {
            OpacityPercent = 70, Backdrop = WidgetBackdrop.Solid
        });
        typeof(HabitApp).GetField("savedLayout", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(controller, remote);
        var plan = new WindowsControlPlan("test", "", "clock", 1, new() { ["clock"] = remote.Placement("clock") },
            new() { ["clock"] = null }, new(), null, null, false, null, null);
        typeof(HabitApp).GetMethod("ShowWindowsControlResult", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(controller, [plan]);
        await Paint();
        Check((Named<ComboBox>(panel, "배경").SelectedItem as ComboBoxItem)?.Content as string == "반투명 70%" &&
            LayeredOpacity(clock) == 178, "원격 결과가 열린 창과 XL 패널에 반영됩니다.");

        await Press(keyMode);
        Check(!view.InWidgetSettings && store.Read().ActivePageId == groupId && GeuttunDeckView.GetInspectorSelected(slot) &&
            ((FrameworkElement)view.FindName("GroupLocation")).IsVisible && Named<TextBox>(panel, "키 이름").Text == "시계 검사 편집",
            "키 모드로 돌아오면 원래 묶음과 키를 복원합니다.");
        slot.Focus();
        Check(GeuttunDeckInspectorChecks.SendKey(slot, Key.Z, ModifierKeys.Control), "키 모드 Ctrl+Z");
        await Paint();
        Check(store.Read().Pages.Single(page => page.Id == groupId).Keys[1].Title == "시계 검사" &&
            ClockPlacement().Window.OpacityPercent == 70, "키 모드 실행 취소는 위젯 옵션을 건드리지 않습니다.");
        await Press((Button)view.FindName("Edit"));
        await Press((Button)slots.Children[2]);
        Check(view.InWidgetSettings && !xl.OwnedWindows.OfType<Window>().Any(window => window.IsVisible),
            "기존 저장한 배치 키도 XL 안에서 배치 목록을 엽니다.");
        Check(xl.Title == "그뚠뎃 그뚠xl 위젯", "정확한 그뚠뎃 창 제목을 다시 확인합니다.");
        Console.WriteLine("PASS 그뚠뎃 위젯 탭, ⚙ 공유 값, 크기·배경·테마·고대비·클릭 통과·시계·날씨·배치·원격과 모드별 실행 취소");
    }

    private static byte LayeredOpacity(Window window) =>
        GetLayeredWindowAttributes(new WindowInteropHelper(window).Handle, out _, out var alpha, out _) ? alpha : (byte)255;

}
