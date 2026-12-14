using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private DispatcherOperation? refreshWidgetTab;

    private GeuttunDeckWidgetSettings MakeXLWidgetSettings(ProPigWindow owner, string? uid, Func<bool> current, Func<string?> screen)
    {
        bool Ready() => current() && firebase.Uid == uid && SessionRestored && !exiting && !suspendingWidgets && !editingLayout;
        bool IfReady(Func<bool> change) => Ready() && change();
        var weather = new NativeWeatherForecast(firebase.DataDirectory);
        return new(
            () => ReadWidgetSettingsCards(uid, Ready()),
            (entry, chip, remember, global) =>
            {
                var target = new WidgetSettingsTarget(entry);
                var panel = new WidgetSettingsPanel(entry, WidgetSettingsActionsFor(target, remember), embedded: true, chip: chip)
                {
                    GlobalTheme = () => ThemeResources.CurrentTheme,
                    SetTheme = theme =>
                    {
                        if (Ready()) EditWidgetPlacement(target, "위젯 테마를 바꿨어요",
                            () => ChangeWidgetPlacement(target, placement => placement.ControlTheme = theme), remember);
                    },
                    SetClock = options =>
                    {
                        if (Ready()) EditWidgetPlacement(target, "시계 표시를 바꿨어요",
                            () => ChangeWidgetPlacement(target, placement => placement.ClockOptions = options.ForStorage()), remember);
                    }
                };
                panel.MoveToExecutionScreen = () =>
                {
                    if (!Ready()) return;
                    EditWidgetPlacement(target, "실행 화면으로 옮겼어요", () =>
                    {
                        if (WidgetWindow(entry) is not ProPigWindow window)
                            throw new InvalidOperationException("위젯을 먼저 표시해 주세요.");
                        var oldBounds = window.WidgetBounds;
                        var result = PlaceDeckWidget(window, screen(), ProPigWindow.GetMonitor(owner), useHostWhenAutomatic: true);
                        if (!result.StartsWith('✓'))
                        {
                            if (window.WidgetBounds == oldBounds) throw new InvalidOperationException(result.TrimStart('!', ' '));
                            DeckView(owner)?.ShowProfileStatus(result);
                        }
                        RememberBounds(window);
                    }, remember);
                };
                panel.SetGlobalAppearanceAction(global);
                AddXLWidgetDetails(owner, panel, entry, weather, uid, Ready, remember);
                return panel;
            },
            (chip, remember, back) => BuildXLGlobalAppearance(chip, Ready, remember, back),
            (entry, remember) =>
            {
                if (Ready()) SetWidgetCardVisibility(entry, WidgetCardState.Open, remember);
            },
            remember => Ready() ? SaveXLLayout(uid, remember, IfReady) : null,
            (name, remember) => { if (Ready()) ApplyXLLayout(uid, name, remember, IfReady); },
            (from, to, remember) => Ready() && RenameXLLayout(uid, from, to, remember, IfReady));
    }

    private FrameworkElement BuildXLGlobalAppearance(Style chip, Func<bool> current, Action<WidgetOptionEdit> remember, Action back)
    {
        WidgetGlobalAppearance Read() => new(SelectedControlTheme, SelectedControlAccent, choices.FontName);
        bool Save(WidgetGlobalAppearance value)
        {
            if (!current()) return false;
            SaveAppearance(settings =>
            {
                settings.Theme = value.Theme;
                settings.AccentId = value.Accent;
                settings.FontName = value.Font;
            }, propagateError: true);
            return true;
        }

        return new WidgetGlobalAppearancePanel(chip, Read, () => ThemeResources.CurrentTheme, selected =>
        {
            var before = Read();
            if (before == selected) return;
            try
            {
                if (!Save(selected)) return;
                var after = Read();
                if (before != after) remember(new("전체 테마·글꼴을 바꿨어요",
                    () => Read() == after && Save(before), () => Read() == before && Save(after)));
            }
            catch (Exception error) when (IsLayoutStorageError(error))
            {
                if (WidgetWindow(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL)) is ProPigWindow owner)
                    DeckView(owner)?.ShowProfileStatus("! 전체 테마·글꼴을 저장하지 못했어요.");
                ScheduleWidgetTabRefresh();
            }
        }, back);
    }

    private WidgetSettingsCards ReadWidgetSettingsCards(string? uid, bool ready)
    {
        if (!ready) return new([], [], []);
        var cards = catalog.Listed.Where(entry => entry.CanOpen(uid)).Select(entry =>
        {
            var window = WidgetWindow(entry) as ProPigWindow;
            var placement = savedLayout.FindPlacement(entry.Id) ?? new();
            return new WidgetSettingsCard(entry, WidgetCardStatus(entry), placement, WidgetSettingsSize(entry, placement, window),
                window is { IsVisible: true, WindowState: not WindowState.Minimized } ? ProPigWindow.WidgetScreenBounds(window) : Rect.Empty);
        }).ToArray();
        string[] presets;
        try { presets = layoutStore.ReadPresets(uid).Where(catalog.Supports).Select(preset => preset.Name).ToArray(); }
        catch (Exception error) when (IsLayoutStorageError(error)) { presets = []; }
        return new(cards, ProPigWindow.WidgetMonitors().ToArray(), presets);
    }

    private void ScheduleWidgetTabRefresh()
    {
        if (exiting || refreshWidgetTab?.Status == DispatcherOperationStatus.Pending) return;
        if (WidgetWindow(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL)) is not ProPigWindow owner ||
            DeckView(owner) is not { InWidgetSettings: true } deck) return;
        refreshWidgetTab = owner.Dispatcher.InvokeAsync(deck.RefreshWidgetTab, DispatcherPriority.Background);
    }

    private void EditWidgetPlacement(WidgetSettingsTarget target, string message, Action edit, Action<WidgetOptionEdit> remember)
    {
        if (!CanConfigure(target) || !FlushPlacement()) return;
        var uid = firebase.Uid;
        var before = SnapshotPlacement(savedLayout.Placement(target.PlacementId));
        edit();
        if (!FlushPlacement()) throw new IOException("위젯 설정을 저장하지 못했어요.");
        var after = SnapshotPlacement(savedLayout.Placement(target.PlacementId));
        if (before == after) return;
        var wasThrough = ReadPlacement(before).Window.ClickThrough;
        if (!wasThrough && ReadPlacement(after).Window.ClickThrough)
            message = "그뚠뎃 위젯 탭에서 언제든 끌 수 있어요";
        remember(new(message, () => Replay(after, before), () => Replay(before, after)));

        bool Replay(string expected, string replacement)
        {
            if (firebase.Uid != uid || !CanConfigure(target) || !FlushPlacement()) return false;
            var previous = ReadPlacement(expected);
            var next = ReadPlacement(replacement);
            var movesWindow = GeometryDiffers(previous, next);
            return ChangeWidgetPlacement(target, placement => ReplayWidgetOptions(placement, previous, next, movesWindow),
                restoreGeometry: movesWindow);
        }
    }

    private static void ReplayWidgetOptions(DesktopWidgetPlacement placement, DesktopWidgetPlacement before,
        DesktopWidgetPlacement after, bool movesWindow)
    {
        const string stale = "같은 위젯 설정이 다른 곳에서 바뀌었어요.";
        T Restore<T>(T current, T expected, T replacement, Func<T, T, bool>? matches = null)
        {
            matches ??= EqualityComparer<T>.Default.Equals;
            if (matches(expected, replacement)) return current;
            if (!matches(current, expected)) throw new InvalidOperationException(stale);
            return replacement;
        }

        if (movesWindow)
        {
            if (GeometryDiffers(placement, before)) throw new InvalidOperationException(stale);
            placement.Left = after.Left;
            placement.Top = after.Top;
            placement.Width = after.Width;
            placement.Height = after.Height;
            placement.MonitorAnchor = after.MonitorAnchor;
            placement.ControlAbsolute = after.ControlAbsolute;
        }
        var expected = before.Window;
        var restored = after.Window;
        placement.Window = placement.Window with
        {
            AlwaysOnTop = Restore(placement.Window.AlwaysOnTop, expected.AlwaysOnTop, restored.AlwaysOnTop),
            HideFromTaskbar = Restore(placement.Window.HideFromTaskbar, expected.HideFromTaskbar, restored.HideFromTaskbar),
            LockPosition = Restore(placement.Window.LockPosition, expected.LockPosition, restored.LockPosition),
            OpacityPercent = Restore(placement.Window.OpacityPercent, expected.OpacityPercent, restored.OpacityPercent),
            Backdrop = Restore(placement.Window.Backdrop, expected.Backdrop, restored.Backdrop),
            ClickThrough = Restore(placement.Window.ClickThrough, expected.ClickThrough, restored.ClickThrough),
            DimOnHover = Restore(placement.Window.DimOnHover, expected.DimOnHover, restored.DimOnHover),
            DimWhenIdle = Restore(placement.Window.DimWhenIdle, expected.DimWhenIdle, restored.DimWhenIdle),
            ClearWhenActive = Restore(placement.Window.ClearWhenActive, expected.ClearWhenActive, restored.ClearWhenActive),
            FlatSurface = Restore(placement.Window.FlatSurface, expected.FlatSurface, restored.FlatSurface),
            Deck = Restore(placement.Window.Deck, expected.Deck, restored.Deck),
            HideHeaderCharacter = Restore(placement.Window.HideHeaderCharacter, expected.HideHeaderCharacter, restored.HideHeaderCharacter)
        };
        static bool SameParts(HashSet<string>? left, HashSet<string>? right) =>
            left == null ? right == null : right != null && left.SetEquals(right);
        placement.ScalePercent = Restore(placement.ScalePercent, before.ScalePercent, after.ScalePercent);
        placement.HiddenParts = Restore(placement.HiddenParts, before.HiddenParts, after.HiddenParts, SameParts);
        placement.CustomSystemHiddenParts = Restore(placement.CustomSystemHiddenParts, before.CustomSystemHiddenParts, after.CustomSystemHiddenParts, SameParts);
        placement.UsesCustomSystemView = Restore(placement.UsesCustomSystemView, before.UsesCustomSystemView, after.UsesCustomSystemView);
        placement.ControlTheme = Restore(placement.ControlTheme, before.ControlTheme, after.ControlTheme);
        placement.ClockOptions = Restore(placement.ClockOptions, before.ClockOptions, after.ClockOptions);
        placement.SystemHardwareAlwaysExpanded = Restore(placement.SystemHardwareAlwaysExpanded, before.SystemHardwareAlwaysExpanded, after.SystemHardwareAlwaysExpanded);
    }

    private static string SnapshotPlacement(DesktopWidgetPlacement placement) => JsonSerializer.Serialize(placement);
    private static DesktopWidgetPlacement ReadPlacement(string snapshot) => JsonSerializer.Deserialize<DesktopWidgetPlacement>(snapshot)!;

    private static bool GeometryDiffers(DesktopWidgetPlacement a, DesktopWidgetPlacement b) =>
        a.Left != b.Left || a.Top != b.Top || a.Width != b.Width || a.Height != b.Height ||
        a.MonitorAnchor != b.MonitorAnchor || a.ControlAbsolute != b.ControlAbsolute;

    private bool ChangeWidgetPlacement(WidgetSettingsTarget target, Action<DesktopWidgetPlacement> change, bool restoreGeometry = false)
    {
        if (!CanConfigure(target)) return false;
        var uid = firebase.Uid;
        savedLayout = layoutStore.ReadOrUpdate(layout =>
        {
            if (firebase.Uid != uid) throw new InvalidOperationException("계정이 바뀌었어요.");
            change(layout.Placement(target.PlacementId));
        });
        var placement = savedLayout.Placement(target.PlacementId);
        if (WidgetWindow(target) is { } window)
        {
            if (restoreGeometry)
            {
                var (_, work, bounds) = ResolveWidgetPosition(window, target.Entry, placement);
                window.RestoreWidgetGeometry(bounds, placement.MonitorAnchor, work, false);
                if (trackedPlacements.TryGetValue(window, out var track)) track.Observed = WidgetGeometry.Read(window);
            }
            window.ApplyPresentation(placement);
            ApplyWindowControlTheme(window, placement);
        }
        if (target.Entry == WidgetEntry.HabitTracker && widget != null) PaintGuestHabitTracker();
        RefreshSettings(target);
        NotifyDeviceLayoutChanged();
        return true;
    }

    private WidgetCardState WidgetCardStatus(WidgetEntry entry) =>
        WidgetWindow(entry) is not ProPigWindow window ? WidgetCardState.Closed :
        groupHiddenWidgets.Contains(window) || !window.IsVisible ? WidgetCardState.Hidden : WidgetCardState.Open;

    private void ToggleWidgetFromXL(WidgetEntry entry, Action<WidgetOptionEdit> remember) =>
        SetWidgetCardVisibility(entry, WidgetCardStatus(entry) == WidgetCardState.Open ? WidgetCardState.Hidden : WidgetCardState.Open, remember);

    private void SetWidgetCardVisibility(WidgetEntry entry, WidgetCardState requested, Action<WidgetOptionEdit> remember)
    {
        var uid = firebase.Uid;
        var before = WidgetCardStatus(entry);
        if (before == requested || !Set(requested)) return;
        remember(new(requested == WidgetCardState.Open ? "위젯을 표시했어요" : "위젯을 숨겼어요",
            () => WidgetCardStatus(entry) == requested && Set(before),
            () => WidgetCardStatus(entry) == before && Set(requested)));

        bool Set(WidgetCardState wanted)
        {
            if (uid != firebase.Uid || !SessionRestored || exiting || editingLayout) return false;
            switch (wanted)
            {
                case WidgetCardState.Closed:
                    CloseManagedWidget(entry);
                    changedActive[(entry, uid)] = false;
                    break;
                case WidgetCardState.Open:
                    if (WidgetWindow(entry) is not ProPigWindow)
                    {
                        OpenManagedWidget(entry, restore: true);
                        if (WidgetWindow(entry) is not ProPigWindow) return false;
                        changedActive[(entry, uid)] = true;
                    }
                    else if (WidgetWindow(entry) is ProPigWindow existing)
                    {
                        groupHiddenWidgets.Remove(existing);
                        var activate = existing.ShowActivated;
                        existing.ShowActivated = false;
                        try { existing.Show(); }
                        finally { existing.ShowActivated = activate; }
                    }
                    break;
                case WidgetCardState.Hidden:
                    if (WidgetWindow(entry) is not ProPigWindow window) return false;
                    groupHiddenWidgets.Add(window);
                    window.Hide();
                    break;
            }
            FlushPlacement();
            RefreshWidgetVisibility();
            ScheduleWidgetTabRefresh();
            return WidgetCardStatus(entry) == wanted;
        }
    }

    private string? SaveXLLayout(string? uid, Action<WidgetOptionEdit> remember, Func<Func<bool>, bool> ready)
    {
        var existing = layoutStore.ReadPresets(uid);
        var number = 1;
        while (existing.Any(preset => WidgetLayoutPreset.Names.Equals(preset.Name, $"배치 {number}"))) number++;
        var name = $"배치 {number}";
        var preset = CaptureLayoutPreset(name, WidgetPresetDisplay.Order(ProPigWindow.WidgetMonitors(identifyDisplays: true)));
        bool Add() => ready(() =>
        {
            layoutStore.EditPresets(uid, presets =>
            {
                if (presets.Any(item => WidgetLayoutPreset.Names.Equals(item.Name, name)))
                    throw new InvalidOperationException("같은 이름의 배치가 있어요.");
                presets.Add(preset);
            });
            ScheduleWidgetTabRefresh();
            return true;
        });
        if (!Add()) return null;
        remember(new("지금 배치를 저장했어요", () => ready(() =>
        {
            layoutStore.EditPresets(uid, presets =>
            {
                var removed = presets.RemoveAll(item => WidgetLayoutPreset.Names.Equals(item.Name, name) &&
                    JsonSerializer.Serialize(item) == JsonSerializer.Serialize(preset));
                if (removed != 1) throw new InvalidOperationException("저장한 배치가 바뀌었어요.");
            });
            ScheduleWidgetTabRefresh();
            return true;
        }), Add));
        return name;
    }

    private bool RenameXLLayout(string? uid, string from, string to, Action<WidgetOptionEdit> remember, Func<Func<bool>, bool> ready)
    {
        to = to.Trim();
        if (StringComparer.Ordinal.Equals(from, to)) return false;
        if (!WidgetLayoutPreset.ValidName(to) || WidgetLayoutPreset.Names.Equals(to, WidgetLayoutPreset.PreviousName))
            throw new ArgumentException("배치 이름을 확인해 주세요.");
        bool Rename(string previous, string next) => ready(() =>
        {
            layoutStore.EditPresets(uid, presets =>
            {
                var index = presets.FindIndex(item => WidgetLayoutPreset.Names.Equals(item.Name, previous));
                if (index < 0 || presets.Where((item, at) => at != index).Any(item => WidgetLayoutPreset.Names.Equals(item.Name, next)))
                    throw new InvalidOperationException("배치가 바뀌었거나 같은 이름이 있어요.");
                presets[index] = presets[index] with { Name = next };
            });
            ScheduleWidgetTabRefresh();
            return true;
        });
        if (!Rename(from, to)) return false;
        remember(new("배치 이름을 바꿨어요", () => Rename(to, from), () => Rename(from, to)));
        return true;
    }

    private void ApplyXLLayout(string? uid, string name, Action<WidgetOptionEdit> remember, Func<Func<bool>, bool> ready)
    {
        var monitors = WidgetPresetDisplay.Order(ProPigWindow.WidgetMonitors(identifyDisplays: true));
        var before = CaptureLayoutPreset(WidgetLayoutPreset.PreviousName, monitors);
        ApplySavedLayout(uid, name, keepXLEditor: true);
        var after = CaptureLayoutPreset(name, monitors);
        remember(new("저장한 배치를 적용했어요", () => Replay(before), () => Replay(after)));
        ScheduleWidgetTabRefresh();

        bool Replay(WidgetLayoutPreset template) => ready(() =>
        {
            ApplySavedLayout(uid, template.Name, keepXLEditor: true, directPreset: template);
            ScheduleWidgetTabRefresh();
            return true;
        });
    }
}
