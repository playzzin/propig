using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView : UserControl, IDisposable
{
    private readonly QuickLauncherStore store;
    internal WebLinkLogos? WebLogos { get; init; }
    private readonly Func<bool> current;
    private readonly Action<ProcessStartInfo>? start;
    private readonly Func<string, uint>? activate;
    private readonly Func<IDataObject?> readClipboard;
    private readonly StackPanel body = new() { Margin = new Thickness(10, 9, 10, 6) };
    private readonly StackPanel groups = new(), form = new();
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentPresenter sheetHistory = new();
    private readonly TextBlock count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock dropHint = new();
    private readonly Button drop;
    private readonly bool compact;
    private readonly Grid managerRoot;
    private readonly Border sheetHeader = new();
    private readonly ContentPresenter placementActions = new();
    private readonly Border formFrame;
    private readonly HashSet<string> expanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> groupButtons = new(StringComparer.Ordinal);
    private LauncherState? state;
    private ContextMenu? menu;
    private TextBox? input;
    private string? formGroup;
    private bool busy, disposed, readAttempted;
    private bool showDropHint = true;
    private int lifetime;
    internal TimeProvider RunClock { get; init; } = TimeProvider.System;
    private (At View, string Group, int? Index)? lastRun;
    private long lastRunAt;
    private readonly record struct At(int Lifetime, long Revision, QuickLauncherStore.EditProof? SourceProof);
    private At VisibleStamp() => new(lifetime, state?.Revision ?? 0, state?.SourceProof);

    internal QuickLauncherView(QuickLauncherStore store, Func<bool> current, Action<ProcessStartInfo>? start = null,
        Func<string, uint>? activate = null, Func<IDataObject?>? readClipboard = null, bool compact = true,
        Func<string,string,System.Windows.Media.Imaging.BitmapSource?>? readSkinImage = null,
        IGeuttunDeckForegroundSource? profileSource = null, Action<IDataObject>? writeClipboard = null)
    {
        this.store = store;
        this.profileSource = profileSource ?? new GeuttunDeckWindowsForegroundSource();
        this.readSkinImage = readSkinImage;
        this.compact = compact;
        this.current = current;
        this.start = start;
        this.activate = activate;
        this.readClipboard = readClipboard ?? Clipboard.GetDataObject;
        this.writeClipboard = writeClipboard ?? (data => Clipboard.SetDataObject(data, false));
        SetResourceReference(FontFamilyProperty, "GeuttunFontSans");
        SetResourceReference(ForegroundProperty, "HabitText");
        AutomationProperties.SetName(this, "그뚠 런처");
        var root = new Grid { AllowDrop = true };
        root.SetResourceReference(BackgroundProperty, "GeuttunBrushSurface");
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new());
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.Children.Add(sheetHeader);
        Grid.SetRow(scroll, 1);
        Grid.SetRow(placementActions, 2);
        scroll.SetResourceReference(StyleProperty, "HabitScrollViewer");
        scroll.PanningMode = PanningMode.VerticalOnly;
        AutomationProperties.SetAutomationId(scroll, "QuickLauncherScroll");
        scroll.Content = body;
        root.Children.Add(scroll);
        root.Children.Add(placementActions);
        drop = MakeDropZone();
        body.Children.Add(drop);
        formFrame = Surface(form, "GeuttunBrushSurfaceSunken");
        formFrame.Padding = new Thickness(9);
        formFrame.Margin = new Thickness(0, 6, 0, 2);
        formFrame.Visibility = Visibility.Collapsed;
        body.Children.Add(formFrame);
        catalogHeading = MakeHeading();
        if (!compact) body.Children.Add(catalogHeading);
        body.Children.Add(groups);
        status.Margin = new Thickness(13, 3, 13, 6);
        status.FontSize = 11;
        status.Visibility = Visibility.Collapsed;
        status.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        Identify(status, "QuickLauncherStatus", "런처 상태");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var footer = new DockPanel();
        DockPanel.SetDock(sheetHistory, Dock.Right);
        footer.Children.Add(sheetHistory);
        footer.Children.Add(status);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);
        managerRoot = root;
        WidgetFlyout.UseImmediateMenus(this);
        WidgetFlyout.UseImmediateMenus(managerRoot);
        Content = compact ? MakeDock() : root;
        if (compact) root.PreviewKeyDown += OnKeyDown;
        WireDrop(root, null);
        PreviewKeyDown += OnKeyDown;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnVisibilityChanged;
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        var scale = WidgetPresentation.ValidScale(placement.ScalePercent) / 100d;
        if (compact)
        {
            // Shrinking the floating dock must not shrink its settings into an unreadable sheet.
            sheetScale = Math.Max(1, scale);
            LayoutSheet();
        }
        else LayoutTransform = new ScaleTransform(scale, scale);
        bool previousHint = showDropHint;
        showDropHint = placement.IsVisible("drop-hint");
        dropHint.Visibility = showDropHint ? Visibility.Visible : Visibility.Collapsed;
        if (previousHint != showDropHint && compact && state?.Groups.Count == 0) RenderDock();
        if (compact && previousHint != showDropHint) PaintLayoutMode();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (disposed) return;
        lifetime++;
        RefreshSession();
        if (!readAttempted) QueueRefresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Leave();

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (disposed || !IsLoaded) return;
        if (compact)
        {
            if (IsVisible) AttachInputMonitor();
            else DetachInputMonitor();
        }
        if (!IsVisible) Leave();
        else QueueRefresh();
    }

    private void QueueRefresh()
    {
        var ticket = lifetime;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (ticket == lifetime) RefreshSession();
        }));
    }

    internal void RefreshSession()
    {
        if (!Live)
        {
            if (readAttempted) Leave();
            return;
        }
        if (!readAttempted && IsVisible) Reload();
    }

    private void Leave()
    {
        if (ProgramFinder is { } finder) finder.IsOpen = false;
        StopKnob();
        GeuttunDeckStore.RoutingChanged -= OnRoutingChanged;
        routing = null;
        StopAppSwitch();
        ClearEditSteps();
        rememberedPages.Clear();
        shownProfile = null;
        pageAnchor = 0;
        clip = null;
        PaintCutMark();
        lastEdit = null;
        lifetime++;
        ClearLayoutEditing(); CloseDockWindows();
        if (menu != null) menu.IsOpen = false;
        menu = null;
        drag = null;
        ClearHighlight();
        busy = false;
        sheetHeader.IsEnabled = body.IsEnabled = true;
        lastRun = null;
        readAttempted = false;
        state = null;
        dockList?.Children.Clear();
        vacantPaint.Clear();
        slotFocus.Clear();
        dockButtons.Clear();
        CloseForm();
        groupButtons.Clear();
        groups.Children.Clear();
        expanded.Clear();
        count.Text = "";
        status.Text = "";
        status.Visibility = Visibility.Collapsed;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        IsVisibleChanged -= OnVisibilityChanged;
        PreviewKeyDown -= OnKeyDown;
        if (compact) DetachDockEvents();
        Leave();
    }

    private bool Live => !disposed && IsLoaded && current();
    private At? Position()
    {
        if (!readAttempted) RefreshSession();
        return !busy && !DockInputBlocked && Live && state != null ? VisibleStamp() : null;
    }
    private bool Valid(At at) => Live && state != null && at == VisibleStamp();

    private void Reload()
    {
        readAttempted = true;
        try
        {
            state = store.Read();
            if (compact) LoadRouting();
            if (compact) ReadDockAppearance();
            RenderGroups();
        }
        catch (Exception error) when (Expected(error))
        {
            state = null;
            RenderGroups();
            Say(GeuttunDeckView.ErrorText(error), true);
        }
    }

    private void Save(At at, Func<LauncherState> write, string message, string? focus = null, bool showCreated = false,
        LauncherGroup? cleared = null)
    {
        if (busy || !Valid(at)) return;
        try
        {
            var previous=state!;
            state = RememberEdit(at, write, message);
            if (cleared != null)
            {
                moveSource = null;
                // Return to the dock for the same undo action from either editor or management list.
                if (compact) standaloneForm = true;
            }
            if(showCreated && compact && state.Groups.FirstOrDefault(g=>previous.Groups.All(old=>old.Id!=g.Id)) is {} created)
            { focus=created.Id; pageAnchor = created.Slot ?? 0; }
            CloseForm();
            RenderGroups();
            Say(message, cleared: cleared, offerUndo: state.Revision != at.Revision);
            FocusGroup(focus);
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
    }

    private void Report(At at, Exception error)
    {
        if (!Live || lifetime != at.Lifetime) return;
        if (error is WidgetSettingsBusyException)
        {
            Say(error.Message, true);
            return;
        }
        try
        {
            var latest = store.Read();
            if (state?.Revision != latest.Revision || error is QuickLauncherStore.HistoryConflict)
            {
                ForgetEdits();
                CloseForm();
                if (state?.ActiveProfileId != latest.ActiveProfileId || error is QuickLauncherStore.HistoryConflict)
                {
                    if (busy) SetBusy(false);
                    lifetime++;
                    ClearLayoutEditing();
                    StopImport(); drag=null; ClearHighlight(); expanded.Clear(); lastRun=null; sheetGroup=null;
                    if (menu != null) menu.IsOpen=false;
                }
                state = latest;
                if (compact) ReadDockAppearance();
                RenderGroups();
            }
        }
        catch (Exception readError) when (Expected(readError))
        {
            if (readError is WidgetSettingsBusyException)
            {
                Say(readError.Message, true);
                return;
            }
            if (readError is IOException or UnauthorizedAccessException or SecurityException &&
                Valid(at) && (formFrame.IsVisible || sheetGroup != null || profileDraftField != null))
            {
                Say(GeuttunDeckView.ErrorText(readError) + " 입력은 남겨 뒀어요. 다시 저장해 주세요.", true);
                return;
            }
            state = null;
            CloseForm();
            RenderGroups();
            Say(GeuttunDeckView.ErrorText(readError), true);
            return;
        }
        Say(GeuttunDeckView.ErrorText(error), true);
    }

    private async Task Register(At at, string? groupId, IReadOnlyList<GeuttunDeckDropData.Entry> entries, bool? insertAfter = null, string? chosenName = null, int? emptySlot = null, bool directSlot = false,
        LauncherItem[]? copied = null, Func<bool>? sourceCurrent = null)
    {
        if (busy || !Valid(at)) return;
        if (entries.Count == 0 || entries.Count > GeuttunDeckDropData.Limit)
        {
            Say($"한 번에 1~{GeuttunDeckDropData.Limit}개 항목을 선택하세요.", true);
            return;
        }
        bool restoreFocus = IsKeyboardFocusWithin;
        SetBusy(true);
        try
        {
            // Copy the OLE data on the UI thread before resolving the user's chosen paths.
            var items = await Task.Run(() => entries.Select(QuickLauncherStore.FromEntry).ToArray());
            if (!Valid(at) || sourceCurrent?.Invoke() == false) return;
            if (copied == null && WebLogos != null)
                for (int i = 0; i < items.Length; i++)
                    if (items[i].Action == "web") items[i] = items[i] with { Icon = "globe" };
            if (copied != null)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i].Action != copied[i].Action) throw new ArgumentException("바로가기 종류가 바뀌었어요. 다시 등록해 주세요.");
                    items[i] = items[i] with { Title = copied[i].Title, Icon = copied[i].Icon, DeckImage = copied[i].DeckImage };
                }
            }
            if (chosenName != null && items.Length == 1) items[0] = items[0] with { Title = chosenName };
            var before = state!;
            bool spread = directSlot && emptySlot.HasValue && groupId == null && items.Length > 1 &&
                (copied != null || items.All(i => i.Action == "app"));
            LauncherState AddItems() => spread ? store.AddSeparately(at.Revision, items, emptySlot) :
                emptySlot is {} slot && groupId == null ? store.AddAt(at.Revision, slot, chosenName, items) :
                insertAfter.HasValue && groupId != null ? store.Insert(at.Revision, groupId, insertAfter.Value, items) :
                store.Add(at.Revision, groupId, groupId == null ? chosenName : null, items);
            state = RememberEdit(at, AddItems, copied != null ? "그뚠뎃에서 복사" : "바로가기 등록");
            if (copied == null && state.Revision != before.Revision && WebLogos != null)
                foreach (var item in items.Where(i => i.Action == "web"))
                    _ = WebLogos.Get(item.Target, register: true);
            bool created = groupId == null || insertAfter.HasValue;
            var saved = created ? state.Groups.First(g => before.Groups.All(old => old.Id != g.Id)) :
                state.Groups.First(g => g.Id == groupId);
            if(compact && created && saved.Slot is {} savedSlot) pageAnchor = savedSlot;
            CloseForm();
            RenderGroups();
            // The notice captures a revision ticket via Position(), which rejects busy views.
            SetBusy(false);
            if (spread) Say($"{saved.Slot + 1}번부터 빈칸에 바로가기 {state.Groups.Count - before.Groups.Count}개를 등록했어요.", offerUndo: true);
            else if (created && compact) Say($"{saved.Slot + 1}번 칸에 ‘{saved.Name}’을 등록했어요.", offerUndo: true);
            else if (created) Say($"‘{saved.Name}’ 바로가기를 만들었습니다.");
            else if (state.Revision == before.Revision) Say("이미 그룹에 등록된 항목입니다.");
            else Say($"‘{saved.Name}’에 항목을 추가했습니다.", offerUndo: true);
            if (restoreFocus) FocusGroup(saved.Id);
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
        finally { if (busy && lifetime == at.Lifetime) SetBusy(false); }
    }

    private sealed record RetryGroup(At At, string Group, int[] Failed);
    private RetryGroup? retryGroup;

    internal Func<string, string>? PreviewExternal { get; init; }

    private async Task Run(At at, string groupId, int? index, RetryGroup? retry = null, string? dialLabel = null)
    {
        var generation = launchGeneration;
        bool Current() => generation == launchGeneration && !DockInputBlocked && !dockFolded && IsVisible && Valid(at);
        if (busy || !Current() || retry != null &&
            (!ReferenceEquals(retryGroup,retry) || retry.At != at || retry.Group != groupId)) return;
        // The non-modal confirmation can lose focus to its owner. Enter or Space on
        // the dock underneath must not start a program while removal is pending.
        if (removalCancel is { IsVisible: true } cancel)
        {
            ManagerWindow?.Activate();
            cancel.Focus();
            return;
        }
        if(compact && editingLayout) { Say("배치 편집을 마치면 바로가기를 열 수 있습니다."); return; }
        // An edited button can keep its group ID but open a different destination.
        var identity = (at, groupId, index);
        var now = RunClock.GetTimestamp();
        if (retry == null && lastRun == identity && RunClock.GetElapsedTime(lastRunAt, now).TotalMilliseconds <
            System.Windows.Forms.SystemInformation.DoubleClickTime) return;
        lastRun = identity;
        lastRunAt = now;
        retryGroup = null;
        if (dialLabel != null) RemoveSelectionRing();
        SetBusy(true);
        try
        {
            if (dialLabel != null) DockNotice($"‘{dialLabel}’ 실행 준비 중", false);
            if (PreviewExternal != null)
            {
                var group = state!.Groups.FirstOrDefault(g => g.Id == groupId);
                if (group == null || index is int i && (uint)i >= group.Items.Count) return;
                Say(PreviewExternal(index is int single ? group.Items[single].Title : group.Name));
                return;
            }
            var result = await QuickLauncherRunner.RunAsync(store, state!, groupId, index, Current, start, activate,
                reuseApps:appearance.ReuseApps, retry:retry?.Failed);
            if (!Current()) return;
            if (!result.Canceled && result.FailedIndices.Length != 0) retryGroup = new(at,groupId,result.FailedIndices);
            if (!result.Canceled && result.Failed == 0 && retry == null &&
                state!.Groups.FirstOrDefault(g => g.Id == groupId) is { } launched)
            {
                var key = index is int member && launched.Items.ElementAtOrDefault(member) is { } item
                    ? ProgramTransfer.ItemKey(item.Title,item) : ProgramTransfer.AsKey(state.ActiveProfileId,launched);
                DuoUseHistory.Mark(store.FilePath,key);
            }
            Say(result.Message, result.Failed > 0 || result.Canceled);
        }
        catch (Exception error) when (Expected(error)) { if (Current()) Report(at, error); }
        finally { if (lifetime == at.Lifetime) SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        if(value) ClearKnobSelection();
        busy = value;
        sheetHeader.IsEnabled = body.IsEnabled = !value;
        if (dockList != null) dockList.IsEnabled = !value;
        RefreshNavigationAvailability();
    }

    private void FocusGroup(string? id)
    {
        var ticket = lifetime;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (ticket != lifetime || !Live || menu?.IsOpen == true) return;
            if (compact && ManagerWindow == null)
            {
                RevealDockGroup(id);
                if (id != null && dockButtons.TryGetValue(id, out var tile)) tile.Focus();
                else DockEntryAnchor?.Focus();
            }
            else if (id != null && groupButtons.TryGetValue(id, out var button)) button.Focus();
            else drop.Focus();
        }));
    }

    private void Say(string message, bool warning = false, LauncherGroup? cleared = null, bool offerUndo = false)
    {
        showingButtonCopy = false;
        message = store.WithBackupNotice(message);
        status.Text = message;
        status.Visibility = Visibility.Visible;
        ShowSheetHistory(offerUndo && !warning);
        status.SetResourceReference(TextBlock.ForegroundProperty, warning ? "GeuttunBrushStatusAttention" : "HabitMuted");
        AutomationProperties.SetName(status, message);
        UIElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (compact && ManagerWindow == null && (offerUndo || cleared != null || !TryRefreshNotice(message, warning)))
            DockNotice(message, warning, cleared, offerUndo);
    }

    private static bool Expected(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        SecurityException or InvalidOperationException or ArgumentException or NotSupportedException or FormatException or
        ExternalException or Win32Exception or JsonException;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || busy || !Live) return;
        if (e.Key == Key.ImeProcessed)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox &&
                e.ImeProcessedKey is Key.C or Key.V or Key.X)
                e.Handled = HandleTransferKey(e.ImeProcessedKey, e.OriginalSource as DependencyObject, e.IsRepeat);
            return;
        }
        if (compact && e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control &&
            Keyboard.FocusedElement is not TextBox && (ManagerWindow == null || showingConfiguration))
        {
            e.Handled = true;
            if (!e.IsRepeat && !profileActionPending) FindProgram();
            return;
        }
        if (compact && (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None ||
                        e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control) &&
            !dockFolded && !DockInputBlocked && !profileActionPending && ManagerWindow == null &&
            menu?.IsOpen != true && ProgramFinder?.IsOpen != true && Position() is { } location)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                if (e.Key == Key.F1) ShowDockGuide(location);
                else ShowLauncherConfiguration();
            }
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox &&
            HandleTransferKey(e.Key, e.OriginalSource as DependencyObject, e.IsRepeat))
        { e.Handled = true; return; }
        if (compact && !profileActionPending && (!formFrame.IsVisible || showingConfiguration) &&
            Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.PageUp or Key.PageDown &&
            Keyboard.FocusedElement is not TextBox)
        { if (!e.IsRepeat) StepLauncherProfile(e.Key == Key.PageUp ? -1 : 1); e.Handled = true; return; }
        if(compact && editingLayout && e.Key==Key.Escape && ManagerWindow==null && menu?.IsOpen!=true)
        {
            if(moveSource!=null) { moveSource=null;RenderDock();CharacterButton?.Focus();Say("이동 선택을 해제했습니다."); }
            else SetLayoutEditing(false);
            e.Handled=true;return;
        }
        if (e.Key == Key.Escape && compact && ManagerWindow != null && !formFrame.IsVisible)
        {
            // A focused group name consumes the first Escape to cancel its draft.
            if (sheetGroup != null && e.OriginalSource is TextBox) return;
            ManagerWindow.Close(); e.Handled = true; return;
        }
        if (e.Key == Key.Escape && formFrame.IsVisible)
        {
            var destination = formGroup;
            CloseForm();
            FocusGroup(destination);
            e.Handled = true;
        }
        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && Position() is { } at &&
            Keyboard.FocusedElement is not TextBox && !profileActionPending && (!formFrame.IsVisible || showingConfiguration))
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if(compact) OpenFirstEmpty(at); else ShowInput(at,null);
        }
    }

    private static T Identify<T>(T control, string id, string name) where T : DependencyObject
    {
        AutomationProperties.SetAutomationId(control, id);
        AutomationProperties.SetName(control, name);
        return control;
    }
}
