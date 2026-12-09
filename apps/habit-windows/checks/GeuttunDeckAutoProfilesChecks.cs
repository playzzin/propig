using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckAutoProfilesChecks
{
    private static readonly GeuttunDeckForegroundWindow Code = new(1001, "Chrome_WidgetWin_1", @"C:\Fixtures\Code.exe");
    private static readonly GeuttunDeckForegroundWindow Reader = new(1002, "ReaderWindow", @"C:\Fixtures\Reader.exe");
    private static readonly GeuttunDeckForegroundWindow Utility = new(1003, "UtilityWindow", @"C:\Fixtures\Utility.exe");
    private static readonly GeuttunDeckForegroundWindow Unmapped = new(1004, "OtherWindow", @"C:\Fixtures\Other.exe");

    internal static bool TryRun(string[] args)
    {
        if (args is not ["--xl-app-profiles" or "--xl-app-profiles-child"]) return false;
        try
        {
            if (args[0] == "--xl-app-profiles") DesktopLayerChecks.RunOnFixtureDesktop("--xl-app-profiles-child");
            else DesktopLayerChecks.RunSta(Run);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "App profile checks require a private desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        var directory = Directory.CreateTempSubdirectory("xl-app-profiles-");
        var foreground = new FakeForeground();
        var current = true;
        var draftChoice = GeuttunDeckEditor.DraftChoice.Cancel;
        var ranHotkey = false;
        var heldDuringRun = false;
        var store = new GeuttunDeckStore(directory.FullName, null, GeuttunDeckKind.XL)
        {
            SendHotkey = (_, valid) =>
            {
                foreground.Show(Reader);
                Wait(435);
                ranHotkey = true;
                heldDuringRun = valid();
                return "✓";
            }
        };
        var home = store.ActiveProfile(store.Read());
        var development = store.ActiveProfile(store.AddProfile("개발"));
        var binding = new GeuttunDeckKey("검사 키", "hotkey", "Ctrl+Shift+K", "#42566A", "star");
        store.SetKey(store.Read().ActivePageId, 0, binding);
        var reading = store.ActiveProfile(store.AddProfile("자료"));
        store.SetKey(store.Read().ActivePageId, 0, binding);
        var manual = store.ActiveProfile(store.AddProfile("수동 선택"));
        store.SelectProfile(home);
        store.SetKey(store.Read().ActivePageId, 1, binding);
        Check(store.HistoryLabel(store.Read()) != null, "The fixture has an undo entry in the home profile.");
        store.SelectProfileForApp(reading, home);
        Check(store.Read().AutoProfileReturnId == home, "An app switch saves the profile to return to.");
        Check(store.HistoryLabel(store.SelectProfileForApp(home, null)) != null && store.Read().AutoProfileReturnId == null,
            "Switching away for an app and back keeps the home profile's undo list.");
        store.SelectProfileForApp(reading, home);
        Check(store.Read().AutoProfileReturnId == home && store.SelectProfile(home).AutoProfileReturnId == null,
            "A profile the user chooses clears the saved return profile.");
        store.ApplyHistory(redo: false);
        store.SelectProfile(home);

        var view = new GeuttunDeckView(store, () => current, _ => throw new InvalidOperationException("Unexpected widget launch."),
            new GeuttunDeckLauncher(start: _ => throw new InvalidOperationException("Unexpected process launch.")))
        {
            AutoProfilesSource = foreground,
            InspectorDraftPrompt = () => draftChoice
        };
        var host = new Window { Width = 1040, Height = 630, Content = view, ShowInTaskbar = false };
        var profileButton = (Button)view.FindName("ProfileMenu");
        var edit = (Button)view.FindName("Edit");
        var feedback = (TextBlock)view.FindName("Feedback");
        var grid = (UniformGrid)view.FindName("Keys");
        Button Slot(int index) => (Button)grid.Children[index];
        string Active() => store.ActiveProfile(store.Read());
        void WaitForProfile(string id) => Until(() => Active() == id &&
            ((ComboBoxItem?)((ComboBox)view.FindName("XlProfiles")).SelectedItem)?.Tag as string == id, "target profile");
        ContextMenu OpenMenu()
        {
            Press(profileButton);
            Check(profileButton.ContextMenu is { IsOpen: true }, "The profile button opens the app profile menu.");
            return profileButton.ContextMenu!;
        }
        void Pause(bool paused)
        {
            var menu = OpenMenu();
            var toggle = MenuItemById(menu, "XLProfileAutoSwitch");
            Check(toggle.IsCheckable && toggle.IsChecked == paused, "The toggle displays the persisted previous pause state.");
            menu.IsOpen = false;
            toggle.IsChecked = !paused;
            Press(toggle);
            Check((store.Read().AutoProfilesPaused == true) == paused, "The menu toggle updates the store.");
        }

        try
        {
            host.Show();
            Pump();
            Check(foreground.Starts == 0, "A loaded deck without app connections has no foreground subscription.");
            store.SetProfileApps(development, ["Code.exe"]);
            store.SetProfileApps(reading, ["Reader.exe"]);
            view.ReloadProfiles();
            Check(foreground.IsWatching && foreground.Starts == 1, "Adding connections starts a single observation on the STA.");

            foreground.Show(Code);
            Wait(105);
            Check(Active() == home, "The first foreground change waits for the debounce.");
            foreground.Show(Reader);
            Wait(220);
            Check(Active() == home, "A burst restarts the debounce for the latest eligible app.");
            WaitForProfile(reading);
            Check(feedback.Text == "Reader 앱 → ‘자료’ 프로필" &&
                AutomationProperties.GetLiveSetting(feedback) == AutomationLiveSetting.Polite, "A switch has a polite status message.");

            foreach (var ignored in new[]
            {
                Code with { ProcessId = (uint)Environment.ProcessId },
                Unmapped with { ClassName = "Progman" },
                Unmapped with { ClassName = "WorkerW" },
                Unmapped with { ClassName = "Shell_TrayWnd" },
                Unmapped with { ClassName = "Shell_SecondaryTrayWnd" },
                Unmapped with { ClassName = "MultitaskingViewFrame" },
                Unmapped with { ClassName = "TaskSwitcherWnd" },
                Unmapped with { ClassName = "XamlExplorerHostIslandWindow", ImagePath = @"C:\Windows\explorer.exe" },
                Unmapped with { ClassName = "TopLevelWindowForOverflowXamlIsland" },
                Unmapped with { ImagePath = @"C:\Windows\SystemApps\LockApp.exe" },
                Unmapped with { ClassName = "Windows.UI.Core.CoreWindow", ImagePath = @"C:\Windows\StartMenuExperienceHost.exe" },
                Unmapped with { ImagePath = null }
            })
            {
                foreground.Show(ignored);
                Wait(335);
                Check(Active() == reading, $"Foreground record {ignored.ClassName} / {ignored.ImagePath} leaves the current profile in place.");
            }
            Until(() => !feedback.Text.Contains(" 앱 → "), "transient status expires");
            foreground.Show(Reader);
            Wait(380);
            Check(!feedback.Text.Contains(" 앱 → ") && store.HistoryLabel(store.Read()) == null,
                "Repeated focus in the selected profile creates no history entry or announcement.");

            foreground.Show(Code);
            WaitForProfile(development);
            Check(store.Read().AutoProfileReturnId == home, "The return profile is saved with the switch.");
            foreground.Show(Unmapped);
            WaitForProfile(home);
            foreground.Show(Code);
            WaitForProfile(development);
            var profiles = (ComboBox)view.FindName("XlProfiles");
            profiles.SelectedItem = profiles.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, manual));
            WaitForProfile(manual);
            foreground.Show(Code);
            Wait(380);
            Check(Active() == manual, "Coming back to the app that was in front does not undo a manual choice.");
            foreground.Show(Unmapped);
            Wait(380);
            Check(Active() == manual, "A manual choice replaces the original return profile.");
            foreground.Show(Code);
            WaitForProfile(development);
            foreground.Show(Reader);
            WaitForProfile(reading);
            foreground.Show(Unmapped);
            WaitForProfile(manual);
            Console.WriteLine("PASS XL app profiles: debounced switching, return profile, manual override, ignored foreground and polite status");

            view.OpenEditor();
            Check(Slot(0).Focus() && GeuttunDeckInspectorChecks.SendKey(Slot(0), Key.A, ModifierKeys.Control) &&
                GeuttunDeckView.GetKeySelected(Slot(31)), "The fixture selects multiple keys in the editor.");
            foreground.Show(Code);
            Wait(415);
            Check(Active() == manual, "Multi-selection keeps the current profile.");
            GeuttunDeckInspectorChecks.SendKey(Slot(0), Key.Escape);
            Press(Slot(0));
            var inspector = (GroupBox)view.FindName("InspectorHost");
            var title = Descendants(inspector).OfType<TextBox>().Single(control => AutomationProperties.GetName(control) == "키 이름");
            title.Text = "임시 키 이름";
            Check(view.HasUnsavedDraft, "The editor has an unsaved draft.");

            var previewMenu = OpenMenu();
            var mappings = MenuItemById(previewMenu, "XLProfileAppMappings");
            var connected = mappings.Items.OfType<MenuItem>().SelectMany(item => item.Items.OfType<MenuItem>())
                .Select(AutomationProperties.GetName);
            Check(connected.Contains("code.exe") && connected.Contains("reader.exe"), "The edit-mode menu shows all app mappings.");
            var preview = MenuItemById(previewMenu, "XLProfileAppPreview");
            Check(AutomationProperties.GetName(preview) == "최근 앱 · Code → ‘개발’", "The edit-mode menu previews the matched profile.");
            foreground.Show(Reader);
            Wait(435);
            Check(Active() == manual && view.HasUnsavedDraft && AutomationProperties.GetName(preview) == "최근 앱 · Reader → ‘자료’",
                "An incoming match updates the preview while editing and preserves the draft.");
            previewMenu.IsOpen = false;
            Press(edit);
            Check(view.IsEditing && view.HasUnsavedDraft && Active() == manual, "A canceled draft confirmation keeps switching blocked.");
            draftChoice = GeuttunDeckEditor.DraftChoice.Discard;
            Press(edit);
            WaitForProfile(reading);
            Check(!view.IsEditing && !view.HasUnsavedDraft, "Finishing the edit applies the latest match.");

            var heldMenu = OpenMenu();
            foreground.Show(Code);
            Wait(430);
            Check(Active() == reading, "An open profile menu delays switching in use mode.");
            heldMenu.IsOpen = false;
            WaitForProfile(development);

            var keyMenu = Slot(0).ContextMenu!;
            keyMenu.PlacementTarget = Slot(0);
            keyMenu.IsOpen = true;
            Pump();
            foreground.Show(Reader);
            Wait(430);
            Check(keyMenu.IsOpen && Active() == development, "A key menu also holds the current profile.");
            keyMenu.IsOpen = false;
            WaitForProfile(reading);
            foreground.Show(Code);
            WaitForProfile(development);

            Press(Slot(0));
            Check(ranHotkey && heldDuringRun, "A running fake key keeps its original profile until execution finishes.");
            WaitForProfile(reading);

            var replacement = new DataObject(DataFormats.UnicodeText, "https://example.test/xl-profiles");
            _ = view.RegisterFrom(0, () => replacement);
            var prompt = (Border)view.FindName("RegistrationPrompt");
            Until(() => prompt.IsVisible, "replacement confirmation");
            foreground.Show(Code);
            Wait(430);
            Check(Active() == reading && prompt.IsVisible, "The pending replacement keeps the current profile.");
            Press((Button)view.FindName("KeepKey"));
            WaitForProfile(development);

            Pause(true);
            foreground.Show(Unmapped);
            Wait(380);
            Check(Active() == development, "Pausing also stops an automatic return.");
            foreground.Show(Reader);
            Wait(380);
            Check(Active() == development, "Pausing stops a matched app switch.");
            Pause(false);
            WaitForProfile(reading);
            Console.WriteLine("PASS XL app profiles: edit preview, draft, multi-selection, menu, running key, confirmation and pause/resume");

            var connectMenu = OpenMenu();
            var connect = connectMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "앱 연결…"));
            connectMenu.IsOpen = false;
            ExerciseDialog(() => Press(connect), host, dialog =>
            {
                dialog.Width = 300;
                dialog.Height = 315;
                Pump();
                foreground.Show(Code);
                Wait(435);
                Check(Active() == reading, "An open app connection dialog delays a matched switch.");
                var choices = ById<ComboBox>(dialog, "XLProfileAppChoices");
                var add = ById<Button>(dialog, "XLProfileAddApp");
                var save = ById<Button>(dialog, "XLProfileSaveApps");
                var saveBounds = save.TransformToAncestor(dialog).TransformBounds(new Rect(save.RenderSize));
                Check(save.IsVisible && saveBounds.Right < dialog.ActualWidth && saveBounds.Bottom < dialog.ActualHeight,
                    "The narrow dialog keeps its actions within the window.");
                Press(ById<Button>(dialog, "XLProfileRemoveApp-reader.exe"));
                Choose(choices, "code.exe");
                Press(add);
                Press(save);
                var error = ById<TextBlock>(dialog, "XLProfileAppError");
                Check(dialog.IsVisible && error.Text.Contains("code.exe") && error.Text.Contains("‘개발’") &&
                    AutomationProperties.GetLiveSetting(error) == AutomationLiveSetting.Polite &&
                    store.ProfileApps(store.Read(), reading) is ["reader.exe"],
                    "A duplicate association is announced inline and leaves the saved connections intact.");
                Press(ById<Button>(dialog, "XLProfileRemoveApp-code.exe"));
                Choose(choices, "utility.exe");
                Press(add);
                Press(save);
            });
            Check(store.ProfileApps(store.Read(), reading) is ["utility.exe"], "Saving the connection dialog applies additions and removals together.");
            WaitForProfile(development);

            IReadOnlyList<string>? browsed = null;
            var browseDialog = GeuttunDeckAppProfilesDialog.Create(host, "개발", [], [], paths => browsed = paths,
                _ => @"C:\Fixtures\Tools\BROWSE.Exe");
            ExerciseDialog(() => browseDialog.ShowDialog(), host, dialog =>
            {
                Press(ById<Button>(dialog, "XLProfileBrowseApp"));
                Check(AutomationProperties.GetName(ById<Button>(dialog, "XLProfileRemoveApp-browse.exe")) == "browse.exe 연결 제거",
                    "The file chooser exposes a keyboard-accessible removal action for the executable name.");
                Press(ById<Button>(dialog, "XLProfileSaveApps"));
            });
            Check(browsed is ["browse.exe"], "The file chooser stages only the normalized executable name.");
            Console.WriteLine("PASS XL app profiles: dialog add/remove, exe browse and inline duplicate error");

            store.SetProfileApps(development, []);
            store.SetProfileApps(reading, []);
            view.ReloadProfiles();
            Check(!foreground.IsWatching && foreground.Stops == 1, "Removing the last connection releases the foreground hook.");
            store.SetProfileApps(development, ["code.exe"]);
            store.SetProfileApps(reading, ["utility.exe"]);
            foreground.Show(Utility);
            view.ReloadProfiles();
            Check(foreground.IsWatching && foreground.Starts == 2, "A newly connected app restores observation.");
            WaitForProfile(reading);

            foreground.Show(Code);
            current = false;
            Until(() => !foreground.IsWatching, "account change releases the hook");
            Check(foreground.Stops == 2 && Active() == reading, "An account change cancels a pending switch before updating the store.");
            current = true;
            view.ReloadProfiles();
            Check(foreground.IsWatching && foreground.Starts == 3, "A current loaded store can observe foreground again.");
            host.Content = null;
            Pump();
            Wait(375);
            Check(!foreground.IsWatching && foreground.Stops == 3 && Active() == reading,
                "Unloading releases the hook and cancels the pending update.");
            Console.WriteLine("PASS XL app profiles: no hook without connections, account change and unload release subscription");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            directory.Delete(recursive: true);
        }
    }

    private static void ExerciseDialog(Action open, Window owner, Action<ProPigWindow> exercise)
    {
        Exception? failure = null;
        var probe = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            ProPigWindow? dialog = null;
            try
            {
                dialog = owner.OwnedWindows.OfType<ProPigWindow>().Single(window => window.IsVisible);
                exercise(dialog);
            }
            catch (Exception error) { failure = error; }
            finally { if (dialog?.IsVisible == true) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        open();
        Check(probe.Status == DispatcherOperationStatus.Completed, "The app connection dialog opened modally.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static MenuItem MenuItemById(ContextMenu menu, string id) => menu.Items.OfType<MenuItem>()
        .Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static T ById<T>(DependencyObject root, string id) where T : DependencyObject => Descendants(root).OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void Choose(ComboBox box, string exe) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, exe));

    private static void Press(Button button)
    {
        Check(button.IsEnabled, $"The button {button.Content} is available.");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static void Press(MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timeout.Tick += (_, _) => { timeout.Stop(); frame.Continue = false; };
        timeout.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Until(Func<bool> condition, string description)
    {
        var deadline = Environment.TickCount64 + 4000;
        while (!condition() && Environment.TickCount64 < deadline) Wait(25);
        Check(condition(), $"Timed out waiting for {description}.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class FakeForeground : IGeuttunDeckForegroundSource
    {
        private readonly int dispatcherThread = Environment.CurrentManagedThreadId;
        private Action<GeuttunDeckForegroundWindow>? listener;
        private GeuttunDeckForegroundWindow front;
        internal int Starts { get; private set; }
        internal int Stops { get; private set; }
        internal bool IsWatching => listener != null;

        public IDisposable Watch(Action<GeuttunDeckForegroundWindow> changed)
        {
            Check(dispatcherThread == Environment.CurrentManagedThreadId && listener == null, "A single hook starts on the UI thread.");
            listener = changed;
            Starts++;
            return new Release(this);
        }

        public GeuttunDeckForegroundWindow ReadForeground() => front;
        public IReadOnlyList<GeuttunDeckApp> VisibleApps() =>
            [new("code.exe", "Code"), new("reader.exe", "Reader"), new("utility.exe", "Utility")];

        internal void Show(GeuttunDeckForegroundWindow window)
        {
            front = window;
            listener?.Invoke(window);
        }

        private sealed class Release(FakeForeground owner) : IDisposable
        {
            public void Dispose()
            {
                Check(Environment.CurrentManagedThreadId == owner.dispatcherThread && owner.listener != null,
                    "The hook is released once, on its installing thread.");
                owner.listener = null;
                owner.Stops++;
            }
        }
    }
}
