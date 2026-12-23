using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    internal WebLinkLogos? WebLogos { get; init; }
    // A single footprint for hit testing and keyboard navigation. Only the cap moves when pressed.
    public static readonly DependencyProperty KeyFeedbackProperty = DependencyProperty.RegisterAttached(
        "KeyFeedback", typeof(string), typeof(GeuttunDeckView), new PropertyMetadata(null));
    public static void SetKeyFeedback(DependencyObject item, string? value) => item.SetValue(KeyFeedbackProperty, value);
    public static string? GetKeyFeedback(DependencyObject item) => item.GetValue(KeyFeedbackProperty) as string;

    private readonly GeuttunDeckLauncher launcher;
    private readonly Dictionary<int, GeuttunDeckLiveFace> liveFaces = [];
    private GeuttunDeckLiveSampler? liveSampler;
    private SkydiveWindow? skydivePress;
    private (int Slot, string Message)? skydiveWarning;
    internal bool IsSkydivePending => skydivePress != null;
    // false: it failed, and the user should get to read why.
    internal event Action<bool>? SkydiveFinished;
    // Windows can need a while after signing in, or during an update, before it knows the official app. Until then
    // its key has no state. Look again for a minute instead of waiting for the first press.
    private const int SkydiveRetries = 12;
    private readonly DispatcherTimer skydiveRetry = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    private int skydiveRetried;
    internal TimeSpan SkydiveRetryInterval { init => skydiveRetry.Interval = value; }
    private Window? liveWindow;
    private readonly DispatcherTimer keyLight = new() { Interval = TimeSpan.FromMilliseconds(1650) };
    private readonly DispatcherTimer successTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private Button? litKey;
    private bool launching;
    private int revision;
    private const string SequenceCanceled = "! 연속 동작: 중단했습니다.";
    private sealed record SequenceRun(PressSource Source, CancellationTokenSource Cancel)
    {
        internal string? Progress { get; set; }
    }
    private SequenceRun? sequenceRun;
    internal bool IsSequenceRunning => sequenceRun != null;
    internal event EventHandler? SequenceFinished;

    private string? SequenceProgress => sequenceRun is { Cancel.IsCancellationRequested: false } run ? run.Progress : null;
    private int keySize = 1;
    private int wheelDelta;
    private bool wheelPages;
    private bool choosingXL;

    internal int ActiveLiveTimerCount => liveSampler?.IsRunning == true ? 1 : 0;

    internal bool IsXLDropDownOpen => QuickAdd?.IsOpen == true || ShelfOpen || FinderPopup.IsOpen || GridPicker.IsOpen || Pages.IsDropDownOpen || XlProfiles.IsDropDownOpen;

    private void ConfigureXL()
    {
        foreach (var arrow in new[] { Previous, Next })
        {
            arrow.Style = (Style)FindResource("XlNavigation");
            arrow.FontFamily = new FontFamily("Segoe UI");
            arrow.FontSize = 17;
            arrow.Margin = new Thickness(1,0,1,0);
            arrow.MinHeight = 24;
        }
        Pages.MinHeight = 24;
        Pages.HorizontalAlignment = HorizontalAlignment.Stretch;
        PageMenu.Margin = new Thickness(4,0,0,0);
        PageMenu.Style = (Style)FindResource("XlChip");
        PageMenu.MinHeight = 24;
        ProfileMenu.Click += (_, _) => ShowProfileMenu();
        NewProfile.Click += (_, _) =>
        {
            if (current() && state != null && store.Profiles(state).Count < GeuttunDeckStore.MaxProfiles &&
                Window.GetWindow(this) is { } owner)
                EditProfileName(owner, store.ActiveProfile(state), "프로필 추가", "", store.AddProfile);
        };
        ProfileRail.SizeChanged += (_, e) => { if (e.WidthChanged) PaintProfiles(); };
        XlProfiles.SelectionChanged += (_, _) =>
        {
            if (!choosingXL && state != null && XlProfiles.SelectedItem is ComboBoxItem { Tag: string id } && store.ActiveProfile(state) != id)
                Change(() => store.SelectProfile(id));
        };
        MonitorSpace.SizeChanged += (_, e) => { if (e.WidthChanged && IsLoaded) PaintScreenButtons(); };
        XlPager.SizeChanged += (_, e) => { if (e.WidthChanged && IsLoaded && SingleRow) PaintPages(); };
        XlPager.PreviewMouseWheel += (_, e) => WheelXL(e, true);
        MonitorRow.PreviewMouseWheel += (_, e) => WheelXL(e, false);
        PreviewKeyDown += (_, e) =>
        {
            // Open lists keep normal WPF selection semantics.
            if (e.Handled || InWidgetSettings || IsXLDropDownOpen || InspectorOwnsInput(e.OriginalSource as DependencyObject)) return;
            if (e.Key is not (Key.PageUp or Key.PageDown) || Keyboard.Modifiers is not (ModifierKeys.Control or ModifierKeys.None)) return;
            if (Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is ComboBox) return;
            if (state == null || GeuttunDeckStore.VisiblePages(state).Count <= 1) return;
            Step(e.Key == Key.PageUp ? -1 : 1);
            e.Handled = true;
        };
        SizeChanged += (_, _) => { if (IsLoaded && state != null) FitXL(); };
        Keys.SizeChanged += (_, _) =>
        {
            RefreshBackgroundAspect();
            if (InWidgetSettings) return;
            var band = MeasureKeyBand();
            var wide = UseWideKeys();
            if (band == keySize && wide == wideKeys) return;
            keySize = band;
            wideKeys = wide;
            // Initial measure can precede LoadState, in which case Page is
            // still null and no further resize notification is guaranteed.
            foreach (var button in buttons) button.Margin = KeyInset;
            if (Page is { } page)
            {
                PreparePageBackground();
                for (int i = 0; i < buttons.Count; i++)
                {
                    ((SlotButton)buttons[i]).Painted = null;
                    var key = page.Keys.GetValueOrDefault(i);
                    liveFaces.GetValueOrDefault(i)?.RestoreAutomation();
                    buttons[i].Content = XLFace(i, key, key == null || SystemParameters.HighContrast ? null : buttons[i].Background as SolidColorBrush);
                }
                UpdateXLLiveActivity();
            }
        };
        IsVisibleChanged += XLLiveVisibilityChanged;
        skydiveRetry.Tick += (_, _) => RetrySkydive();
        keyLight.Tick += (_, _) => ExtinguishKey();
        successTimer.Tick += (_, _) =>
        {
            successTimer.Stop();
            if (IsLoaded && !editing && !feedbackWarning && Feedback.Text.StartsWith('✓') && !IsSequenceRunning)
                Say("", announce: false);
        };
    }

    private void LoadXL()
    {
        liveWindow = Window.GetWindow(this);
        if (liveWindow != null) liveWindow.StateChanged += XLLiveWindowStateChanged;
        liveSampler = new(() => XLVisible && current(), PaintXLLiveFaces, sources: store.LiveData);
        skydiveRetried = 0;
        SystemEvents.DisplaySettingsChanged += ScreensChanged;
        ReadScreens();
    }

    private void UnloadXL()
    {
        powerSuspended = false;
        skydiveRetry.Stop();
        successTimer.Stop();
        RefreshPressContext(unloading: true);
        SystemEvents.DisplaySettingsChanged -= ScreensChanged;
        if (liveWindow != null) liveWindow.StateChanged -= XLLiveWindowStateChanged;
        liveWindow = null;
        liveSampler?.Dispose();
        liveSampler = null;
        PaintXLLiveFaces();
        liveFaces.Clear();
        foreach (SlotButton button in buttons) button.Painted = null;
        EndRegistrationSession();
        ClearKeyResult();
        wheelDelta = 0;
    }

    private bool powerSuspended;
    private bool XLVisible => !powerSuspended && IsLoaded && IsVisible &&
        liveWindow is { IsVisible: true, WindowState: not WindowState.Minimized };

    internal void PowerTransition(bool suspended)
    {
        if (!IsLoaded) return;
        powerSuspended = suspended;
        ResetDeviceContacts();
        if (suspended) { liveSampler?.Stop(); return; }
        refreshScreensOnShow = true;
        // Resolve monitors and refresh data after the native message returns.
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded && !powerSuspended && refreshScreensOnShow) UpdateXLLiveActivity();
        }, DispatcherPriority.Loaded);
    }

    private void XLLiveVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => UpdateXLLiveActivity();
    private void XLLiveWindowStateChanged(object? sender, EventArgs args) => UpdateXLLiveActivity();

    private void UpdateXLLiveActivity()
    {
        var visible = XLVisible && !ShelfOpen;
        if (visible && refreshScreensOnShow && current()) RefreshLaunchScreens();
        if (!visible)
        {
            RefreshPressContext();
            ExtinguishKey();
        }
        if (skydiveRetried < SkydiveRetries && UnverifiedSkydive().Length > 0) skydiveRetry.Start();
        else skydiveRetry.Stop();
        if (liveSampler == null) return;
        if (visible && liveFaces.Count > 0 && current())
            liveSampler.Start(liveFaces.Values.Any(face => face.Target == "system"),
                liveFaces.Values.Select(face => face.Target));
        else liveSampler.Stop();
        PaintXLLiveFaces();
    }

    private int[] UnverifiedSkydive() => XLVisible && !editing && Page is { } page
        ? page.Keys.Where(item => item.Key < buttons.Count && GeuttunDeckSkydive.Supports(item.Value) && !liveFaces.ContainsKey(item.Key))
            .Select(item => item.Key).ToArray() : [];

    private void RetrySkydive()
    {
        skydiveRetried++;
        if (current())
            foreach (int slot in UnverifiedSkydive())
                if (store.OfficialSkydive(Page!.Keys[slot])) RepaintFace(slot);
        UpdateXLLiveActivity();
    }

    // A new face without redrawing the page, so no press under way is lost.
    private void RepaintFace(int slot)
    {
        if (Page?.Keys.GetValueOrDefault(slot) is not { } key) return;
        liveFaces.GetValueOrDefault(slot)?.RestoreAutomation();
        ((SlotButton)buttons[slot]).Painted = null;
        var color = SystemParameters.HighContrast ? null : KeyColor(key.Color);
        if (color != null) buttons[slot].Background = color;
        buttons[slot].Content = XLFace(slot, key, color);
    }

    private void PaintXLLiveFaces()
    {
        var skydive = liveSampler?.SkydiveSnapshot ?? default;
        // Pressed before there was a reading: show the direction as soon as it is known.
        if (skydivePress is { State: SkydiveState.Unknown } && skydive.State != SkydiveState.Unknown) skydivePress = skydive;
        foreach (var (slot,face) in liveFaces)
        {
            if (state!=null && Page is {} page && page.Keys.GetValueOrDefault(slot) is { Action:"timer" or "stopwatch" } key)
                face.Update(store.TimeKeys.Read(store.ActiveProfile(state),page.Id,slot,key,DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            else
            {
                if (face.Target == GeuttunDeckSkydive.Target && skydivePress is { } tap)
                {
                    face.Update(GeuttunDeckLiveFace.Transition(tap.Working));
                    continue;
                }
                if (face.Target != GeuttunDeckSkydive.Target)
                {
                    face.Update(liveSampler?.ReadingFor(face.Target));
                    continue;
                }
                string? problem = skydiveWarning is { } warning && warning.Slot == slot ? warning.Message : null;
                var reading = GeuttunDeckLiveFace.SkydiveResult(skydive, problem);
                if (problem != null && !reading.Attention) skydiveWarning = null;
                face.Update(reading);
            }
        }
        if (GeuttunDeckLiveFace.Resolved(Feedback.Text, skydive)) Say("", announce: false);
    }

    private bool refreshScreensOnShow;

    internal void RefreshLaunchScreens()
    {
        if (!IsLoaded || !XLVisible || !current()) { refreshScreensOnShow = true; return; }
        refreshScreensOnShow = false;
        ReadScreens();
        if (state != null) PaintScreens();
    }

    private void ScreensChanged(object? sender, EventArgs args)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            RefreshLaunchScreens();
        });
    }

    private void WheelXL(MouseWheelEventArgs args, bool pages)
    {
        if (args.Handled || args.Delta == 0 || Pages.IsDropDownOpen || state == null) return;
        if (wheelPages != pages) { wheelPages = pages; wheelDelta = 0; }
        if (Math.Sign(wheelDelta) != Math.Sign(args.Delta)) wheelDelta = 0;
        wheelDelta += args.Delta;
        args.Handled = true;
        if (Math.Abs(wheelDelta) < Mouse.MouseWheelDeltaForOneLine) return;
        var delta = -Math.Sign(wheelDelta);
        wheelDelta = 0;
        if (pages) Step(delta);
        else
        {
            var choices = screenChoices;
            if (choices.Length < 2) return;
            var index = Array.FindIndex(choices, x => string.Equals(x.Id, state.SelectedMonitorId, StringComparison.OrdinalIgnoreCase));
            SelectScreen(choices[(Math.Max(0, index) + delta + choices.Length) % choices.Length]);
        }
    }

    private string RestingStatus()
    {
        if (Page is not { } page) return "";
        var hidden = page.Keys.Keys.Count(i => i >= buttons.Count);
        if (hidden > 0) return $"키 {hidden}개 보관 중 · 배열을 키우면 다시 보여요.";
        return "";
    }

    private void ExtinguishKey()
    {
        keyLight.Stop();
        if (skydiveWarning is { } warning)
        {
            skydiveWarning = null;
            if (liveFaces.TryGetValue(warning.Slot, out var face) && face.Target == GeuttunDeckSkydive.Target)
                face.Update(liveSampler?.ReadingFor(GeuttunDeckSkydive.Target));
        }
        if (litKey != null) SetKeyFeedback(litKey, null);
        litKey = null;
    }

    private void ClearKeyResult()
    {
        revision++;
        var wasBusy = litKey != null && GetKeyFeedback(litKey) == "busy";
        ExtinguishKey();
        if (wasBusy && skydivePress == null && Feedback.Text.StartsWith('…')) Say("");
    }

    private void Light(Button button, string phase)
    {
        ExtinguishKey();
        if (!XLVisible) return;
        litKey = button;
        SetKeyFeedback(button, phase);
        if (phase != "busy") keyLight.Start();
    }

    private async Task RunXL(PressSource press, GeuttunDeckStep? step, string? variant, bool fresh = false)
    {
        if (state == null) return;
        var generation = revision;
        var key = press.Key;
        var action = step?.Action ?? key.Action;
        var turn = GeuttunDeckActions.Find(action)?.TurnsPage == true;
        var destination = action is "page" or "group" ? step?.Target ?? key.Target : turn
            ? GeuttunDeckStore.CyclePage(state, press.Page, action == "next-page" ? 1 : -1) : press.Page;
        var source = buttons[press.Slot];
        bool SameView() => generation == revision && SamePressSource(press);
        string Caption(string status, bool warning) => variant == null ? status :
            $"{(warning ? "!" : "✓")} {variant}: {ResultDetail(status, GeuttunDeckEditor.StepName(step!, state?.Pages ?? []))}";
        launching = true;
        try
        {
            var monitor = Window.GetWindow(this) is { } owner ? ProPigWindow.GetMonitor(owner) : 0;
            var observation = new GeuttunDeckStore.LaunchObservation
            {
                Reuse = !fresh && step == null && !press.Trial && DirectApp(key) && LauncherActivity.Assisted(store.LinkedLauncher)
            };
            // Only a direct deck press can use the private shelf, never a sequence or remote command.
            var pending = step == null && action == GeuttunDeckActions.Shelf
                ? ShelfHost.Content is GeuttunShelfPanel panel
                    ? panel.UseKey(key.Target, store.WatchSourceKey(press.Profile, press.Page, press.Slot, key, SameView))
                    : Task.FromResult("! 보관함이 준비되지 않았어요.")
                : store.RunAsync(press.Page, press.Slot, SameView, openWidget, key, launcher, monitor, step,
                    observation: observation);
            // For synchronous actions an intermediate status cannot be painted,
            // but it forces layout twice and screen readers announce both states.
            if (!pending.IsCompleted && SameView())
            {
                Light(source, "busy");
                Say($"… {(variant == null ? "" : variant + ": ")}{key.Title} 실행 중");
            }
            var status = await pending;
            if (!SameView()) return;
            var latest = store.ReadAfterLaunch(observation);
            var warning = !status.StartsWith('✓');
            if (!warning && store.ActiveProfile(latest) != press.Profile && action == GeuttunDeckActions.Profile)
            {
                state = latest;
                Display();
                Say(Caption(status, warning));
                return;
            }
            if (!store.SourceKeyMatches(latest, press.Profile, press.Page, press.Slot, key) ||
                latest.ActivePageId != (warning ? press.Page : destination))
            {
                state = latest;
                Display();
                Say("");
                return;
            }
            var closed = !warning && CloseGroupAfterRun(latest, press);
            if (!warning && !press.Trial && step == null) DuoUseHistory.Mark(store.LinkedLauncher.FilePath,key);
            if (turn && !warning && !closed) { state = latest; Display(); }
            if (!closed && (!turn || warning || variant != null && Page?.Id == press.Page))
                Light(source, warning ? "warning" : "ok");
            Say(Caption(status, warning), warning);
        }
        catch (Exception error) when (ExpectedError(error) || error is System.ComponentModel.Win32Exception)
        {
            if (SameView())
            {
                string message = "! " + ErrorText(error);
                Light(source, "warning");
                Say(Caption(message, warning: true), warning: true);
            }
        }
        finally
        {
            launching = false;
            if (ReferenceEquals(litKey, source) && GetKeyFeedback(source) == "busy") ExtinguishKey();
        }
    }

    // The official app can take seconds to open. Meanwhile the deck stays usable: other keys, another page, a
    // redraw or a device change do not touch a press that is under way. Hiding or editing the deck, changing
    // the key, and switching the profile or account end it.
    private async Task RunSkydive(PressSource press)
    {
        bool Stands() => XLVisible && !editing && current() && state != null &&
            store.SourceKeyMatches(state, press.Profile, press.Page, press.Slot, press.Key);
        bool InView() => Stands() && state!.ActivePageId == press.Page && press.Slot < buttons.Count;

        // Windows could not verify the app when this key was drawn. Give it its live face now.
        if (!liveFaces.ContainsKey(press.Slot))
        {
            RepaintFace(press.Slot);
            UpdateXLLiveActivity();
        }
        // Never reverse a stop into a start if the host idles between down and up.
        var shown = press.SkydiveAtDown ?? default;
        var observation = new GeuttunDeckStore.LaunchObservation
        {
            SkydiveAtPress = shown,
            SkydiveMayStart = liveSampler?.SkydiveWasWorking != true,
            SkydiveSource = (PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource)?.Handle ?? 0
        };
        skydivePress = shown;
        string progress = shown.State == SkydiveState.Unknown ? "… Skydive 상태 확인 중"
            : shown.Working ? "… Skydive 중지 확인 중" : "… Skydive 음성 연결 중";
        string status;
        try
        {
            var pending = store.RunAsync(press.Page, press.Slot, Stands, openWidget, press.Key, launcher, 0,
                followActivePage: true, observation: observation);
            if (!pending.IsCompleted)
            {
                Light(buttons[press.Slot], "busy");
                PaintXLLiveFaces();
                Say(progress);
            }
            status = await pending;
        }
        catch (Exception error) when (ExpectedError(error) || error is System.ComponentModel.Win32Exception)
        { status = "! " + ErrorText(error); }
        finally { skydivePress = null; }

        bool worked = status.StartsWith('✓');
        liveSampler?.RefreshSkydive(observation.SkydiveResult);
        if (worked && InView())
        {
            DuoUseHistory.Mark(store.LinkedLauncher.FilePath, press.Key);
            try { CloseGroupAfterRun(state!, press); }
            catch (Exception error) when (ExpectedError(error)) { /* The folder just stays open. */ }
        }
        if (InView())
        {
            Light(buttons[press.Slot], worked ? "ok" : "warning");
            if (!worked) skydiveWarning = (press.Slot, status);
        }
        PaintXLLiveFaces();
        if (Stands()) Say(status, warning: !worked);
        else if (Feedback.Text == progress) Say("", announce: false);
        SkydiveFinished?.Invoke(worked);
    }

    private bool CancelSequenceFrom(PressSource source)
    {
        if (sequenceRun?.Source != source) return false;
        CancelSequence(announce: true);
        return true;
    }

    private bool CancelSequence(bool announce = false)
    {
        if (sequenceRun is not { Cancel.IsCancellationRequested: false } run) return false;
        run.Cancel.Cancel();
        if (announce)
        {
            ExtinguishKey();
            Say(SequenceCanceled, warning: true);
        }
        return true;
    }

    private void PaintSequenceProgress()
    {
        if (sequenceRun is not { } run || SequenceProgress is not { } message) return;
        if (Page?.Id == run.Source.Page && run.Source.Slot < buttons.Count) Light(buttons[run.Source.Slot], "busy");
        Say(message);
    }

    private async Task RunSequenceXL(PressSource source)
    {
        if (source.Key.Steps is not { Count: > 0 } steps) return;
        using var cancel = new CancellationTokenSource();
        var run = new SequenceRun(source, cancel);
        sequenceRun = run;
        launching = true;

        bool ViewCurrent() => !cancel.IsCancellationRequested && SamePressSource(source, requireActivePage: false);
        var currentKey = store.WatchSourceKey(source.Profile, source.Page, source.Slot, source.Key, ViewCurrent);
        void RequireCurrent()
        {
            if (!currentKey()) throw new OperationCanceledException();
        }

        var result = $"✓ 연속 동작: {steps.Count}단계를 실행했습니다.";
        var stepNumber = 1;
        var stepName = source.Key.Title;
        string Failure(string reason) => $"! 연속 동작: {stepNumber}/{steps.Count}단계 ‘{stepName}’에서 멈췄습니다: {reason}";
        try
        {
            var monitor = Window.GetWindow(this) is { } owner ? ProPigWindow.GetMonitor(owner) : 0;
            for (var i = 0; i < steps.Count; i++)
            {
                // Give queued input a chance to cancel even when each step runs synchronously with no delay.
                await Dispatcher.Yield(DispatcherPriority.Background);
                stepNumber = i + 1;
                var step = steps[i];
                stepName = GeuttunDeckEditor.StepName(step, state?.Pages ?? []);
                RequireCurrent();
                run.Progress = $"… {source.Key.Title} · {stepNumber}/{steps.Count} {stepName}";
                PaintSequenceProgress();
                if (step.Delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(step.Delay), KeyClock, cancel.Token);
                RequireCurrent();
                var status = await store.RunAsync(source.Page, source.Slot, ViewCurrent, openWidget,
                    source.Key, launcher, monitor, step, followActivePage: true);
                RequireCurrent();
                if (status.StartsWith('✓')) continue;
                result = Failure(ResultDetail(status, "동작을 실행할 수 없습니다."));
                break;
            }
        }
        catch (OperationCanceledException) { result = SequenceCanceled; }
        catch (Exception error) when (ExpectedError(error) || error is System.ComponentModel.Win32Exception)
        {
            result = Failure(ErrorText(error));
        }
        finally
        {
            sequenceRun = null;
            launching = false;
            if (source.Slot < buttons.Count && litKey == buttons[source.Slot] && GetKeyFeedback(litKey) == "busy") ExtinguishKey();
            SequenceFinished?.Invoke(this, EventArgs.Empty);
        }

        if (cancel.IsCancellationRequested) result = SequenceCanceled;
        if (!CanLaunchKey || source.Trial != editing)
        {
            if (Feedback.Text == run.Progress)
                Say(result, warning: result.StartsWith('!'), announce: !editorDialogOpen && XLVisible && current());
            return;
        }
        WithFeedback(() =>
        {
            var latest = store.Read();
            var sameKey = store.SourceKeyMatches(latest, source.Profile, source.Page, source.Slot, source.Key);
            // Keep the running key in view while steps turn pages. Show the saved destination when the run ends.
            var closed = sameKey && result.StartsWith('✓') && CloseGroupAfterRun(latest, source);
            if (!closed && (!sameKey || latest.ActivePageId != state?.ActivePageId))
            {
                state = latest;
                Display();
            }
            var status = sameKey ? result : SequenceCanceled;
            var warning = status.StartsWith('!');
            if (sameKey && Page?.Id == source.Page && source.Slot < buttons.Count) Light(buttons[source.Slot], warning ? "warning" : "ok");
            if (Feedback.Text != status) Say(status, warning);
        });
    }

    private static string ResultDetail(string status, string fallback)
    {
        var detail = status.TrimStart('✓', '!', ' ');
        return detail.Length == 0 ? fallback : detail;
    }

    private static string CompactTitle(GeuttunDeckKey key)
    {
        // Shorten our supplied captions in small windows. A name chosen in the editor always wins.
        if (key.Action == "next-page" && key.Title == "다음 페이지") return "다음";
        if (key.Action == "previous-page" && key.Title == "이전 페이지") return "이전";
        if (key.Action != "widget" || !GeuttunDeckStore.WidgetTargets.TryGetValue(key.Target, out var original) || key.Title != original)
            return key.Title;
        return key.Target switch
        {
            "clock" => "시계", "system" => "시스템", "memo-workspace" => "메모", "todo-planner" => "할 일", "usage" => "사용량",
            "bookmarks" => "북마크", "market" => "증시", "habit-daily" => "습관", "quick-launcher" => "런처", _ => key.Title
        };
    }

    private void FitStatusText()
    {
        var wrap = ActualWidth < 520 && Feedback.Text.StartsWith('!');
        Feedback.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Feedback.MaxHeight = wrap ? 38 : double.PositiveInfinity;
    }

    public static readonly DependencyProperty LauncherFaceProperty = DependencyProperty.RegisterAttached(
        "LauncherFace", typeof(bool), typeof(GeuttunDeckView), new PropertyMetadata(false));
    public static bool GetLauncherFace(DependencyObject target) => (bool)target.GetValue(LauncherFaceProperty);
    public static readonly DependencyProperty EmptyLauncherFaceProperty = DependencyProperty.RegisterAttached(
        "EmptyLauncherFace", typeof(bool), typeof(GeuttunDeckView), new PropertyMetadata(false));
    public static bool GetEmptyLauncherFace(DependencyObject target) => (bool)target.GetValue(EmptyLauncherFaceProperty);

    private void ShowAddTile(Grid grid, bool small)
    {
        var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1,10 H19 M10,1 V19"),
            StrokeThickness = 1.8, Width = 20, Height = 20, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "HabitText");
        var tile = new Border { Width = 54 * scale, Height = 54 * scale, CornerRadius = new(15),
            HorizontalAlignment = HorizontalAlignment.Center, Child = icon };
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        tile.SetResourceReference(Border.BackgroundProperty, !appearance.Classic && !SystemParameters.HighContrast
            ? "DeckLauncherSelected" : "GeuttunBrushAccentSoft");
        var plus = new Viewbox { StretchDirection = StretchDirection.DownOnly, Margin = new(2, small ? 1 : 3, 2, 0), Child = tile };
        AutomationProperties.SetAutomationId(plus, "DeckAddHere");
        grid.Children.Add(plus);
        if (showLabels)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var caption = new TextBlock { Text = "키 추가", FontSize = (keySize == 0 ? 10 : small ? 11 : 13) * scale,
                FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(1,0,1,small ? 0 : 2) };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            PlaceKeyCaption(grid, caption, plus);
        }
    }

    private UIElement XLFace(int slot, GeuttunDeckKey? key, SolidColorBrush? color)
    {
        ((SlotButton)buttons[slot]).Caption = null;
        ((SlotButton)buttons[slot]).StillPicture = null;
        liveFaces.Remove(slot);
        var launcherFace = !editing && !appearance.Classic && backdropPicture == null && !SystemParameters.HighContrast;
        buttons[slot].SetValue(LauncherFaceProperty, launcherFace);
        buttons[slot].SetValue(EmptyLauncherFaceProperty, launcherFace && key == null && slot != addSlot && !IsBackSlot(slot));
        if (IsBackSlot(slot))
        {
            var back = new TextBlock { Text = BackCaption, FontSize = 13, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            back.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
            return back;
        }
        ApplyBackgroundTile(slot, key);
        var grid = new Grid { ClipToBounds = true, Margin = new Thickness(keySize == 0 ? 0 : 1) };
        var ink = color == null ? null : GeuttunDeckEditor.OnColor(color);
        var small = keySize < 2;
        var disconnected = key?.Action == "launcher-group" && !linkedChoices.ContainsKey(key.Target) || MissingProfile(key);
        var showCaption = key != null && (showLabels || editing || disconnected);
        grid.RowDefinitions.Add(new RowDefinition());
        if (showCaption) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (key == null && Page?.IsReserved(slot) == true)
        {
            var saved = new TextBlock { Text = "보관", FontSize = 11, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            saved.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            grid.Children.Add(saved);
        }
        else if (key == null && slot == addSlot)
        {
            ShowAddTile(grid, small);
        }
        else if (key == null)
        {
            var empty = new TextBlock { Text = editing ? "+" : "·", FontFamily = new FontFamily("Segoe UI"),
                FontSize = editing ? 20 : 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (editing && !small && slot == FirstFreeSlot())
            {
                empty.Text = "＋\n여기 놓기";
                empty.FontSize = 11;
                empty.TextWrapping = TextWrapping.Wrap;
                empty.TextAlignment = TextAlignment.Center;
            }
            else if (!SystemParameters.HighContrast) empty.Opacity = editing ? .65 : launcherFace ? .24 : .48;
            empty.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            grid.Children.Add(empty);
        }
        else
        {
            var linked=key.Action=="launcher-group" ? linkedChoices.GetValueOrDefault(key.Target) : null;
            var custom = GeuttunDeckArtwork.LoadKeyImage(key.Image??linked?.Image);
            var brand = GeuttunDeckBrandFace.Create(key, buttons[slot]);
            FrameworkElement symbol = custom?.Create(66) ??
                (linked?.Symbol is {} symbolText ? LauncherTools.Text(symbolText,false,34) : null) ?? AutomaticGroupImage(key, ink) ?? brand ??
                (GeuttunDeckMedia.Face(key) is { } glyph ? GeuttunDeckEditor.Glyph(glyph, 36, ink) : null) ??
                GeuttunDeckEditor.Graphic(linked?.Icon??key.Icon, 36, ink, key.Action == "previous-page");
            double size = (custom == null && brand == null ? 34 : 64) * scale;
            if (custom is { Animation: null } && symbol is Image still &&
                launcherFace && !GeuttunDeckLiveFace.Supports(key) && key.KeyWarning() == null)
                ((SlotButton)buttons[slot]).StillPicture = still;
            if (launcherFace && custom == null && brand == null)
            {
                symbol = new Border { Background = color, CornerRadius = new CornerRadius(15), Padding = new Thickness(10), Child = symbol };
                size = 54 * scale;
            }
            var box = new Viewbox { Child = symbol, MaxWidth = size, MaxHeight = size, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Margin = new Thickness(2, keySize == 0 ? 0 : small ? 1 : 3, 2, 0), HorizontalAlignment = HorizontalAlignment.Center };
            Border? readingPlate = null;
            bool skydive = store.OfficialSkydive(key);
            bool live = skydive || (!GeuttunDeckSkydive.Supports(key) && GeuttunDeckLiveFace.Supports(key));
            // Without a caption keep the full device name on the key itself.
            var signal = showCaption && !editing && !SystemParameters.HighContrast &&
                (skydive || key is { Action: "audio", Target: "mic", Image: null })
                ? new GeuttunDeckSignal(!skydive, (symbol as Image)?.Source) : null;
            if (launcherFace && live && signal == null)
            {
                // Readings replace the icon. Give them a stable theme surface independent of the saved key colour.
                readingPlate = new Border { CornerRadius = new(15), Margin = box.Margin, MaxWidth = 74 * scale,
                    MaxHeight = 54 * scale, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
                readingPlate.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceRaised");
                grid.Children.Add(readingPlate);
                box.Margin = new Thickness(4, box.Margin.Top, 4, 0);
            }
            if (WebLinkLogos.Automatic(key))
                WebLogos?.Bind(box, key.Target, 66, logo =>
                {
                    box.MaxHeight = box.MaxWidth = 64 * scale;
                    box.Child = logo;
                });
            grid.Children.Add(box);
            if (key.Action == "group")
            {
                var mark = GeuttunDeckEditor.Graphic("folder", 11, ink);
                mark.HorizontalAlignment = HorizontalAlignment.Right;
                mark.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetRowSpan(mark, grid.RowDefinitions.Count);
                AutomationProperties.SetAutomationId(mark, "XLGroupMark");
                grid.Children.Add(mark);
            }
            if (live)
                liveFaces[slot] = new(skydive ? GeuttunDeckSkydive.Target : GeuttunDeckLiveFace.LiveTarget(key.Target),
                    buttons[slot], box, keySize, scale, launcherFace ? null : ink, readingPlate, signal);
            if (showCaption)
            {
                var label = FaceTitle(key);
                if (key.Action == "launcher-group" && linkedChoices.GetValueOrDefault(key.Target) is { Count: 1 } single)
                    label = single.Name;
                var caption = new TextBlock { Text = label, TextAlignment = TextAlignment.Center, FontSize = (keySize == 0 ? 10 : small ? 11 : launcherFace ? 13 : 12) * scale,
                    FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = small || launcherFace && Layout.LayoutTransform.Value.M11<=1 ? TextWrapping.NoWrap : TextWrapping.Wrap, MaxHeight = (small ? 16 : 36) * scale,
                    Margin = new Thickness(1, 0, 1, small ? 0 : 2) };
                if (ink != null && !launcherFace) caption.Foreground = ink; else caption.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
                PlaceKeyCaption(grid, caption, box, readingPlate);
                if (key.Action == "web" && label.Contains('.') && !label.Contains(' '))
                {
                    // Avoid a single letter on the last line of a domain name.
                    caption.TextWrapping = TextWrapping.NoWrap;
                    if (editing && !small) caption.FontSize = 11 * scale;
                }
                ((SlotButton)buttons[slot]).Caption = caption;
            }
            if (key.Look is { } look && !SystemParameters.HighContrast)
                Decorate(grid, ((SlotButton)buttons[slot]).Caption, look, scale);
            if (key.ButtonLocked)
            {
                var padlock=new Border { Margin=new(3), CornerRadius=new(5), Padding=new(3), IsHitTestVisible=false,
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                    Child=new TextBlock { FontFamily=new FontFamily("Segoe MDL2 Assets"),Text="\uE72E",FontSize=10 } };
                padlock.SetResourceReference(Border.BackgroundProperty,"GeuttunBrushSurfaceRaised");
                Grid.SetColumnSpan(padlock,2);
                if (editing) padlock.Margin=new(18,2,2,2);
                grid.Children.Add(padlock);
            }
        }
        if (editing && keySize > 0)
        {
            var number = new TextBlock { Text = (slot + 1).ToString("00"), FontFamily = new FontFamily("Segoe UI"), FontSize = 9,
                Margin = new Thickness(2,0,0,0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            if (ink != null) number.Foreground = ink; else number.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            grid.Children.Add(number);
        }
        if (editing && slot >= GeuttunDeckGrid.Default.Capacity)
        {
            if (!SystemParameters.HighContrast)
                foreach (UIElement child in grid.Children) child.Opacity *= .64;
            var dot = new Border { Width = 5, Height = 5, CornerRadius = new(3), Margin = new(3,0,0,3),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false };
            if (ink != null) dot.Background = ink;
            else dot.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushAccent");
            AutomationProperties.SetAutomationId(dot, "XLScreenOnly");
            grid.Children.Add(dot);
        }
        bool missingTarget = disconnected || key?.KeyWarning() != null;
        bool missingArt = key?.Image is { } picture && !GeuttunDeckArtwork.IsThumbnail(picture);
        if (missingTarget || missingArt)
        {
            var mark = new TextBlock { Text = "!", FontSize = 10, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 2, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
            if (ink != null && !launcherFace) mark.Foreground = ink;
            else mark.SetResourceReference(TextBlock.ForegroundProperty, "GeuttunBrushStatusAttention");
            AutomationProperties.SetAutomationId(mark, missingTarget ? "XLKeyNeedsTarget" : "XLKeyNeedsArtwork");
            if (missingArt) AutomationProperties.SetName(mark, GeuttunDeckArtwork.MissingArtworkHint);
            Grid.SetRowSpan(mark, grid.RowDefinitions.Count);
            grid.Children.Add(mark);
        }
        if(!editing && key is { Action:"app" or "launcher-group" })
            LauncherActivity.Badge(grid,buttons[slot],store.LinkedLauncher,key.Action=="app"?key.Target:null,
                key.Action=="launcher-group"?key.Target.Split('/').Last():null,disconnected,deck:true);
        return grid;
    }
}
