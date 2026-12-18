using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckSelectionChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-selection"])
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-selection-child");
        else if (args is ["--xl-selection-child"])
            DesktopLayerChecks.RunSta(Run);
        else return false;
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The selection check requires a private desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        var theme = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-selection-");
        var runs = 0;
        var current = true;
        var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog) { SendHotkey = (_, _) => { runs++; return "✓"; } };
        var first = store.AddPage("복사 원본").ActivePageId;
        var second = store.AddPage("붙여넣기 대상").ActivePageId;
        var originalProfile = store.ActiveProfile(store.Read());
        var otherProfile = store.ActiveProfile(store.AddProfile("별도 프로필"));
        store.SelectProfile(originalProfile);

        var shortcut = new GeuttunDeckKey("검사 단축키", "hotkey", "Ctrl+Shift+K", "#42566A", "star");
        var link = new GeuttunDeckKey("검사 링크", "web", "https://example.test/selection", "#483164", "globe",
            Double: new("audio", "speaker"));
        var unchanged = new GeuttunDeckKey("검사 메모", "widget", "memo", "#79E4B5", "note");
        var occupied = new GeuttunDeckKey("기존 키", "sequence", "", "#79E4B5", "note",
            Hold: new("widget", "memo"), Double: new("audio", "mic"), Steps: new([new("widget", "clock")]));
        store.SetKey(first, 1, shortcut);
        store.SetKey(first, 10, link);
        store.SetKey(first, 4, unchanged);
        store.SetKey(second, 11, unchanged);
        store.SetKey(second, 21, occupied);
        store.SelectPage(first);

        IDataObject? clipboard = null;
        bool clipboardUnavailable = false;
        int reads = 0;
        var view = new GeuttunDeckView(store, () => current, _ => runs++, new GeuttunDeckLauncher(start: _ => runs++),
            readClipboard: () =>
            {
                reads++;
                if (clipboardUnavailable) throw new InvalidOperationException("Unavailable clipboard fixture.");
                return clipboard;
            }, writeClipboard: data => clipboard = data);
        var host = new Window { Width = 1040, Height = 660, Content = view, ShowInTaskbar = false };
        T Find<T>(string name) where T : FrameworkElement => (T)view.FindName(name);
        var grid = Find<UniformGrid>("Keys");
        var panel = Find<GroupBox>("InspectorHost");
        var multi = Find<StackPanel>("MultiInspector");
        var feedback = Find<TextBlock>("Feedback");
        var notice = Find<DockPanel>("LayoutNotice");
        var noticeText = Find<TextBlock>("LayoutNoticeText");
        var profiles = Find<ComboBox>("XlProfiles");

        Button Slot(int index) => (Button)grid.Children[index];
        void Pick(int index, ModifierKeys modifiers = ModifierKeys.None) => ClickKey(Slot(index), modifiers);
        bool KeyAt(int index, Key key, ModifierKeys modifiers = ModifierKeys.None, bool imeProcessed = false) =>
            GeuttunDeckInspectorChecks.SendKey(Slot(index), key, modifiers, imeProcessed);
        void KeyPage(string id) => Press(Find<UniformGrid>("PageChips").Children.OfType<Button>()
            .Single(button => AutomationProperties.GetAutomationId(button) == "GeuttunXLPage-" + id));
        void SelectProfile(string id)
        {
            profiles.SelectedItem = profiles.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, id));
            Pump();
        }
        Dictionary<int, GeuttunDeckKey> Saved(string page) => store.Read().Pages.Single(p => p.Id == page).Keys;
        byte[] Bytes() => File.ReadAllBytes(store.FilePath);
        void Selection(params int[] expected)
        {
            var status = grid.Children.OfType<Button>().Select(AutomationProperties.GetItemStatus).ToArray();
            var selected = Enumerable.Range(0, status.Length).Where(i => GeuttunDeckView.GetKeySelected(Slot(i)));
            Check(selected.SequenceEqual(expected), $"Selected slots: expected [{string.Join(", ", expected)}], got [{string.Join(", ", selected)}].");
            for (var i = 0; i < status.Length; i++)
            {
                var ordinal = Array.IndexOf(expected, i);
                Check(status[i] == (ordinal < 0 ? "" : $"선택됨 · {expected.Length}개 중 {ordinal + 1}번째"),
                    $"Selection status for slot {i + 1}: '{status[i]}'.");
            }
        }
        void Paste(int index)
        {
            var slot = Slot(index);
            Check(slot.Focus() && ApplicationCommands.Paste.CanExecute(null, slot), "The paste gesture targets the focused key.");
            ApplicationCommands.Paste.Execute(null, slot);
            Pump();
        }

        try
        {
            host.Show();
            host.Activate();
            Pump();
            view.OpenEditor();
            Pump();
            // Do not refocus the grid here. Clicking a vacancy can hand focus to the catalog.
            Pick(1);
            Check(KeyAt(1, Key.C, ModifierKeys.Control) && clipboard?.GetDataPresent(ProgramTransfer.DeckFormat, false) == true,
                "Ctrl+C on a single key must copy the key.");
            var beforeClickPaste = Bytes();
            Pick(6);
            var clickTarget = (UIElement)Keyboard.FocusedElement;
            var oldReads = reads;
            var handled = GeuttunDeckInspectorChecks.SendKey(clickTarget, Key.V, ModifierKeys.Control);
            Pump();
            Check(handled && reads == oldReads + 1 && Saved(first).GetValueOrDefault(6) == shortcut,
                $"Click vacancy and Ctrl+V failed. Focus={clickTarget.GetType().Name}, handled={handled}, clipboard reads={reads-oldReads}.");
            Check(GeuttunDeckInspectorChecks.SendKey((UIElement)Keyboard.FocusedElement, Key.Z, ModifierKeys.Control)
                && Bytes().SequenceEqual(beforeClickPaste), "Immediate undo after click-paste restores the exact target.");
            Console.WriteLine("PASS Ctrl+C then click vacant key, Ctrl+V and Ctrl+Z at natural keyboard focus.");
            var transferButton = Find<Button>("InspectorTransfer");
            Pick(1);
            Check(transferButton.IsVisible && Equals(transferButton.Content, "복사"), "Show a key-specific copy action.");
            Press(transferButton);
            Pick(7);
            Check(transferButton.IsVisible && Equals(transferButton.Content, "붙여넣기") &&
                AutomationProperties.GetName(transferButton).Contains("8번"), "Show the exact paste target.");
            GeuttunDeckEditorFlowChecks.Capture(host, "deck-clipboard-vacancy.png");
            Press(transferButton);
            Check(Saved(first).GetValueOrDefault(7) == shortcut, "The inspector button pastes to the selected vacancy.");
            Press(Find<Button>("UndoNotice"));
            Check(Bytes().SequenceEqual(beforeClickPaste), "Undo the inspector action.");
            Pick(1);
            Check(KeyAt(1, Key.C, ModifierKeys.Control, imeProcessed: true), "IME-processed single key copy.");
            Pick(6);
            var blankSearch = (TextBox)Keyboard.FocusedElement;
            blankSearch.Text = "검색 중";
            oldReads = reads;
            // Inspect the preview only. A native TextBox paste would read the user's real clipboard.
            var searchHandled = GeuttunDeckInspectorChecks.WithModifiers(ModifierKeys.Control, () =>
            {
                var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(blankSearch),
                    Environment.TickCount, Key.V) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                blankSearch.RaiseEvent(input);
                return input.Handled;
            });
            Check(!searchHandled && reads == oldReads && Bytes().SequenceEqual(beforeClickPaste),
                "A nonempty search keeps its own editing gestures.");
            blankSearch.Clear();
            Check(GeuttunDeckInspectorChecks.SendKey(blankSearch, Key.V, ModifierKeys.Control, imeProcessed: true) &&
                Saved(first).GetValueOrDefault(6) == shortcut, "An IME-processed paste still reaches the selected vacant key.");
            Press(Find<Button>("UndoNotice"));
            Console.WriteLine("PASS inspector copy/paste, selected vacancy, Korean keyboard and text editing boundary.");
            void MenuKey(int index, Key key)
            {
                var button = Slot(index);
                var menu = button.ContextMenu!;
                menu.PlacementTarget = button;
                menu.IsOpen = true;
                Pump();
                Check(GeuttunDeckInspectorChecks.SendKey(menu, key, ModifierKeys.Control) && !menu.IsOpen,
                    "Ctrl+C/V targets and dismisses the key menu.");
                Pump();
            }
            MenuKey(1, Key.C);
            MenuKey(7, Key.V);
            Check(Saved(first).GetValueOrDefault(7) == shortcut, "Menu paste must use the right-clicked key.");
            Press(Find<Button>("UndoNotice"));
            Check(Bytes().SequenceEqual(beforeClickPaste), "Undo menu paste without changing the source.");
            Console.WriteLine("PASS Ctrl+C/V in a key menu acts on the right-clicked key, then undo.");
            clipboard = null;
            Pick(1);
            Pick(10, ModifierKeys.Control);
            Selection(1, 10);
            Check(multi.IsVisible && Find<TextBlock>("InspectorChip").Text == "2개 선택" &&
                Find<TextBlock>("MultiSelectionTitle").Text == "키 색상" &&
                ReferenceEquals(Find<ContentPresenter>("InspectorContent").Content, multi) &&
                feedback.Text == "키 2개 선택" && AutomationProperties.GetLiveSetting(feedback) == AutomationLiveSetting.Polite &&
                AutomationProperties.GetName(Slot(1)) == "2번 키 · 검사 단축키" &&
                UIElementAutomationPeer.CreatePeerForElement(Slot(10))?.GetItemStatus() == "선택됨 · 2개 중 2번째",
                "Multi selection has a named panel and a polite count, preserving each key's accessible name.");
            theme.UpdateSystemColors(new(Colors.Black, Colors.Yellow, Colors.Navy, Colors.Cyan, Colors.Black));
            Pump();
            var mark = (Border)Slot(1).Template.FindName("SelectionMark", Slot(1));
            Check(mark.IsVisible && ((SolidColorBrush)mark.BorderBrush).Color == Colors.Yellow &&
                ((SolidColorBrush)mark.Background).Color == Colors.Black, "The selection mark uses the high-contrast palette.");
            theme.UpdateSystemColors(WidgetSystemColors.Capture());

            Pick(10, ModifierKeys.Control);
            Selection(1);
            Check(Slot(1).IsKeyboardFocused, "Ctrl-deselect leaves shortcuts on the remaining selected key.");
            Pick(10, ModifierKeys.Shift);
            Selection(1, 2, 9, 10);
            Check(KeyAt(10, Key.Right, ModifierKeys.Shift) && Slot(11).IsKeyboardFocused, "Shift+Right extends the rectangle.");
            Selection(1, 2, 3, 9, 10, 11);
            Check(KeyAt(11, Key.Up, ModifierKeys.Shift) && Slot(3).IsKeyboardFocused, "Shift+Up contracts toward the anchor.");
            Selection(1, 2, 3);
            Check(KeyAt(3, Key.A, ModifierKeys.Control, imeProcessed: true), "IME-processed Ctrl+A selects all in the deck.");
            Selection(Enumerable.Range(0, 32).ToArray());
            Check(KeyAt(3, Key.Escape) && view.IsEditing, "Escape falls back to one key in edit mode.");
            Selection(3);
            Pick(10, ModifierKeys.Shift);
            Selection(2, 3, 10, 11);
            Pick(1);
            Selection(1);

            var title = Visuals<TextBox>(panel).Single(box => AutomationProperties.GetName(box) == "키 이름");
            title.Text = "선택 전 저장";
            Pick(10, ModifierKeys.Shift);
            shortcut = shortcut with { Title = "선택 전 저장" };
            Selection(1, 2, 9, 10);
            Check(Saved(first)[1] == shortcut, "범위를 선택하기 전에 편집한 이름을 저장합니다.");
            Pick(1);
            KeyAt(1, Key.A, ModifierKeys.Control);
            Selection(Enumerable.Range(0, 32).ToArray());
            Console.WriteLine("PASS XL 다중 선택, 접근성 이름과 선택 개수, 고대비 표시, 선택 이동 시 자동 저장");

            Pick(1);
            Pick(10, ModifierKeys.Control);
            Pick(2, ModifierKeys.Control);
            var before = Bytes();
            var priorLabel = store.HistoryLabel(store.Read());
            var colorInput = Find<TextBox>("MultiColor");
            Check(colorInput.Focus(), "Focus the colour input before starting a composition.");
            var composition = new TextComposition(InputManager.Current, colorInput, "ㅎ", TextCompositionAutoComplete.Off);
            colorInput.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                { RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent });
            GeuttunDeckInspectorChecks.SendKey(colorInput, Key.A, ModifierKeys.Control, imeProcessed: true);
            GeuttunDeckInspectorChecks.SendKey(colorInput, Key.C, ModifierKeys.Control, imeProcessed: true);
            GeuttunDeckInspectorChecks.SendKey(colorInput, Key.Back, imeProcessed: true);
            Check(!notice.IsVisible && clipboard == null && colorInput.IsKeyboardFocused && Bytes().SequenceEqual(before),
                "IME-processed keys in a composing TextBox stay in that field.");
            Selection(1, 2, 10);
            colorInput.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
            Check(Equals(Find<Button>("ClearPicked").Content, "2개 삭제"), "삭제 버튼은 선택한 빈칸을 제외한 개수를 표시합니다.");

            Check(Slot(10).Focus() && KeyAt(10, Key.Delete, imeProcessed: true) && notice.IsVisible,
                "격자에서 Delete를 누르면 확인 없이 선택한 키를 비웁니다.");
            var cleared = Saved(first);
            Check(cleared.Count == 1 && cleared[4] == unchanged && store.HistoryLabel(store.Read()) == "키 2개 비우기" &&
                noticeText.Text == "키 2개를 비웠어요 ·", "빈 칸을 빼고 실제로 비운 키 수를 표시합니다.");
            Check(KeyAt(10, Key.Z, ModifierKeys.Control) && Bytes().SequenceEqual(before) &&
                store.HistoryLabel(store.Read()) == priorLabel, "한 번의 실행 취소로 비운 키를 복원합니다.");
            Press(Find<Button>("ClearPicked"));
            Check(Saved(first).Count == 1 && KeyAt(10, Key.Z, ModifierKeys.Control) && Bytes().SequenceEqual(before),
                "다중 선택 도구줄의 삭제 버튼도 한 번의 실행 취소로 복원됩니다.");
            var palette = Find<WrapPanel>("MultiSwatches").Children.OfType<Button>().ToArray();
            Check(palette.Length == 6 && palette.All(p => !string.IsNullOrEmpty(AutomationProperties.GetName(p))),
                "The same six named quick colors are available for multi-edit.");
            Press(palette[2]);
            Check(Saved(first)[1].Color == "#BC9BFA" && Saved(first)[10].Color == "#BC9BFA" &&
                Saved(first)[4] == unchanged && KeyAt(10, Key.Z, ModifierKeys.Control) && Bytes().SequenceEqual(before),
                "A single swatch click changes only populated selected keys and is reversible.");

            colorInput.Text = "invalid";
            Press(Find<Button>("MultiApplyColor"));
            Check(Bytes().SequenceEqual(before), "Invalid bulk colour leaves the layout intact.");
            colorInput.Text = "#42566a";
            var applyColor = Find<Button>("MultiApplyColor");
            Check(applyColor.Focus(), "Focus the colour command before clicking it.");
            Press(applyColor);
            var colored = Saved(first);
            Check(colored[1] == shortcut && colored[10] == link with { Color = shortcut.Color } && colored[4] == unchanged &&
                store.HistoryLabel(store.Read()) == "키 1개 색 변경" && feedback.Text == "✓ 키 1개의 색상을 적용했습니다.",
                "Bulk colour counts the changed key and preserves its press action, the matching key and the blank slot.");
            var colorBytes = Bytes();
            Press(applyColor);
            Check(Bytes().SequenceEqual(colorBytes) && store.HistoryLabel(store.Read()) == "키 1개 색 변경",
                "Applying the same colour again leaves the layout and history alone.");
            Check(GeuttunDeckInspectorChecks.SendKey(applyColor, Key.Z, ModifierKeys.Control) &&
                Bytes().SequenceEqual(before) && store.HistoryLabel(store.Read()) == priorLabel, "One undo restores the colour batch.");
            var icons = (Expander)Find<ContentControl>("MultiIconPicker").Content;
            icons.IsExpanded=true; Pump();
            var content=(StackPanel)icons.Content;
            var search=content.Children.OfType<TextBox>().Single();
            search.Text="시계"; Pump();
            var clockIcon=content.Children.OfType<WrapPanel>().Single().Children.OfType<Button>()
                .Single(b=>b.Visibility==Visibility.Visible);
            Press(clockIcon);
            var withIcons=Saved(first);
            Check(withIcons[1]==shortcut with {Icon="clock"} && withIcons[10]==link with {Icon="clock"} &&
                withIcons[4]==unchanged && KeyAt(10,Key.Z,ModifierKeys.Control) && Bytes().SequenceEqual(before),
                "Filtered icon changes and undo preserve the shortcut, double press and unrelated keys.");
            icons.IsExpanded=false;
            Console.WriteLine("PASS XL multiple key editing, icon search, IME protection and single-step undo.");

            Slot(18).Focus();
            Check(KeyAt(18, Key.C, ModifierKeys.Control, imeProcessed: true) && clipboard != null &&
                clipboard.GetFormats(false).SequenceEqual(["ProPig.XL.KeyReference.v1"]) &&
                clipboard.GetData("ProPig.XL.KeyReference.v1", false) is MemoryStream { Length: 16 },
                "IME-processed Ctrl+C on a focused blank key copies the selected block as an opaque reference.");
            Press(Find<Button>("CopyPicked"));
            Pick(11);
            Check(GeuttunDeckInspectorChecks.SendKey((UIElement)Keyboard.FocusedElement, Key.V, ModifierKeys.Control) &&
                Saved(first).GetValueOrDefault(11) == shortcut && Saved(first).GetValueOrDefault(20) == link,
                "A block pasted through vacancy search must keep the original offsets.");
            Selection(11);
            Press(Find<Button>("UndoNotice"));
            Check(!Saved(first).ContainsKey(11) && !Saved(first).ContainsKey(20), "Undo the entire block in one step.");
            Pick(1);
            before = Bytes();
            var beforeSelfPaste = store.HistoryLabel(store.Read());
            Paste(1);
            Check(!notice.IsVisible && feedback.Text == "이미 같은 키가 등록되어 있습니다." && Bytes().SequenceEqual(before) &&
                store.HistoryLabel(store.Read()) == beforeSelfPaste, "같은 키에 다시 붙이면 파일과 기록이 유지됩니다.");

            store.SetKey(second, 10, shortcut);
            KeyPage(second);
            Selection();
            Check(!multi.IsVisible, "Page switching clears the block selection.");

            before = Bytes();
            Paste(10);
            var pasted = Saved(second);
            Check(notice.IsVisible && pasted.Count == 4 && pasted[10] == shortcut && pasted[19] == link && pasted[11] == unchanged &&
                store.HistoryLabel(store.Read()) == "키 1개 붙여넣기" && noticeText.Text == "20번 키를 등록했어요 ·",
                "An identical target requires no replacement and only the changed offset counts.");
            Check(KeyAt(10, Key.Z, ModifierKeys.Control) && Bytes().SequenceEqual(before), "One undo removes the pasted block.");

            foreach (var overflow in new[] { 7, 27 })
            {
                Paste(overflow);
                Check(!notice.IsVisible && feedback.Text.Contains("키 2개") && Bytes().SequenceEqual(before),
                    "영역이 넘치면 붙여넣기가 불가능한 이유를 표시하고 파일은 그대로 둡니다.");
            }

            Paste(12);
            pasted = Saved(second);
            Check(notice.IsVisible && noticeText.Text == "키 2개를 붙여넣었어요 ·" &&
                pasted[12] == shortcut && pasted[21] == link && KeyAt(12, Key.Z, ModifierKeys.Control) &&
                Bytes().SequenceEqual(before), "빈 키와 사용 중인 키를 함께 교체하고 한 번에 복원합니다.");

            store.SetKey(second, 21, occupied with { Title = "다른 창의 변경" });
            before = Bytes();
            Paste(12);
            Check(Bytes().SequenceEqual(before) && !Saved(second).ContainsKey(12), "외부에서 대상이 바뀌면 붙여넣기 전체를 취소합니다.");
            Console.WriteLine("PASS 그뚠뎃 키 묶음 복사와 붙여넣기, 경계 검사 및 외부 변경 보호");

            Paste(12);
            Check(notice.IsVisible, "다시 붙여넣은 뒤 알림이 표시됩니다.");
            before = Bytes();
            current = false;
            host.Content = null;
            Pump();
            host.Content = view;
            Pump();
            Check(view.IsLoaded && !notice.IsVisible && Bytes().SequenceEqual(before),
                "창을 닫을 때 알림과 복사 참조를 제거합니다.");
            current = true;
            view.OpenEditor();
            Check(KeyAt(12, Key.A, ModifierKeys.Control), "다시 열면 키 선택을 사용할 수 있습니다.");
            Selection(Enumerable.Range(0, 32).ToArray());
            Press(Find<Button>("Edit"));
            Selection();
            Paste(10);
            Check(!view.IsEditing && !multi.IsVisible && !notice.IsVisible && Bytes().SequenceEqual(before),
                "편집이 끝나면 선택이 해제되고 이전 키 묶음 참조도 사용할 수 없습니다.");
            view.OpenEditor();
            Slot(12).Focus();
            KeyAt(12, Key.A, ModifierKeys.Control);
            SelectProfile(otherProfile);
            Selection();
            Check(!multi.IsVisible, "Profile switching clears every selected key.");
            SelectProfile(originalProfile);
            Selection();
            KeyPage(first);

            host.Width = 700;
            Pump();
            Pick(1, ModifierKeys.Control);
            Check(KeyAt(1, Key.Right, ModifierKeys.Shift) && panel.IsVisible, "좁은 창에서도 패널을 열고 방향키로 범위를 선택합니다.");
            Selection(1, 2);
            KeyAt(2, Key.A, ModifierKeys.Control);
            Selection(Enumerable.Range(0, 32).ToArray());
            Check(Slot(1).Focus() && KeyAt(1, Key.Escape), "Narrow Escape returns to the focused key.");
            Pick(10, ModifierKeys.Control);
            Selection(1, 10);
            Check(KeyAt(10, Key.C, ModifierKeys.Control) && KeyAt(10, Key.Back) && notice.IsVisible &&
                !host.OwnedWindows.OfType<ProPigWindow>().Any(window => window.IsVisible),
                "좁은 창에서 복사와 Backspace 비우기가 새 창 없이 동작합니다.");
            Check(Saved(first).Count == 1 && KeyAt(10, Key.Z, ModifierKeys.Control), "좁은 창에서도 비우기를 한 번에 되돌립니다.");
            KeyPage(second);
            Selection();
            Paste(0);
            Check(Saved(second)[0] == shortcut && Saved(second)[9] == link && runs == 0,
                "Narrow block paste works across pages and no key executes during the test.");
            Console.WriteLine("PASS XL selection resets on page, profile and edit exit, with narrow keyboard actions and zero key execution.");
            host.Width = 1070; host.Height = 665; Pump();
            Press(Find<Button>("PickKeys"));
            Pick(0); Pick(9); Pick(9); Selection(0);
            Check(Find<Button>("CopyPicked").IsVisible && KeyAt(9, Key.C, ModifierKeys.Control) &&
                clipboard?.GetDataPresent(ProgramTransfer.DeckFormat, false) == true, "A single checked item is copyable.");
            Check(KeyAt(9, Key.Right) && Slot(10).IsKeyboardFocused, "Arrow keys move focus independently from check marks.");
            Selection(0);
            Check(KeyAt(10, Key.Enter) && KeyAt(10, Key.Enter), "Enter toggles a check mark.");
            Selection(0);
            Slot(9).Focus();
            Check(KeyAt(9, Key.Delete) && !Saved(second).ContainsKey(0) && Saved(second)[9] == link,
                "Delete must clear only the checked key, not the one just unchecked with focus.");
            Press(Find<Button>("UndoNotice"));
            Pick(0); Selection();
            var beforeEmpty = File.ReadAllBytes(store.FilePath);
            Check(KeyAt(0, Key.Delete) && File.ReadAllBytes(store.FilePath).SequenceEqual(beforeEmpty),
                "No selection in pick mode must leave the focused key intact.");
            Check(KeyAt(0, Key.Escape), "Escape leaves multiple selection.");
            Pick(0);
            var tool = Find<Button>("ProfileCopy");
            Check(tool.Focus() && !GeuttunDeckInspectorChecks.SendKey(tool, Key.Delete) &&
                File.ReadAllBytes(store.FilePath).SequenceEqual(beforeEmpty), "Profile controls must never delete a grid key.");
            Press(Find<Button>("PickKeys"));
            Pick(0); Selection();
            Console.WriteLine("PASS Delete follows checked keys after deselection and ignores an empty selection or profile focus.");
            Pick(0); Pick(9); Selection(0,9);
            Check(Find<Button>("ClearPicked").IsVisible && Find<Button>("MovePicked").IsVisible, "Touch selection has direct actions.");
            GeuttunDeckEditorFlowChecks.Capture(host, "deck-pick-keys.png");
            var move = Find<Button>("MovePicked");
            Press(move);
            var target = move.ContextMenu!.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetAutomationId(item) == "MoveTo-" + first);
            Check(target.IsEnabled && target.Header.ToString()!.Contains("빈칸") && target.ToolTip != null,
                "Show destination capacity and exact placement before moving.");
            GeuttunDeckEditorFlowChecks.Capture(move.ContextMenu, "deck-move-targets.png");
            target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, target));
            move.ContextMenu!.IsOpen = false; Pump();
            Check(store.Read().ActivePageId == first && !Saved(second).ContainsKey(0) && !Saved(second).ContainsKey(9) &&
                Saved(second)[11] == unchanged, "Move only the selected keys, leaving every other binding alone.");
            Press(Find<Button>("UndoNotice"));
            Check(Saved(second)[0] == shortcut && Saved(second)[9] == link, "One undo restores the entire move.");
            Console.WriteLine("PASS Multi-pick with plain clicks, move to another page, preserve occupied keys and one-step undo.");
            var copyProfile = Find<Button>("ProfileCopy");
            Press(copyProfile);
            Check(clipboard?.GetFormats(false) is ["ProPig.Deck.ProfileReference.v1"] &&
                clipboard.TryGetData<MemoryStream>("ProPig.Deck.ProfileReference.v1", false, out var stamp) && stamp?.Length == 16,
                "Profile data stays out of the clipboard.");
            clipboard = new DataObject(new GeuttunDeckRegistrationViewChecks.OleProvider(
                (System.Runtime.InteropServices.ComTypes.IDataObject)clipboard!));
            var beforeProfiles = store.Profiles(store.Read()).Count;
            var beforeBusy = Bytes();
            clipboardUnavailable = true;
            Check(copyProfile.Focus() && GeuttunDeckInspectorChecks.SendKey(copyProfile, Key.V, ModifierKeys.Control) &&
                feedback.Text.Contains("클립보드") && beforeBusy.SequenceEqual(Bytes()), "A busy clipboard must not throw or change a profile.");
            clipboardUnavailable = false;
            var placed = clipboard;
            var wrong = new DataObject();
            wrong.SetData("ProPig.Deck.ProfileReference.v1", new MemoryStream(new byte[16]), false);
            clipboard = wrong;
            Press(Find<Button>("ProfilePaste"));
            Check(beforeBusy.SequenceEqual(Bytes()), "An unrelated clipboard token cannot paste the previous profile.");
            clipboard = placed;
            reads = 0;
            Press(Find<Button>("ProfilePaste"));
            Check(reads == 1, "Retry after clipboard contention reads the current clipboard exactly once.");
            var profilePaste = store.Read();
            Check(store.Profiles(profilePaste).Count == beforeProfiles + 1 && store.ActiveProfile(profilePaste) != originalProfile &&
                profilePaste.Pages.All(page => page.Id != first && page.Id != second) && profilePaste.Pages.Any(page => page.Keys.Values.Contains(link)),
                "One tap pastes a new independent profile, including its keys.");
            Press(Find<Button>("UndoNotice"));
            Check(store.Profiles(store.Read()).Count == beforeProfiles, "Profile paste can be undone.");
            reads = 0;
            var otherFormat = clipboard;
            clipboard = new DataObject();
            Check(Slot(0).Focus(), "Return to the grid after profile paste.");
            GeuttunDeckInspectorChecks.SendKey(Slot(0), Key.V, ModifierKeys.Control);
            Pump();
            Check(reads == 1 && store.Profiles(store.Read()).Count == beforeProfiles, "Grid paste dispatches the clipboard once.");
            clipboard = otherFormat;
            reads = 0;
            Check(Slot(0).Focus() && GeuttunDeckInspectorChecks.SendKey(Slot(0), Key.V, ModifierKeys.Control),
                "Ctrl+V on the grid accepts the profile reference.");
            Pump();
            Check(reads == 1 && store.Profiles(store.Read()).Count == beforeProfiles + 1, "The grid pastes exactly one new profile.");
            Press(Find<Button>("UndoNotice"));
            Check(store.Profiles(store.Read()).Count == beforeProfiles, "Undo the grid's profile paste.");
            Console.WriteLine("PASS Busy clipboard recovery, foreign token rejection and no duplicate grid paste reads.");
            copyProfile.Focus();
            Check(GeuttunDeckInspectorChecks.SendKey(copyProfile,Key.C,ModifierKeys.Control) &&
                GeuttunDeckInspectorChecks.SendKey(copyProfile,Key.V,ModifierKeys.Control), "Profile shortcuts in edit mode.");
            Pump();
            Check(store.Profiles(store.Read()).Count == beforeProfiles + 1, "Ctrl+V only pastes once.");
            var batch = Find<Button>("ProfileBatch");
            Press(batch);
            var select = batch.ContextMenu!.Items.OfType<MenuItem>().Where(m=>m.IsCheckable).ToArray();
            foreach (var item in select.Take(2))
            {
                item.IsChecked = true;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
            }
            Pump();
            Check(select.Length == 3 && batch.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"페이지 이동")).Items.Count == 1,
                "The organizer excludes the two selected profiles from the destination list.");
            GeuttunDeckEditorFlowChecks.Capture(batch.ContextMenu, "deck-organize.png");
            batch.ContextMenu.IsOpen = false;
            Pump();
            GeuttunDeckEditorFlowChecks.Capture(host,"deck-profiles.png");
            Check(runs == 0, "Editing never launches the copied item.");
            Console.WriteLine("PASS Profile clipboard buttons, Ctrl+C/V, undo, profile checklist and destination exclusion.");
            GeuttunDeckOrganizeChecks.Run(root.FullName);
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }

    private static void ClickKey(Button key, ModifierKeys modifiers) =>
        GeuttunDeckInspectorChecks.WithModifiers(modifiers, () =>
        {
            Check(key.Focus(), "Focus the key with modifiers on the private desktop thread.");
            Press(key);
            return true;
        });

    private static IEnumerable<T> Visuals<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(element, i)))
                yield return child;
    }

    private static void Press(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
