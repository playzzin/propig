using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ProPig.Habits;

internal sealed partial class LocalPcWidgetView
{
    private readonly Dictionary<string, Button> miraControls = [];
    private string? pendingProfile;

    private void ClearMiraFeedback()
    {
        miraFeedbackTimer?.Stop();
        keyFeedback = null;
        result.Text = "";
    }

    private void WireMiraSkin()
    {
        var view = skin!;
        view.Follow.Click += async (_, _) => await Run("mira-follow");
        view.Sync.Click += async (_, _) => await Run(deck?.Settings?.SyncDevice == true ? "mira-sync-off" : "mira-sync-on");
        view.Reload.Click += (_, _) => Refresh();
        view.DevicePanel.Click += async (_, _) => await Run("mira-controls");
        view.Recover.Click += async (_, _) => { if (!IsRunning && recover != null) await recover(); };
        view.Dismiss.Click += (_, _) => owner?.RequestClose();
        view.Gear.Click += (_, _) =>
        {
            if (owner != null && ProPigWindow.WidgetSettingsCommand.CanExecute(null, owner))
                ProPigWindow.WidgetSettingsCommand.Execute(null, owner);
            else OpenSettings();
        };
        view.Profiles.PreviewMouseWheel += (_, e) => Wheel(e, true);
        view.ProfileArrows.PreviewMouseWheel += (_, e) => Wheel(e, true);
        view.Monitors.PreviewMouseWheel += (_, e) => Wheel(e, false);
        view.MonitorArrows.PreviewMouseWheel += (_, e) => Wheel(e, false);
        view.MonitorTitle.PreviewMouseWheel += (_, e) => Wheel(e, false);
        if (surface == DesktopSurface.MiraBoxN4) WireN4TouchStrip(view.TouchStrip);
    }

    private void WireN4TouchStrip(Grid strip)
    {
        (Point Start, string Token)? drag = null;
        strip.MouseLeftButtonDown += (_, e) =>
        {
            if (IsRunning || canRun?.Invoke() != true || deck?.Swipe?.Revision is not { } token) return;
            if (!strip.CaptureMouse()) return;
            strip.Focus();
            drag = (e.GetPosition(this), token);
            e.Handled = true;
        };
        strip.LostMouseCapture += (_, _) => drag = null;
        strip.MouseMove += (_, e) =>
        {
            if (drag is not { } start) return;
            var delta = e.GetPosition(this) - start.Start;
            if (e.LeftButton != MouseButtonState.Pressed || Math.Abs(delta.Y) >= 12 && Math.Abs(delta.Y) > Math.Abs(delta.X))
                strip.ReleaseMouseCapture();
        };
        strip.MouseLeftButtonUp += async (_, e) =>
        {
            if (drag is not { } start) return;
            var delta = e.GetPosition(this) - start.Start;
            strip.ReleaseMouseCapture();
            e.Handled = true;
            if (start.Token == deck?.Swipe?.Revision && Math.Abs(delta.X) >= 32 && Math.Abs(delta.X) >= 1.5 * Math.Abs(delta.Y))
                await Run($"mira-swipe/{start.Token}/{(delta.X < 0 ? "next" : "previous")}");
        };
        strip.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape && strip.IsMouseCaptured) { strip.ReleaseMouseCapture(); e.Handled = true; return; }
            if (e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None ||
                drag != null || deck?.Swipe?.Revision is not { } token) return;
            e.Handled = true;
            if (!e.IsRepeat) await Run($"mira-swipe/{token}/{(e.Key == Key.Right ? "next" : "previous")}");
        };
    }

    private void UpdateMiraHeader()
    {
        if (skin == null || deck == null) return;
        var config = deck.Settings;
        var permitted = canRun?.Invoke() == true && !IsRunning && config != null;
        if (surface == DesktopSurface.MiraBoxN4)
        {
            var available = permitted && deck.Swipe?.Revision != null;
            skin.TouchStrip.Focusable = available;
            skin.TouchStrip.Cursor = available ? Cursors.SizeWE : null;
            skin.SwipeLabel.Text = deck.Swipe?.Mode switch
            {
                "scene" => "↔ 장면 전환", "page" => "↔ 페이지 전환",
                "disabled" => "슬라이딩 꺼짐", "control-bar" => "컨트롤 바 모드", _ => "터치바"
            };
            var help = available ? "왼쪽으로 밀면 다음, 오른쪽으로 밀면 이전으로 이동합니다. " +
                (config!.SyncDevice ? "Stream Dock과 함께 전환합니다." : "위젯에서만 전환합니다.")
                : "Stream Dock에서 다이얼 모드와 슬라이딩 설정을 확인하세요.";
            skin.SwipeLabel.ToolTip = help;
            AutomationProperties.SetHelpText(skin.TouchStrip, help);
        }
        skin.Follow.IsEnabled = permitted;
        skin.Sync.IsEnabled = permitted;
        skin.Reload.IsEnabled = !IsRunning;
        MiraBoxSkin.MarkSelected(skin.Follow, deck.Following && deck.DeviceActive != null);
        MiraBoxSkin.MarkSelected(skin.Sync, config?.SyncDevice == true);
        AutomationProperties.SetName(skin.Follow, "기기 활성 페이지로 돌아가기");
        var devicePage = Location(deck.DeviceActive);
        skin.Follow.ToolTip = $"기기 활성 · {devicePage}\n{(deck.Following ? "현재 장면과 페이지를 표시 중입니다." : "현재 장면과 페이지로 돌아갑니다.")}";
        AutomationProperties.SetHelpText(skin.Follow, "기기 활성 · " + devicePage);
        var syncLabel = config?.SyncDevice == true ? "기기 동기화 끄기" : "기기 동기화 켜기";
        AutomationProperties.SetName(skin.Sync, syncLabel);
        skin.Sync.ToolTip = syncLabel + " · 장면과 페이지를 미라박스와 함께 전환합니다.";
        var status = deck.Status?.GitHub ?? deck.Status?.Codex;
        skin.StatusText.Text = status ?? (placement?.IsVisible("connection") == false ? "" : measured.Text.Split(" · ")[0]);
        skin.StatusText.ToolTip = status ?? measured.Text;
        skin.StatusText.Foreground = deck.Status?.GitHub != null ? MiraBoxSkin.Cyan : status switch
        {
            "Codex 상태 연결됨" => MiraBoxSkin.DeviceGreen,
            "Codex 연결 끊김" => MiraBoxSkin.Paint(255, 166, 171),
            _ => MiraBoxSkin.Muted
        };
        var active = deck.Slots.Count(key => key.Mode != "hardware");
        var footer = new List<string>(3);
        if (active > 0) footer.Add($"{active}개 실행 가능");
        if (deck.Slots.Length > active) footer.Add($"{deck.Slots.Length - active}개는 Stream Dock에서 실행");
        var capacity = skin.Keys.Rows * skin.Keys.Columns + (deck.Model == "n4" ? PcMiraBoxModel.N4Knobs : 0);
        if (deck.Slots.Length < capacity) footer.Add($"빈 슬롯 {capacity - deck.Slots.Length}개");
        var normal = deck.Status?.GitHubFooter ?? (deck.UnavailableReason == "unsupported-device" ? PcMiraBoxDevice.Reader.UnsupportedDevice :
            !deck.HasPage ? $"Stream Dock에서 {skin.DeckTitle.Text} 프로필을 확인해 주세요." :
            config?.SyncDevice == true && deck.SyncRevision == null ? $"기기 동기화를 사용하려면 Stream Dock에서 {skin.DeckTitle.Text} 기기를 선택해 주세요." :
            deck.Slots.Length == 0 ? "이 페이지에 설정된 버튼이 없습니다." : string.Join(" · ", footer));
        if (config is { MonitorId: not null, EffectiveMonitorId: null }) normal = PcMiraBoxMonitor.Disconnected;
        if (canRun?.Invoke() != true) normal = "Windows 동작을 사용하려면 기존 계정으로 연결해 주세요.";
        var disconnected = deck.Online == false && placement?.IsVisible("connection") != false;
        if (disconnected) normal = "기기 연결 끊김 · USB 연결을 확인하세요.";
        skin.DevicePanel.Visibility = disconnected && canRun?.Invoke() == true ? Visibility.Visible : Visibility.Collapsed;
        skin.DevicePanel.IsEnabled = !IsRunning;
        skin.Footer.Text = (IsRunning || miraFeedbackTimer?.IsEnabled == true) && result.Text.Length > 0 ? result.Text : normal;
        skin.Footer.ToolTip = skin.Footer.Text;
    }

    private string Location(PcLocalMiraLocation? location)
    {
        var profile = deck?.Profiles.FirstOrDefault(p => p.Id == location?.ProfileId);
        var page = profile?.Pages.FirstOrDefault(p => p.Id == location?.PageId);
        return page == null ? "페이지 확인 불가" : $"{profile!.Title ?? "프로필"} · {page.Number}페이지";
    }

    private static int MaxOffset(int count) => Math.Max(0, count - MiraTabsPerPage);
    private static int RevealOffset(int offset, int index, int count)
    {
        if (index >= 0) offset = Math.Clamp(offset, index - MiraTabsPerPage + 1, index);
        return Math.Clamp(offset, 0, MaxOffset(count));
    }

    private void Wheel(MouseWheelEventArgs e, bool profiles)
    {
        if (deck == null || e.Delta == 0) return;
        e.Handled = true;
        Slide(profiles, -Math.Sign(e.Delta));
    }

    private void Slide(bool profiles, int step)
    {
        if (deck == null) return;
        ref int offset = ref (profiles ? ref profileOffset : ref monitorOffset);
        var next = Math.Clamp(offset + step, 0, MaxOffset(profiles ? deck.Profiles.Length : deck.Settings?.Monitors.Length ?? 0));
        if (next == offset) return;
        offset = next;
        RenderMira();
    }

    private void RenderMira(string? focus = null)
    {
        if (deck == null || skin == null) return;
        if (focus == null && Keyboard.FocusedElement is Button previous && IsAncestorOf(previous))
            focus = AutomationProperties.GetAutomationId(previous);
        commands.Clear();
        miraControls.Clear();
        miraKeyButtons.Clear();
        miraAnimations.Clear();
        foreach (var row in new Panel[] { skin.Profiles, skin.ProfileArrows, skin.Pages, skin.Keys, skin.Knobs, skin.Monitors, skin.MonitorArrows })
            row.Children.Clear();
        var canSelect = deck.Settings is { } config && (!config.SyncDevice || deck.SyncRevision != null);
        RenderProfiles(canSelect);
        RenderPages(canSelect);
        RenderKeys();
        RenderMonitors();
        skin.ScaleContent(WidgetPresentation.ValidScale(placement?.ScalePercent ?? 100));
        UpdateCommands();
        UpdateMiraAnimation();
        if (focus != null && miraControls.TryGetValue(focus, out var button) && button.IsEnabled) button.Focus();
    }

    private void AddArrows(Panel container, bool profiles, int count, int offset)
    {
        if (count <= MiraTabsPerPage) return;
        foreach (var step in new[] { -1, 1 })
        {
            var id = $"mira-{(profiles ? "scenes" : "monitor")}-{(step < 0 ? "previous" : "next")}";
            var name = (step < 0 ? "이전" : "다음") + (profiles ? " 프로필 목록" : " 모니터 목록");
            var button = skin!.Chip(step < 0 ? "‹" : "›", name, () => { Slide(profiles, step); return Task.CompletedTask; }, 21, id);
            button.IsEnabled = offset + step >= 0 && offset + step <= MaxOffset(count);
            button.Opacity = button.IsEnabled ? 1 : .48;
            button.Margin = new Thickness(0, 0, 2, 0);
            container.Children.Add(button);
            miraControls[id] = button;
        }
    }

    private void FocusInStrip(Button button, int index, string[] ids, bool profiles)
    {
        button.PreviewKeyDown += (_, e) =>
        {
            var target = e.Key switch
            {
                Key.Left or Key.Up => index - 1, Key.Right or Key.Down => index + 1,
                Key.Home => 0, Key.End => ids.Length - 1,
                Key.PageUp => index - MiraTabsPerPage, Key.PageDown => index + MiraTabsPerPage, _ => -1_000
            };
            if (target == -1_000) return;
            e.Handled = true;
            target = Math.Clamp(target, 0, ids.Length - 1);
            if (miraControls.TryGetValue(ids[target], out var visible)) visible.Focus();
            else
            {
                ref var offset = ref (profiles ? ref profileOffset : ref monitorOffset);
                offset = RevealOffset(offset, target, ids.Length);
                RenderMira(ids[target]);
            }
        };
    }

    private void RenderProfiles(bool canSelect)
    {
        var current = deck!;
        var profiles = current.Profiles;
        var ids = profiles.Select(p => p.Id).ToArray();
        profileOffset = Math.Min(profileOffset, MaxOffset(profiles.Length));
        for (int i = profileOffset; i < Math.Min(profiles.Length, profileOffset + MiraTabsPerPage); i++)
        {
            var profile = profiles[i];
            var selected = profile.Id == current.Selected?.ProfileId;
            var device = profile.Id == current.DeviceActive?.ProfileId;
            var title = profile.Title ?? $"프로필 {i + 1}";
            var name = title + (selected ? " · 선택됨" : "") + (device ? " · 기기 활성" : "");
            var button = skin!.Chip(title, name, () => current.Settings?.SyncDevice == true && device ? Run("mira-follow") :
                ChoosePage(profile.Id, selected ? current.Selected!.PageId : profile.PreferredPageId), id: profile.Id);
            button.Margin = new Thickness(0, 0, 3, 0);
            button.IsEnabled = canSelect;
            if (canSelect) commands.Add(button);
            MiraBoxSkin.MarkSelected(button, selected);
            var face = new Grid { ClipToBounds = true };
            face.Children.Add(MiraBoxSkin.Caption(title, 14));
            if (selected) face.Children.Add(new Rectangle { Fill = MiraBoxSkin.Cyan, Width = 30, Height = 2,
                RadiusX = 1, RadiusY = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) });
            if (device) face.Children.Add(new Ellipse { Fill = MiraBoxSkin.DeviceGreen, Width = 6, Height = 6,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 5, 0) });
            if (pendingProfile == profile.Id) button.BorderBrush = MiraBoxSkin.Paint(255, 212, 130);
            button.Content = face;
            skin.Profiles.Children.Add(button);
            miraControls[profile.Id] = button;
            FocusInStrip(button, i, ids, true);
        }
        AddArrows(skin!.ProfileArrows, true, profiles.Length, profileOffset);
    }

    private void RenderPages(bool canSelect)
    {
        var profile = deck!.Profiles.FirstOrDefault(p => p.Id == deck.Selected?.ProfileId);
        var page = profile == null ? -1 : Array.FindIndex(profile.Pages, p => p.Id == deck.Selected?.PageId);
        if (profile == null || page < 0) return;
        var pager = skin!.Pages;
        var plate = new Border { Background = MiraBoxSkin.Paint(42, 62, 84, 200), BorderBrush = MiraBoxSkin.Paint(112, 146, 179, 121),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
        Grid.SetColumnSpan(plate, 3);
        pager.Children.Add(plate);
        var caption = MiraBoxSkin.Caption($"{page + 1} / {profile.Pages.Length}", 12);
        caption.ToolTip = $"위젯 표시 · {profile.Title} · {page + 1} / {profile.Pages.Length} 페이지\n기기 활성 · {Location(deck.DeviceActive)}";
        AutomationProperties.SetName(caption, (string)caption.ToolTip);
        Grid.SetColumn(caption, 1);
        pager.Children.Add(caption);
        foreach (var step in new[] { -1, 1 })
        {
            var index = page + step;
            var button = skin.Chip(step < 0 ? "‹" : "›", step < 0 ? "이전 페이지" : "다음 페이지",
                () => ChoosePage(profile.Id, profile.Pages[index].Id));
            Grid.SetColumn(button, step < 0 ? 0 : 2);
            button.BorderThickness = new Thickness(0);
            button.Background = Brushes.Transparent;
            button.IsEnabled = canSelect && index >= 0 && index < profile.Pages.Length;
            button.Opacity = button.IsEnabled ? 1 : .42;
            if (button.IsEnabled) commands.Add(button);
            pager.Children.Add(button);
        }
    }

    private void RenderMonitors()
    {
        var config = deck!.Settings;
        var monitors = config?.Monitors ?? [];
        var ids = monitors.Select(screen => screen.Id).ToArray();
        var selected = Array.IndexOf(ids, config?.EffectiveMonitorId);
        if (effectiveMonitor != config?.EffectiveMonitorId)
        {
            effectiveMonitor = config?.EffectiveMonitorId;
            monitorOffset = RevealOffset(monitorOffset, selected, monitors.Length);
        }
        monitorOffset = Math.Min(monitorOffset, MaxOffset(monitors.Length));
        skin!.MonitorTitle.ToolTip = selected < 0
            ? config?.MonitorId == null ? "연결된 화면을 확인할 수 없습니다." : PcMiraBoxMonitor.Disconnected
            : $"실행 화면 · {monitors[selected].Label} ({(config?.MonitorId == null ? "자동" : "선택됨")})";
        for (int i = monitorOffset; i < Math.Min(monitors.Length, monitorOffset + MiraTabsPerPage); i++)
        {
            var display = monitors[i];
            var name = display.Label + (i == selected ? config?.MonitorId == null ? " · 자동 실행 화면" : " · 선택됨" : "");
            var button = skin.Chip(display.Label, name, () => Run("mira-monitor/" + display.Id), id: display.Id);
            button.Margin = new Thickness(0, 0, 3, 0);
            MiraBoxSkin.MarkSelected(button, i == selected);
            commands.Add(button);
            miraControls[display.Id] = button;
            skin.Monitors.Children.Add(button);
            FocusInStrip(button, i, ids, false);
        }
        AddArrows(skin.MonitorArrows, false, monitors.Length, monitorOffset);
    }

    private void RenderKeys()
    {
        var current = deck!;
        var keys = current.Slots.ToDictionary(slot => slot.Index);
        for (int index = 0; index < skin!.Keys.Columns * skin.Keys.Rows; index++)
        {
            if (!keys.TryGetValue(index, out var key))
            {
                var dot = MiraBoxSkin.Caption("·", 28);
                dot.Foreground = MiraBoxSkin.Paint(116, 165, 201, 88);
                var empty = new Border { Margin = new Thickness(2.5), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                    BorderBrush = MiraBoxSkin.Paint(112, 148, 182, 98), Background = (Brush)skin!.Resources["TileSurface"], Child = dot,
                    IsHitTestVisible = false };
                skin.Keys.Children.Add(empty);
                continue;
            }
            var title = key.Title ?? key.Kind;
            var name = $"{index + 1} · {title}";
            var state = PcMiraBoxSpecial.StateLabel(key.State);
            var hint = key.UnavailableReason switch
            {
                "local-target-unavailable" => PcMiraBoxDevice.Reader.LocalTargetUnavailable,
                PcMiraBoxSpecial.Missing or PcMiraBoxSpecial.Invalid or PcMiraBoxSpecial.Unresponsive => PcMiraBoxSpecial.Explain(key.UnavailableReason),
                _ when key.Mode == "hardware" => "이 키는 Stream Dock 기기에서 사용할 수 있습니다.",
                _ when current.Online != true => $"{skin.DeckTitle.Text} 연결을 확인해 주세요.",
                _ when current.LayoutId == null => PcMiraBoxDevice.Reader.FollowToRun,
                _ when key.Kind == "GitHub" && title.StartsWith("PR", StringComparison.Ordinal) => current.Status?.GitHub,
                _ => null
            };
            var runnable = current.Online == true && current.LayoutId.HasValue && key.Mode != "hardware";
            var button = new Button { Style = (Style)skin!.Resources["Tile"], IsEnabled = runnable, Content = KeyFace(key, title, state),
                ToolTip = string.Join(" · ", new[] { name, key.Group, state ?? key.Detail, hint }.Where(value => value != null)) };
            AutomationProperties.SetAutomationId(button, $"mira-key-{index}");
            AutomationProperties.SetName(button, state == null ? name : name + " · " + state);
            AutomationProperties.SetHelpText(button, hint ?? state ?? title);
            if (runnable && current.LayoutId is long layout)
            {
                var slot = key.Index;
                button.Click += async (_, _) => await Run($"mira-key/{layout}/{slot}", name, (layout, slot), key.Mode == "confirm");
                miraKeyButtons.Add(slot, button);
            }
            miraControls[AutomationProperties.GetAutomationId(button)] = button;
            skin.Keys.Children.Add(button);
        }
        if (current.Model != "n4") return;
        for (var i = 0; i < PcMiraBoxModel.N4Knobs; i++)
        {
            var slot = PcMiraBoxModel.N4Keys + i;
            var key = keys.GetValueOrDefault(slot);
            var label = $"노브 {i + 1}";
            var title = key?.Title ?? (key == null ? "비어 있음" : key.Kind);
            var help = $"{label} · {title}" + (key == null ? "" : " · 기기에서 조작");
            var picture = ReadKeyPng(key?.Art);
            var dial = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
                BorderBrush = key == null ? MiraBoxSkin.Muted : MiraBoxSkin.Cyan, BorderThickness = new Thickness(1),
                Child = picture == null ? new Border { Width = 2, Height = 6, Margin = new Thickness(0, 2, 0, 0),
                    VerticalAlignment = VerticalAlignment.Top, Background = MiraBoxSkin.Muted } : new Image { Source = picture, Margin = new Thickness(3) } };
            var body = new DockPanel { Margin = new Thickness(4, 1, 4, 1), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dial, Dock.Left);
            body.Children.Add(dial);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) };
            labels.Children.Add(MiraBoxSkin.Caption(label, 11));
            if (key != null && title != key.Kind) labels.Children.Add(MiraBoxSkin.Caption(title, 10));
            body.Children.Add(labels);
            var plate = new Border { Margin = new Thickness(2.5), CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1), BorderBrush = MiraBoxSkin.Paint(112, 148, 182, 98), Background = (Brush)skin.Resources["TileSurface"],
                Child = body, ToolTip = help, ClipToBounds = true };
            AutomationProperties.SetName(plate, help);
            AutomationProperties.SetAutomationId(plate, $"mira-knob-{i}");
            skin.Knobs.Children.Add(plate);
        }
    }

    private Grid KeyFace(PcLocalMiraKey key, string title, string? state)
    {
        var face = new Grid { ClipToBounds = true };
        var codex = key.Kind == "Codex" && key.Accent != null;
        var body = new Grid { Margin = new Thickness(codex ? 4 : 2, 2, 2, 2), MaxHeight = 85 };
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        face.Children.Add(body);
        var size = codex ? 32d : 40d;
        var frames = key.Animation is "google" or "youtube" or "propig" ? ReadMiraFrames(key.Animation) : [];
        BitmapSource? bitmap = frames.Length > 0 ? frames[miraFrame % frames.Length] : ReadKeyPng(key.Art);
        FrameworkElement symbol;
        if (bitmap != null)
        {
            var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, Width = size, Height = size };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            if (frames.Length != 0) miraAnimations.Add((image, frames));
            symbol = image;
        }
        else
        {
            symbol = MiraBoxSkin.Caption(key.Kind == "웹" ? "↗" : "□", 23);
            ((TextBlock)symbol).Foreground = MiraBoxSkin.Cyan;
        }
        if (key.Mode == "hardware" && !codex) symbol.Opacity = .45;
        body.Children.Add(new Viewbox { Child = symbol, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var caption = MiraBoxSkin.Caption(title, 12);
        caption.Style = (Style)skin!.Resources["KeyCaption"];
        caption.FontWeight = FontWeights.SemiBold;
        Grid.SetRow(caption, 2);
        if (key.Mode == "hardware" && !codex) caption.Foreground = MiraBoxSkin.Muted;
        if (key.Kind == "GitHub" && title.Length >= 4 && title[3] is >= '1' and <= '9')
        {
            if (title.StartsWith("실패 ", StringComparison.Ordinal)) caption.Foreground = MiraBoxSkin.Paint(255, 143, 161);
            if (title.StartsWith("리뷰 ", StringComparison.Ordinal)) caption.Foreground = MiraBoxSkin.Paint(255, 217, 138);
        }
        body.Children.Add(caption);
        if (codex)
        {
            var color = key.State switch
            {
                PcMiraBoxSpecial.Running => "#83C5FF", PcMiraBoxSpecial.Completed => "#71F1AE",
                PcMiraBoxSpecial.Failed => "#FFA6AB", PcMiraBoxSpecial.Confirmation => "#FFE17D", _ => key.Accent!
            };
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            face.Children.Add(new Border { Width = 2, Height = 22, CornerRadius = new CornerRadius(1),
                Background = brush, Margin = new Thickness(3, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center });
            if ((state ?? key.Detail) is { } detail)
            {
                var value = MiraBoxSkin.Caption(detail, 10.5);
                value.FontWeight = FontWeights.Bold;
                value.Foreground = brush;
                value.Style = (Style)skin!.Resources["KeyDetail"];
                Grid.SetRow(value, 1);
                body.Children.Add(value);
            }
        }
        return face;
    }

    internal static BitmapSource? ReadKeyPng(string? base64)
    {
        if (base64 == null) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(base64));
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is FormatException or IOException or NotSupportedException) { return null; }
    }

    private BitmapSource[] ReadMiraFrames(string name)
    {
        if (miraFrames.TryGetValue(name, out var frames)) return frames;
        var uri = new Uri($"pack://application:,,,/ProPig.Habits;component/Assets/MiraBox/{name}-frames.png");
        using var stream = Application.GetResourceStream(uri)!.Stream;
        var sheet = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        sheet.Freeze();
        var edge = sheet.PixelWidth / 8;
        frames = new BitmapSource[48];
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = new CroppedBitmap(sheet, new Int32Rect(i % 8 * edge, i / 8 * edge, edge, edge));
            frame.Freeze();
            frames[i] = frame;
        }
        return miraFrames[name] = frames;
    }

    private void UpdateMiraAnimation()
    {
        if (miraAnimations.Count > 0 && Expanded && SystemParameters.ClientAreaAnimation) miraAnimationTimer?.Start();
        else
        {
            miraAnimationTimer?.Stop();
            miraFrame = 0;
            foreach (var (image, frames) in miraAnimations) image.Source = frames[0];
        }
    }
}
