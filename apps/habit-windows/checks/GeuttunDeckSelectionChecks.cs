using System.IO;
using System.Runtime.InteropServices;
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
        var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL) { SendHotkey = (_, _) => { runs++; return "✓"; } };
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
        var choices = new Queue<GeuttunDeckEditor.DraftChoice>();
        var view = new GeuttunDeckView(store, () => current, _ => runs++, new GeuttunDeckLauncher(start: _ => runs++),
            readClipboard: () => clipboard, writeClipboard: data => clipboard = data)
        {
            InspectorDraftPrompt = () => choices.Dequeue()
        };
        var host = new Window { Width = 1040, Height = 660, Content = view, ShowInTaskbar = false };
        T Find<T>(string name) where T : FrameworkElement => (T)view.FindName(name);
        var grid = Find<UniformGrid>("Keys");
        var panel = Find<GroupBox>("InspectorHost");
        var multi = Find<StackPanel>("MultiInspector");
        var feedback = Find<TextBlock>("Feedback");
        var prompt = Find<Border>("RegistrationPrompt");
        var replacement = Find<TextBlock>("ReplacementText");
        var ok = Find<Button>("ReplaceKey");
        var cancel = Find<Button>("KeepKey");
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
            Pick(1);
            Pick(10, ModifierKeys.Control);
            Selection(1, 10);
            Check(multi.IsVisible && Find<TextBlock>("MultiSelectionTitle").Text == "2개 선택" &&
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
            title.Text = "저장할 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Pick(10, ModifierKeys.Control);
            Selection(1);
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Cancel);
            Check(KeyAt(10, Key.A, ModifierKeys.Control), "Ctrl+A consumes the request even if the draft stays.");
            Selection(1);
            Check(view.HasUnsavedDraft && Saved(first)[1] == shortcut, "An unresolved draft blocks multiple selection and remains intact.");
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Save);
            Pick(10, ModifierKeys.Shift);
            shortcut = shortcut with { Title = title.Text };
            Selection(1, 2, 9, 10);
            Check(Saved(first)[1] == shortcut && !view.HasUnsavedDraft && choices.Count == 0,
                "Saving the draft completes before selecting the rectangle.");
            Pick(1);
            Visuals<TextBox>(panel).Single(box => AutomationProperties.GetName(box) == "키 이름").Text = "버릴 초안";
            choices.Enqueue(GeuttunDeckEditor.DraftChoice.Discard);
            KeyAt(1, Key.A, ModifierKeys.Control);
            Selection(Enumerable.Range(0, 32).ToArray());
            Check(Saved(first)[1] == shortcut && !view.HasUnsavedDraft && choices.Count == 0,
                "Discard permits selecting all without changing the saved key.");
            Console.WriteLine("PASS XL selection gestures, accessible names and count, high-contrast mark, and inspector draft blocking.");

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
            Check(!prompt.IsVisible && clipboard == null && colorInput.IsKeyboardFocused && Bytes().SequenceEqual(before),
                "IME-processed keys in a composing TextBox stay in that field.");
            Selection(1, 2, 10);
            colorInput.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });

            Check(Slot(10).Focus() && KeyAt(10, Key.Delete, imeProcessed: true) && prompt.IsVisible &&
                replacement.Text == "키 2개를 비울까요?" && AutomationProperties.GetName(ok) == "키 2개 비우기" &&
                cancel.IsKeyboardFocused && Bytes().SequenceEqual(before),
                "IME-processed Delete offers a clear confirmation naming only occupied keys.");
            Check(GeuttunDeckInspectorChecks.SendKey(cancel, Key.Escape) && !prompt.IsVisible &&
                Bytes().SequenceEqual(before), "Escape cancels the pending clear.");
            Selection(1, 2, 10);
            Check(KeyAt(10, Key.Back), "Backspace opens the same clear prompt.");
            Press(cancel);
            Check(!prompt.IsVisible && Bytes().SequenceEqual(before), "Cancel preserves each key and the layout file.");
            Press(Find<Button>("MultiClear"));
            Press(ok);
            var cleared = Saved(first);
            Check(cleared.Count == 1 && cleared[4] == unchanged && store.HistoryLabel(store.Read()) == "키 2개 비우기" &&
                feedback.Text == "✓ 키 2개를 비웠습니다.", "Clear feedback and history count only the keys that were removed.");
            Check(KeyAt(10, Key.Z, ModifierKeys.Control) && Bytes().SequenceEqual(before) &&
                store.HistoryLabel(store.Read()) == priorLabel, "One undo restores both cleared keys.");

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
            Console.WriteLine("PASS XL selection clear and colour counts, confirmation cancellation, IME isolation, and one undo per change.");

            Slot(18).Focus();
            Check(KeyAt(18, Key.C, ModifierKeys.Control, imeProcessed: true) && clipboard != null &&
                clipboard.GetFormats(false).SequenceEqual(["ProPig.XL.KeyReference.v1"]) &&
                clipboard.GetData("ProPig.XL.KeyReference.v1", false) is MemoryStream { Length: 16 },
                "IME-processed Ctrl+C on a focused blank key copies the selected block as an opaque reference.");
            Press(Find<Button>("MultiCopy"));
            Pick(1);
            var pasteDraft = Visuals<TextBox>(panel).Single(box => AutomationProperties.GetName(box) == "키 이름");
            pasteDraft.Text = "그대로 둘 초안";
            before = Bytes();
            var beforeSelfPaste = store.HistoryLabel(store.Read());
            Paste(1);
            Check(!prompt.IsVisible && feedback.Text == "이미 같은 키가 등록되어 있습니다." && Bytes().SequenceEqual(before) &&
                store.HistoryLabel(store.Read()) == beforeSelfPaste && view.HasUnsavedDraft && pasteDraft.Text == "그대로 둘 초안",
                "Pasting onto the source block leaves the saved keys, history and current draft intact.");
            Press(Visuals<Button>(panel).Single(button => AutomationProperties.GetName(button) == "되돌리기"));

            store.SetKey(second, 10, shortcut);
            KeyPage(second);
            Selection();
            Check(!multi.IsVisible, "Page switching clears the block selection.");

            before = Bytes();
            Paste(10);
            var pasted = Saved(second);
            Check(!prompt.IsVisible && pasted.Count == 4 && pasted[10] == shortcut && pasted[19] == link && pasted[11] == unchanged &&
                store.HistoryLabel(store.Read()) == "키 1개 붙여넣기" && feedback.Text == "✓ 키 1개를 붙여넣었습니다.",
                "An identical target requires no replacement and only the changed offset counts.");
            Check(KeyAt(10, Key.Z, ModifierKeys.Control) && Bytes().SequenceEqual(before), "One undo removes the pasted block.");

            foreach (var overflow in new[] { 7, 27 })
            {
                Paste(overflow);
                Check(prompt.IsVisible && replacement.Text.Contains("키 2개") && !ok.IsVisible &&
                    Bytes().SequenceEqual(before), "Horizontal and vertical overflow explain the failure without a partial paste.");
                Press(cancel);
            }

            Paste(12);
            Check(prompt.IsVisible && replacement.Text.Contains("키 2개") && replacement.Text.Contains("기존 키 1개") &&
                AutomationProperties.GetName(ok) == "키 2개 붙여넣기" && cancel.IsKeyboardFocused && Bytes().SequenceEqual(before),
                "Different occupied targets require one confirmation with the collision count.");
            Press(cancel);
            Check(Bytes().SequenceEqual(before), "Cancel leaves both the occupied and empty target intact.");
            Paste(12);
            Press(ok);
            pasted = Saved(second);
            Check(pasted[12] == shortcut && pasted[21] == link && KeyAt(12, Key.Z, ModifierKeys.Control) &&
                Bytes().SequenceEqual(before), "One paste uses the copied key's press actions, replaces the old steps, fills empty targets and undoes together.");

            Paste(12);
            store.SetKey(second, 21, occupied with { Title = "다른 창의 변경" });
            before = Bytes();
            Press(ok);
            Check(Bytes().SequenceEqual(before) && !Saved(second).ContainsKey(12), "A stale target prevents every write in the batch.");
            Console.WriteLine("PASS XL block clipboard, self-paste and changed-key counts, overflow, and atomic conflict handling.");

            KeyAt(12, Key.A, ModifierKeys.Control);
            Check(KeyAt(12, Key.Delete) && prompt.IsVisible, "Leave a batch confirmation open before unloading.");
            current = false;
            host.Content = null;
            Pump();
            host.Content = view;
            Pump();
            Check(view.IsLoaded && prompt.Visibility == Visibility.Collapsed &&
                AutomationProperties.GetName(ok) == "새 키로 교체" && Bytes().SequenceEqual(before),
                "Unloading clears the pending confirmation even if the next load is stale.");
            current = true;
            Check(KeyAt(12, Key.A, ModifierKeys.Control), "Selection resumes when the reloaded view becomes current.");
            Selection(Enumerable.Range(0, 32).ToArray());
            Console.WriteLine("PASS XL pending confirmation cleared across unload and stale reload.");
            Press(Find<Button>("Edit"));
            Selection();
            Paste(10);
            Check(!view.IsEditing && !multi.IsVisible && !prompt.IsVisible && Bytes().SequenceEqual(before),
                "Edit exit resets selection and the copied block is unavailable in run mode.");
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
            Check(KeyAt(1, Key.Right, ModifierKeys.Shift) && !panel.IsVisible, "Narrow mode selects with the inspector hidden.");
            Selection(1, 2);
            KeyAt(2, Key.A, ModifierKeys.Control);
            Selection(Enumerable.Range(0, 32).ToArray());
            Check(Slot(1).Focus() && KeyAt(1, Key.Escape), "Narrow Escape returns to the focused key.");
            Pick(10, ModifierKeys.Control);
            Selection(1, 10);
            Check(KeyAt(10, Key.C, ModifierKeys.Control) && KeyAt(10, Key.Back) && prompt.IsVisible &&
                !host.OwnedWindows.OfType<ProPigWindow>().Any(window => window.IsVisible),
                "Narrow copy and clear are available without opening the modal editor.");
            Press(ok);
            Check(Saved(first).Count == 1 && KeyAt(10, Key.Z, ModifierKeys.Control), "Narrow clear is reversible in one undo.");
            KeyPage(second);
            Selection();
            Paste(0);
            Check(Saved(second)[0] == shortcut && Saved(second)[9] == link && runs == 0,
                "Narrow block paste works across pages and no key executes during the test.");
            Console.WriteLine("PASS XL selection resets on page, profile and edit exit, with narrow keyboard actions and zero key execution.");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }

    private static void ClickKey(Button key, ModifierKeys modifiers)
    {
        var original = new byte[256];
        Check(GetKeyboardState(original), "Read the fixture desktop's keyboard state.");
        var local = new byte[256];
        if ((modifiers & ModifierKeys.Control) != 0) local[0x11] = local[0xa2] = 128;
        if ((modifiers & ModifierKeys.Shift) != 0) local[0x10] = local[0xa0] = 128;
        try
        {
            Check(SetKeyboardState(local) && Keyboard.Modifiers == modifiers && key.Focus(),
                "Focus the key with modifiers on the private desktop thread.");
            Press(key);
        }
        finally { Check(SetKeyboardState(original), "Restore the fixture desktop's keyboard state."); }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] keys);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] keys);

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
