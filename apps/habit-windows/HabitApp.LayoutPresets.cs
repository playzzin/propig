using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private sealed class LayoutActionException(string message) : InvalidOperationException(message);

    private FrameworkElement? starterLayout;
    private bool applyingSavedLayout;
    private const string ShowHiddenBeforeApplying = "숨긴 위젯이 있습니다. ‘모두 다시 표시’를 선택한 뒤 배치를 적용해 주세요.";

    private bool CanShowStarterLayout =>
        !catalog.Compact && SessionRestored && savedLayout.OfferStarterLayout && trackedPlacements.Count == 0;

    private FrameworkElement? MakeStarterLayout()
    {
        if (!CanShowStarterLayout) return starterLayout = null;
        var notice = Text("", 12, Muted);
        notice.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        void Choose(bool? monitoring)
        {
            if (!CanShowStarterLayout || editingLayout || exiting) return;
            try
            {
                savedLayout = layoutStore.ReadOrUpdate(layout => layout.OfferStarterLayout = false);
                RefreshLayoutControls();
                if (monitoring is bool sample) ApplyWidgetPreset(sample);
            }
            catch (Exception error) when (IsLayoutStorageError(error))
            {
                notice.Text = "시작 설정을 저장하지 못했습니다. 다시 시도해 주세요.";
                notice.Visibility = Visibility.Visible;
            }
        }
        var actions = new WrapPanel
        {
            Children =
            {
                LayoutButton("코딩 모드 · 메모, 할 일, 시계", () => Choose(false)),
                LayoutButton("모니터링 모드 · 시스템, 시계", () => Choose(true)),
                LayoutButton("건너뛰기", () => Choose(null))
            }
        };
        return starterLayout = new Border
        {
            Padding = new Thickness(10, 4, 10, 4),
            Background = Panel,
            CornerRadius = new CornerRadius(8),
            Child = new StackPanel
            {
                Children =
                {
                    actions, notice
                }
            }
        };
    }

    private static bool IsLayoutStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    private static Button LayoutButton(string label, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = label, Margin = new Thickness(0, 0, 6, 6),
            Style = (Style)Application.Current.FindResource(primary ? "HabitPrimaryButton" : "HabitButton")
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void ShowSavedLayouts() => ShowSavedLayouts(main);

    private void ShowSavedLayouts(Window owner)
    {
        if (!SessionRestored || exiting) return;
        var uid = firebase.Uid;
        var dialog = new ProPigWindow("저장한 배치", 475, 442)
        {
            Owner = owner, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            MinWidth = 340, MinHeight = 270,
            Height = Math.Min(442, ((ProPigWindow)owner).MonitorWorkArea().Height)
        };
        var name = new TextBox
        {
            MaxLength = WidgetLayoutPreset.MaxNameLength, Margin = new Thickness(0, 0, 8, 6), Width = 185,
            Background = Panel, Foreground = Foreground, BorderBrush = FrameLine, Padding = new Thickness(6)
        };
        var nameLabel = new Label { Content = "배치 이름", Target = name, Foreground = Foreground, Padding = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetLabeledBy(name, nameLabel);
        var list = new ListBox
        {
            DisplayMemberPath = nameof(WidgetLayoutPreset.Name), MinHeight = 55, MaxHeight = 130,
            Background = Panel, Foreground = Foreground, BorderBrush = FrameLine
        };
        AutomationProperties.SetName(list, "저장한 배치 목록");
        var notice = Text("", 13, Muted);
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);

        void TryAction(Action action)
        {
            try
            {
                if (exiting || uid != firebase.Uid) throw new LayoutActionException("계정이 바뀌었습니다. 창을 닫고 다시 열어 주세요.");
                if (editingLayout) throw new LayoutActionException("배치 편집을 완료하거나 취소한 후 다시 시도해 주세요.");
                action();
            }
            catch (LayoutActionException error) { notice.Text = error.Message; }
            catch (Exception error) when (IsLayoutStorageError(error))
            {
                notice.Text = "배치 파일을 읽거나 저장하지 못했습니다. 다시 시도해 주세요.";
            }
        }
        void Refresh(IEnumerable<WidgetLayoutPreset> layouts, string? selected = null)
        {
            var presets = layouts.Where(catalog.Supports).OrderBy(preset => preset.Name != WidgetLayoutPreset.PreviousName)
                .ThenBy(preset => preset.Name, StringComparer.CurrentCulture).ToArray();
            list.ItemsSource = presets;
            list.SelectedItem = presets.FirstOrDefault(preset => WidgetLayoutPreset.Names.Equals(preset.Name, selected))
                ?? presets.FirstOrDefault();
        }
        var save = LayoutButton("현재 배치 저장", () => TryAction(() =>
        {
            var title = name.Text.Trim();
            if (!WidgetLayoutPreset.ValidName(title) || WidgetLayoutPreset.Names.Equals(title, WidgetLayoutPreset.PreviousName))
                throw new LayoutActionException("다른 배치 이름을 입력해 주세요.");
            var preset = CaptureLayoutPreset(title, WidgetPresetDisplay.Order(ProPigWindow.WidgetMonitors(identifyDisplays: true)));
            if (preset.Windows.Count == 0) throw new LayoutActionException("먼저 저장할 위젯을 열어 주세요.");
            var updated = layoutStore.EditPresets(uid, presets =>
            {
                if (presets.Any(item => WidgetLayoutPreset.Names.Equals(item.Name, title)))
                    throw new LayoutActionException("이 이름으로 저장한 배치가 있습니다. 다른 이름을 입력해 주세요.");
                presets.Add(preset);
            });
            Refresh(updated, title);
            name.Clear();
            notice.Text = $"‘{title}’ 배치를 저장했습니다.";
        }));
        var apply = LayoutButton("선택한 배치 적용", () => TryAction(() =>
        {
            if (list.SelectedItem is not WidgetLayoutPreset selected) return;
            try { ApplySavedLayout(uid, selected.Name); }
            catch (LayoutActionException)
            {
                Refresh(layoutStore.ReadPresets(uid), selected.Name);
                throw;
            }
            dialog.Close();
        }), primary: true);
        var remove = LayoutButton("선택한 배치 삭제", () => TryAction(() =>
        {
            if (list.SelectedItem is not WidgetLayoutPreset selected) return;
            Refresh(layoutStore.EditPresets(uid, presets =>
                presets.RemoveAll(item => WidgetLayoutPreset.Names.Equals(item.Name, selected.Name))));
            notice.Text = $"‘{selected.Name}’ 배치를 삭제했습니다.";
        }));
        list.SelectionChanged += (_, _) => apply.IsEnabled = remove.IsEnabled = list.SelectedItem != null;
        apply.IsEnabled = remove.IsEnabled = false;
        var description = Text("저장한 위젯 배치로 전환합니다. 잠긴 창과 개별 메모는 유지되며, 전환 전 배치로 돌아갈 수 있습니다.", 13, Muted);
        var editor = new StackPanel { Children = { description, nameLabel, new WrapPanel { Children = { name, save } } } };
        var actions = new StackPanel
        {
            Margin = new Thickness(0, 8, 0, 0),
            Children = { new WrapPanel { Children = { apply, remove } }, notice }
        };
        var scroll = NewScrollViewer();
        scroll.Content = new StackPanel { Margin = new Thickness(16, 6, 16, 12), Children = { editor, list, actions } };
        dialog.Content = scroll;
        TryAction(() => Refresh(layoutStore.ReadPresets(uid)));
        dialog.ShowDialog();
    }

    private WidgetLayoutPreset CaptureLayoutPreset(string name, WidgetMonitor[] ordered)
    {
        var windows = new Dictionary<string, WidgetPresetPlacement>(StringComparer.Ordinal);
        foreach (var entry in catalog.Listed)
        {
            if (WidgetWindow(entry) is not ProPigWindow window || IsLingeringVisit(window)) continue;
            WidgetGeometry? visitHome = null;
            if (SummonHome(window, out visitHome, out var notArranged) && notArranged) continue;
            if ((visitHome ?? WidgetGeometry.Read(window)) is not { } geometry)
                throw new LayoutActionException("열린 위젯의 위치를 읽지 못했습니다. 창을 표시한 후 다시 시도해 주세요.");
            var bounds = geometry.Bounds;
            windows.Add(entry.Id, new(bounds.Left, bounds.Top, bounds.Width, bounds.Height, geometry.Monitor,
                savedLayout.Placement(entry.Id).ScalePercent, WidgetPresetDisplay.Capture(bounds, geometry.Monitor, ordered)));
        }
        return new(name, windows);
    }

    private void ApplySavedLayout(string? uid, string name, bool keepXLEditor = false, WidgetLayoutPreset? directPreset = null)
    {
        if (keepXLEditor) SettleXLSummon(keepOpen: true);
        else RetireXLSummon();
        if (!keepXLEditor && groupHiddenWidgets.Count != 0) throw new LayoutActionException(ShowHiddenBeforeApplying);
        foreach (var window in trackedPlacements.Keys) RememberBounds(window);
        if (!FlushPlacement()) throw new LayoutActionException("현재 배치를 저장하지 못했습니다. 잠시 후 다시 시도해 주세요.");
        var ordered = WidgetPresetDisplay.Order(ProPigWindow.WidgetMonitors(identifyDisplays: true));
        var previous = CaptureLayoutPreset(WidgetLayoutPreset.PreviousName, ordered);
        var keepOpen = new HashSet<string>(StringComparer.Ordinal);
        savedLayout = layoutStore.SwitchPreset(uid, name, previous, (layout, preset) =>
        {
            preset = directPreset ?? preset;
            if (preset == null || !catalog.Supports(preset) || !preset.CanApply(uid, catalog))
                throw new LayoutActionException("이 배치의 위젯 또는 위치 정보를 읽을 수 없습니다. 다른 배치를 선택해 주세요.");
            foreach (var entry in catalog.Listed.Where(entry => entry.CanOpen(uid)))
            {
                var window = WidgetWindow(entry) as ProPigWindow;
                if (keepXLEditor && entry.Id == "geuttun-xl" && window != null)
                {
                    keepOpen.Add(entry.Id);
                    continue;
                }
                var locked = window?.IsLayoutLocked ?? layout.FindPlacement(entry.Id)?.Window?.LockPosition == true;
                var hasPosition = preset.Windows.TryGetValue(entry.Id, out var placement);
                if ((locked && window != null) || hasPosition) keepOpen.Add(entry.Id);
                if (!locked && hasPosition) placement!.ApplyTo(layout.Placement(entry.Id), ordered);
                entry.SetOpen(layout, uid, keepOpen.Contains(entry.Id));
            }
        });

        // The active set and the way back are on disk before any window is changed.
        try
        {
            applyingSavedLayout = true;
            foreach (var entry in catalog.Listed)
            {
                if (WidgetWindow(entry) is not ProPigWindow window) continue;
                if (!keepOpen.Contains(entry.Id))
                {
                    window.Close();
                    continue;
                }
                if (window.IsLayoutLocked || keepXLEditor && entry.Id == "geuttun-xl") continue;
                var placement = savedLayout.Placement(entry.Id);
                if (!window.IsVisible)
                {
                    var activate = window.ShowActivated;
                    window.ShowActivated = false;
                    try { window.Show(); }
                    finally { window.ShowActivated = activate; }
                }
                var (monitor, work, bounds) = ResolveWidgetPosition(window, entry, placement);
                window.RestoreWidgetGeometry(bounds, monitor == null ? null :
                    new(monitor.Device, bounds.Left - work.Left, bounds.Top - work.Top), work, false);
                window.ApplyPresentation(placement);
                // The preset keeps its original anchor. Record the live fallback even if the window is already there.
                if (WidgetGeometry.Read(window) is { } actual && trackedPlacements.TryGetValue(window, out var track))
                {
                    track.Observed = actual;
                    QueueBounds(track, actual);
                }
            }
            applyingSavedLayout = false;
            foreach (var entry in catalog.Listed.Where(entry => keepOpen.Contains(entry.Id) && !IsWidgetOpen(entry)))
                OpenManagedWidget(entry, restore: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception || IsLayoutStorageError(error))
        {
            System.Diagnostics.Trace.TraceWarning("Could not show a saved desktop layout: {0}", error.Message);
            throw new LayoutActionException("일부 창을 표시하지 못했습니다. ‘전환 전 배치’를 적용하거나 앱을 다시 열어 주세요.");
        }
        finally
        {
            applyingSavedLayout = false;
            foreach (var window in trackedPlacements.Keys) RememberBounds(window);
            FlushPlacement();
            NotifyDeviceLayoutChanged();
            manager.Refresh();
        }
    }
}
