using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private UIElement? catalogHeading;
    private GroupCard? groupHeading;
    private bool GroupNamePending => groupHeading is { RenamePending: true, IsVisible: true };
    private string? sheetGroup;
    private bool standaloneForm, sheetPositionQueued;
    private Border? sheetFrame;
    private double sheetScale = 1;

    private void EnsureSheet()
    {
        if (undoClear != null) StopNotice();
        ClearKnobSelection();
        if (!compact || dockFolded || !Live) return;
        if (ManagerWindow is { } existing) { existing.Activate(); return; }
        if (Window.GetWindow(this) is not { } owner) return;
        var surface = new Window
        {
            Owner = owner, Title = "그뚠 런처 · 바로가기", WindowStyle = WindowStyle.None, AllowsTransparency = true,
            Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height,
            Width = 290, MinWidth = 140, ShowInTaskbar = false, ShowActivated = true, Top = owner.Top, Left = owner.Left,
            WindowStartupLocation = WindowStartupLocation.Manual, SnapsToDevicePixels = true,
            Template = (ControlTemplate)FindResource("QuickLauncherSheetFrame")
        };
        Identify(surface, "QuickLauncherManager", "그뚠 런처 옆창");
        ManagerWindow = surface;
        status.Text = ""; status.Visibility = Visibility.Collapsed;
        var frame = sheetFrame = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        var layers = new Grid();
        frame.Child = layers;
        layers.Children.Add(managerRoot);
        var close = Identify(new Button { Content = "×", FontSize = 18, Width = 34, Height = 34, Padding = new Thickness(0),
            Margin = new Thickness(0, 5, 5, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = "닫기 (Esc)" },
            "QuickLauncherSheetClose", "런처 옆창 닫기");
        close.SetResourceReference(StyleProperty, "WidgetManagerButton");
        close.Click += (_, _) => surface.Close();
        layers.Children.Add(close);
        surface.Content = frame;
        if (!skinResourcesReady) { managerRoot.Resources.MergedDictionaries.Add(StyleSheet()); skinResourcesReady = true; }
        surface.Resources.MergedDictionaries.Add(StyleSheet());
        ApplySheetPalette();
        // Native modal file/folder choosers and keyboard menus temporarily take focus; preserve in-progress edits.
        void Changed(object? sender, EventArgs e) => QueueSheetPosition();
        void Resized(object sender, SizeChangedEventArgs e) => QueueSheetPosition();
        void Dpi(object sender, DpiChangedEventArgs e) => QueueSheetPosition();
        owner.LocationChanged += Changed; owner.SizeChanged += Resized; owner.DpiChanged += Dpi;
        surface.SizeChanged += Resized; surface.SourceInitialized += Changed; surface.ContentRendered += Changed;
        surface.Closed += (_, _) =>
        {
            owner.LocationChanged -= Changed; owner.SizeChanged -= Resized; owner.DpiChanged -= Dpi;
            if (!ReferenceEquals(ManagerWindow, surface)) return;
            ManagerWindow = null; sheetFrame = null; standaloneForm = false; sheetGroup = null;
            groupHeading = null;
            layers.Children.Remove(managerRoot);
            surface.Content = null; CloseForm(false);
            groupButtons.Clear(); groups.Children.Clear();
            FocusGroup(null);
        };
        LayoutSheet();
        surface.Show();
        QueueSheetPosition();
    }

    private bool skinResourcesReady;
    private void ApplySheetPalette()
    {
        if (ManagerWindow == null) return;
        PaintSheetResources(managerRoot.Resources);
        PaintSheetResources(ManagerWindow.Resources);
        managerRoot.Background = Brushes.Transparent;
        if (sheetFrame != null) { sheetFrame.Background = Colors.Sheet; sheetFrame.BorderBrush = Colors.SheetEdge; }
        body.Margin = new Thickness(11, 6, 11, 5);
        scroll.Margin = new Thickness(0, 4, 0, 4);
        formFrame.Background = Brushes.Transparent; formFrame.BorderThickness = new Thickness(0);
        formFrame.Padding = new Thickness(0); formFrame.Margin = new Thickness(0);
    }

    private void PaintSheetResources(ResourceDictionary r)
    {
        var p = Colors;
        r["QrSheet"] = r["GeuttunBrushSurface"] = p.Sheet;
        r["QrInk"] = r["HabitText"] = p.SheetInk;
        r["QrDim"] = r["HabitMuted"] = p.SheetDim;
        r["QrEdge"] = r["HabitLine"] = r["HabitControlLine"] = p.SheetEdge;
        r["QrSlot"] = r["GeuttunBrushSurfaceRaised"] = p.Slot;
        r["GeuttunBrushChromeScrollTrack"] = p.Slot;
        r["GeuttunBrushChromeScrollThumb"] = p.SheetDim;
        r["GeuttunBrushChromeScrollThumbHover"] = p.SheetInk;
        r["GeuttunBrushChromeListFocus"] = p.Accent;
        r["QrHover"] = r["GeuttunBrushAccentSoft"] = p.Hover;
        r["QrAccent"] = r["HabitMint"] = r["GeuttunBrushAccentBorder"] = p.Accent;
        r["QrOnAccent"] = p.Accent is SolidColorBrush solid ? GeuttunDeckEditor.OnColor(solid) : Brushes.White;
        if (SystemParameters.HighContrast) r["QrOnAccent"] = SystemColors.HighlightTextBrush;
    }

    private void LayoutSheet()
    {
        if (ManagerWindow is not {} window) return;
        bool showingForm = formFrame.Visibility == Visibility.Visible;
        drop.Visibility = !showingForm && sheetGroup == null ? Visibility.Visible : Visibility.Collapsed;
        // Keep the title beside the close button, outside the pannable region.
        if (!showingForm) sheetHeader.Child = sheetGroup == null ? catalogHeading : groupHeading;
        groups.Visibility = showingForm ? Visibility.Collapsed : Visibility.Visible;
        MeasureSheet(window);
        QueueSheetPosition();
    }

    private void MeasureSheet(Window window)
    {
        bool placing = placementActions.Content != null;
        var width = showingConfiguration || placing ? 354 : formFrame.Visibility == Visibility.Visible ? 311 : 321;
        // Respect text zoom as far as the current work area permits, including
        // on a secondary touch panel. Vertical overflow stays pannable.
        double limit = Math.Min(window.MaxWidth / width, window.MaxHeight / (placing ? 300 : 210));
        // Scale the close button with its panel. A 34-DIP action then measures at
        // least 44 DIPs on a touch layout whenever there is enough work area.
        double desired = touchNavigation ? Math.Max(1.3, sheetScale) : sheetScale;
        double zoom = Math.Min(desired, Math.Max(1, limit));
        if (sheetFrame?.Child is FrameworkElement layers &&
            (layers.LayoutTransform is not ScaleTransform scale || Math.Abs(scale.ScaleX - zoom) > .001))
            layers.LayoutTransform = new ScaleTransform(zoom, zoom);
        window.Width = width * zoom;
    }

    private void QueueSheetPosition()
    {
        if (sheetPositionQueued || ManagerWindow == null) return;
        sheetPositionQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            sheetPositionQueued = false;
            if (ManagerWindow is not { Owner: {} owner, IsVisible: true } surface) return;
            var handle = new WindowInteropHelper(surface).Handle;
            var bounds = ProPigWindow.WidgetScreenBounds(owner);
            if (bounds.IsEmpty || handle == 0) return;
            var workPixels = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle).WorkingArea;
            var work = new Rect(workPixels.X, workPixels.Y, workPixels.Width, workPixels.Height);
            var dpi = VisualTreeHelper.GetDpi(owner);
            var gap = Math.Max(2, Math.Round(5 * dpi.DpiScaleX));
            surface.MaxHeight = Math.Max(48, (work.Height - gap * 2) / dpi.DpiScaleY);
            surface.MaxWidth = Math.Max(140, (work.Width - gap * 2) / dpi.DpiScaleX);
            MeasureSheet(surface);
            var surfaceBounds = ProPigWindow.WidgetScreenBounds(surface);
            if (surfaceBounds.IsEmpty) return;
            FrameworkElement? anchor = (formGroup ?? sheetGroup) is {} id && dockButtons.TryGetValue(id, out var tile)
                ? tile : !showingConfiguration && formFrame.Visibility == Visibility.Visible && standaloneForm ? DockEntryAnchor : CharacterButton;
            var y = bounds.Top;
            if (anchor is { IsLoaded: true }) y = Math.Clamp(anchor.PointToScreen(new Point()).Y, bounds.Top, bounds.Bottom);
            var target = SheetBounds(bounds, surfaceBounds.Size, work, gap, y);
            if (Math.Abs(target.Left - surfaceBounds.Left) >= 1 || Math.Abs(target.Top - surfaceBounds.Top) >= 1)
                MoveLauncherSheet(handle, 0, (int)Math.Round(target.Left), (int)Math.Round(target.Top), 0, 0, 0x215);
        }));
    }

    // All numbers here are physical monitor coordinates, including the work area's negative origin.
    internal static Rect SheetBounds(Rect dock, Size size, Rect work, double gap, double y)
    {
        var right = work.Right - dock.Right;
        var left = dock.Left - work.Left;
        var x = right >= size.Width + gap || right >= left ? dock.Right + gap : dock.Left - size.Width - gap;
        return new Rect(Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - size.Width)),
            Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size.Height)), size.Width, size.Height);
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
    private static extern bool MoveLauncherSheet(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    private void ShowSheetHistory(bool offer)
    {
        sheetHistory.Content = null;
        if (!offer || ManagerWindow == null || sheetGroup == null || state == null ||
            formFrame.Visibility == Visibility.Visible || showingConfiguration) return;
        var at = VisibleStamp();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 10, 7) };
        void Add(bool redo, LastEdit? step)
        {
            if (step?.Revision != at.Revision) return;
            var caption = redo ? "다시 실행" : "실행 취소";
            var gesture = redo ? "Ctrl+Y" : "Ctrl+Z";
            var action = Command(caption, redo ? "QuickLauncherSheetRedo" : "QuickLauncherSheetUndo",
                $"{caption} ({gesture}) · {step.Description}", () =>
                {
                    if (sheetHistory.Content == row && sheetHistory.IsVisible && Position() == at)
                        UndoEdit(at, redo);
                });
            action.Margin = new(4, 0, 0, 0);
            action.MinHeight = 44;
            AutomationProperties.SetAcceleratorKey(action, gesture);
            row.Children.Add(action);
        }
        Add(false, lastEdit);
        Add(true, redoEdit);
        if (row.Children.Count != 0)
        {
            sheetHistory.Content = row;
            sheetHistory.Visibility = Visibility.Visible;
        }
    }

    private GroupCard FocusedGroup(At at, LauncherGroup group)
    {
        var card = Identify(new GroupCard { Tag = group.Id, AllowDrop = true, Background = Brushes.Transparent },
            "QuickLauncherGroup-" + group.Id, group.Name);
        var list = new StackPanel();
        card.Child = list;
        var header = new DockPanel { Margin = new Thickness(11, 10, 44, 0) };
        AddSheetPortrait(header, 34);
        var titleCard = Identify(new GroupCard { Tag = group.Id, Child = header, Background = Brushes.Transparent },
            "QuickLauncherGroupTitle-" + group.Id, group.Name + " 제목");
        WireDrop(titleCard, group.Id);
        var menuButton = Command("⋯", "QuickLauncherMenu-" + group.Id, group.Name + " 더보기", () => { });
        menuButton.MinWidth = 34;
        menuButton.FontSize = 16;
        menuButton.Padding = new(4, 0, 4, 0);
        menuButton.Margin = new(5, 0, 0, 0);
        var popup = MakeMenu(at, group, focused: true);
        // Single-item details already show rename, add and clear. Only offer extra actions when available.
        var canMerge = group.Workspace == null && state!.Groups.Any(other => other.Id != group.Id && other.Workspace == null);
        menuButton.Visibility = group.Items.Count > 1 || canMerge || retryGroup is { } retry && retry.Group == group.Id
            ? Visibility.Visible : Visibility.Collapsed;
        if (menuButton.Visibility == Visibility.Visible) card.ContextMenu = popup;
        menuButton.ContextMenu = popup;
        menuButton.Click += (_, _) => { if (!busy && Valid(at)) { popup.PlacementTarget = menuButton; popup.Placement = PlacementMode.Bottom; popup.IsOpen = true; } };
        DockPanel.SetDock(menuButton, Dock.Right); header.Children.Add(menuButton);
        var name = Identify(new TextBox { Text = group.Name, MaxLength = GeuttunDeckTargets.LabelLimit,
            FontWeight = FontWeights.SemiBold, FontSize = 13, MinHeight = 34, ToolTip = "실행 그룹 이름 · Enter로 저장" }, "QuickLauncherGroupName-" + group.Id, "실행 그룹 이름 편집");
        name.SetResourceReference(StyleProperty, "QuickSheetField");
        void Rename()
        {
            if (!Valid(at) || busy || !groups.IsAncestorOf(card) || name.Text.Trim() == group.Name) return;
            Save(at, () => store.Rename(at.Revision, group.Id, name.Text), "실행 그룹 이름을 변경했습니다.", group.Id);
        }
        name.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Rename(); }
            else if (e.Key == Key.Escape && Valid(at) && groups.IsAncestorOf(card))
            {
                e.Handled = true;
                if (name.Text != group.Name) name.Text = group.Name;
                else ManagerWindow?.Close();
            }
        };
        // Keep a deliberate save control for touch and keyboard users; changing focus alone saves nothing.
        var saveName = Command("저장", "QuickLauncherGroupNameSave-" + group.Id, "실행 그룹 이름 저장", Rename, true);
        saveName.MinWidth = 48;
        saveName.Margin = new(5, 0, 0, 0);
        var cancel = Command("취소", "QuickLauncherGroupNameCancel-" + group.Id, "이름 변경 취소 (Esc)", () =>
        {
            if (!busy && Valid(at) && groups.IsAncestorOf(card)) { name.Text = group.Name; name.Focus(); }
        });
        cancel.Margin = new(5, 0, 0, 0);
        var menuVisibility = menuButton.Visibility;
        cancel.Visibility = saveName.Visibility = Visibility.Collapsed;
        name.TextChanged += (_, _) =>
        {
            if (!groups.IsAncestorOf(card)) return;
            var dirty = titleCard.RenamePending = name.Text.Trim() != group.Name;
            cancel.Visibility = saveName.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
            menuButton.Visibility = dirty ? Visibility.Collapsed : menuVisibility;
            sheetHistory.Visibility = dirty ? Visibility.Collapsed : Visibility.Visible;
            card.IsEnabled = !dirty;
        };
        DockPanel.SetDock(cancel, Dock.Right); header.Children.Add(cancel);
        DockPanel.SetDock(saveName, Dock.Right); header.Children.Add(saveName); header.Children.Add(name);
        groupHeading = titleCard;
        if (formFrame.Visibility != Visibility.Visible) sheetHeader.Child = titleCard;
        var info = new DockPanel { Margin = new(1, 1, 0, 7) };
        foreach (bool move in new[] { false, true })
        {
            var pick = Command(move ? "이동" : "복사", move ? "QuickLauncherMoveButton" : "QuickLauncherCopyButton",
                move ? "프로필과 빈칸을 골라 이동 (Ctrl+X → Ctrl+V)" : "그뚠뎃이나 런처에 붙여넣기 · 또는 복사할 빈칸 선택", () =>
                {
                    if (!Valid(at) || busy || !groups.IsAncestorOf(card)) return;
                    var copy = CopyOf(state!, group, move);
                    if (!move)
                    {
                        try { PublishButton(at, copy); }
                        catch (Exception error) when (Expected(error))
                        {
                            // The destination picker does not need the Windows clipboard.
                            if (!Valid(at)) return;
                            Say("클립보드를 사용할 수 없어요. 아래에서 런처의 빈칸을 직접 골라 주세요.", true);
                        }
                    }
                    if (Valid(at) && groups.IsAncestorOf(card))
                        ChooseDestination(at, copy, copy.Profile);
                });
            pick.Padding = new(9, 2, 9, 2);
            pick.Margin = new(3, 0, 0, 0);
            DockPanel.SetDock(pick, Dock.Right);
            info.Children.Add(pick);
        }
        var position = Identify(Label($"{group.Slot + 1}번 칸", 11, "QrOnAccent"), "QuickLauncherSlotLabel", "편집 중인 칸");
        position.FontWeight = FontWeights.SemiBold;
        var badge = new Border { Child = position, CornerRadius = new(5), Padding = new(6, 2, 6, 2), Margin = new(0, 0, 7, 0) };
        badge.SetResourceReference(Border.BackgroundProperty, "QrAccent");
        badge.VerticalAlignment = VerticalAlignment.Center;
        info.Children.Add(badge);
        if (group is { Workspace:null, Items.Count:1 })
        {
            var quick = Command("빠른 편집", "LauncherQuickEditShortcut", "이름 · 그림 · 실행 대상 (Shift+F2)",
                () => { if (groups.IsAncestorOf(card) && !titleCard.RenamePending) QuickEditShortcut(at,group); });
            quick.Padding = new(4,2,4,2);
            quick.MinHeight = 44;
            info.Children.Add(quick);
        }
        else info.Children.Add(Label(group.Items.Count > 0 ? $"바로가기 {group.Items.Count}개" : "빈 실행 그룹", 11, "HabitMuted"));
        list.Children.Add(info);
        var lockToggle=Command(group.ButtonLocked ? "버튼 잠금 해제" : "버튼 잠금", "LauncherButtonLock",
            "이동·삭제·덮어쓰기 방지", () => { if (groups.IsAncestorOf(card)) ToggleGroupLock(at,group); });
        lockToggle.MinHeight=38;
        lockToggle.Margin=new(0,0,0,6);
        list.Children.Add(lockToggle);
        var links = new Grid { Margin = new(-2, 0, -2, 7) };
        list.Children.Add(links);
        void Link(string title, string id, string hint, Action click, bool narrow = false)
        {
            var action = Command(title, "QuickLauncherGroup" + id + "-" + group.Id, hint, () =>
            {
                if (Valid(at) && !busy && groups.IsAncestorOf(card)) LauncherTools.Safe(click);
            });
            action.Margin = new(2, 0, 2, 0);
            action.Padding = new(5, 2, 5, 2);
            Grid.SetColumn(action, links.ColumnDefinitions.Count);
            links.ColumnDefinitions.Add(new() { Width = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            links.Children.Add(action);
        }
        Link(group.Workspace == null ? "창 배치 추가" : "창 배치 수정", "Workspace", "현재 창과 모니터 배치 설정",
            () => _ = SaveWorkspace(at, group));
        if (group.Items.Count > 0)
            Link("그뚠뎃에 연결", "Connect", "그뚠뎃의 빈 키에 이 그룹 연결", () => ConnectDeck(at, group));
        if (LauncherWorkspaceSession.Find(store, state!, group) != null)
            Link("작업 결과", "Result", "작업 결과 확인 및 다시 시도", () => WorkspaceDetails(at, group), true);
        for (int i = 0; i < group.Items.Count; i++) list.Children.Add(MakeMember(at, group, i));
        if (group.Items.Count == 0) list.Children.Add(Label("이곳에 파일이나 링크를 놓으세요.", 11, "HabitMuted"));
        var rule = new Border { Height = 1, Margin = new Thickness(1, 6, 1, 5) };
        rule.SetResourceReference(Border.BackgroundProperty, "QrEdge"); list.Children.Add(rule);
        var footer = new UniformGrid { Rows = 1, Margin = new(-2, 0, -2, 0) };
        void AddAction(Button button)
        {
            button.Margin = new(2, 2, 2, 2);
            footer.Children.Add(button);
        }
        var open = group.Items.Count > 1 ? "모두 열기" : "열기";
        var run = Command(open, "QuickLauncherRun-" + group.Id, group.Name + " " + open,
            () => { if (Valid(at)) _ = Run(at, group.Id, null); }, primary: true);
        run.MinWidth = 60;
        var append = Command("+ 추가", "QuickLauncherGroupAppend-" + group.Id, "이 그룹에 항목 추가", () => ShowInput(at, group.Id));
        groupButtons[group.Id] = group.Items.Count > 0 ? run : append;
        if (group.Items.Count > 0) AddAction(run);
        AddAction(append);
        if (group.Items.Count == 0) AddAction(Command("칸 비우기…", "QuickLauncherClearEmpty-" + group.Id,
            "빈 실행 그룹을 삭제하고 칸 비우기", () => ShowRemove(at, group, null)));
        if (group.Items.Count >= 2 && group.Workspace == null)
            AddAction(Command("그룹 풀기", "QuickLauncherSplit-" + group.Id, "그룹 풀기", () => ConfirmUngroup(at, group)));
        list.Children.Add(footer);
        if (group.Items.Count > 1)
        {
            var reuse = Label(appearance.ReuseApps ? "인자 없는 앱은 열린 창을 사용해요.\n문서·폴더·웹은 새로 열어요." :
                "열린 앱 재사용 꺼짐 · 모두 새로 열어요.", 11, "HabitMuted");
            reuse.ToolTip = LauncherGroupChoice.ReuseHint;
            reuse.TextWrapping = TextWrapping.Wrap;
            reuse.TextTrimming = TextTrimming.None;
            reuse.Margin = new(3, 6, 0, 0);
            list.Children.Add(reuse);
        }
        WireDrop(card, group.Id);
        return card;
    }

    private DockPanel PickerFace(LauncherItem item)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(5, 1, 1, 1) };
        var icon = ItemPicture(item, 19); icon.Margin = new Thickness(0, 0, 7, 0);
        DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); row.Children.Add(Label(item.Title, 12));
        return row;
    }

    private void DecorateLauncherMenu(ContextMenu popup)
    {
        var styles = StyleSheet();
        if (!popup.Resources.MergedDictionaries.Contains(styles)) popup.Resources.MergedDictionaries.Add(styles);
        PaintSheetResources(popup.Resources);
        WidgetFlyout.Attach(popup);
    }

    // Templates are the same for every slot/menu. Brush values stay local to the window or popup.
    private static readonly ConditionalWeakTable<Dispatcher,ResourceDictionary> SheetStyleCache = new();
    private static ResourceDictionary StyleSheet() => SheetStyleCache.GetValue(Dispatcher.CurrentDispatcher,
        static _ => (ResourceDictionary)XamlReader.Parse(LauncherSheetXaml));

    private const string LauncherSheetXaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Style x:Key="LauncherReuseSwitch" TargetType="ToggleButton">
  <Setter Property="Foreground" Value="{DynamicResource QrInk}"/>
  <Setter Property="FontSize" Value="12"/>
  <Setter Property="Cursor" Value="Hand"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToggleButton">
   <Border x:Name="Frame" BorderThickness="1" BorderBrush="Transparent" CornerRadius="6" Background="Transparent" Padding="2,4">
    <DockPanel>
     <Border x:Name="Track" DockPanel.Dock="Right" Width="36" Height="20" CornerRadius="10"
             Background="{DynamicResource QrSlot}" BorderBrush="{DynamicResource QrDim}" BorderThickness="1">
      <Ellipse x:Name="Thumb" Width="12" Height="12" Margin="3,0" Fill="{DynamicResource QrInk}" HorizontalAlignment="Left"/>
     </Border>
     <TextBlock DockPanel.Dock="Right" x:Name="State" Text="꺼짐" Foreground="{DynamicResource QrDim}" Margin="6,0,8,0" VerticalAlignment="Center"/>
     <ContentPresenter VerticalAlignment="Center"/>
    </DockPanel>
   </Border>
   <ControlTemplate.Triggers>
    <Trigger Property="IsChecked" Value="True">
     <Setter TargetName="Track" Property="Background" Value="{DynamicResource QrAccent}"/>
     <Setter TargetName="Track" Property="BorderBrush" Value="{DynamicResource QrAccent}"/>
     <Setter TargetName="Thumb" Property="HorizontalAlignment" Value="Right"/>
     <Setter TargetName="Thumb" Property="Fill" Value="{DynamicResource QrOnAccent}"/>
     <Setter TargetName="State" Property="Text" Value="켜짐"/>
     <Setter TargetName="State" Property="Foreground" Value="{DynamicResource QrInk}"/>
    </Trigger>
    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Frame" Property="Background" Value="{DynamicResource QrHover}"/></Trigger>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="{DynamicResource QrAccent}"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style x:Key="WidgetManagerButton" TargetType="Button">
  <Setter Property="Foreground" Value="{DynamicResource QrInk}"/><Setter Property="Background" Value="{DynamicResource QrSlot}"/>
  <Setter Property="BorderBrush" Value="{DynamicResource QrEdge}"/><Setter Property="BorderThickness" Value="1"/>
  <Setter Property="Padding" Value="7,3"/><Setter Property="FontSize" Value="12"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
   <Border x:Name="B" CornerRadius="6" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" Padding="{TemplateBinding Padding}">
    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" RecognizesAccessKey="True"/>
   </Border>
   <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="{DynamicResource QrAccent}"/></Trigger>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="{DynamicResource QrAccent}"/></Trigger>
    <Trigger Property="IsPressed" Value="True"><Setter TargetName="B" Property="Opacity" Value=".76"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter TargetName="B" Property="Opacity" Value=".58"/></Trigger>
   </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style x:Key="HabitPrimaryButton" TargetType="Button" BasedOn="{StaticResource WidgetManagerButton}">
  <Setter Property="Background" Value="{DynamicResource QrAccent}"/><Setter Property="BorderBrush" Value="{DynamicResource QrAccent}"/>
  <Setter Property="Foreground" Value="{DynamicResource QrOnAccent}"/><Setter Property="FontWeight" Value="SemiBold"/>
 </Style>
 <Style x:Key="QuickSheetField" TargetType="TextBox">
  <Setter Property="Foreground" Value="{DynamicResource QrInk}"/><Setter Property="Background" Value="{DynamicResource QrSlot}"/>
  <Setter Property="BorderBrush" Value="{DynamicResource QrEdge}"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="6,4"/>
  <Setter Property="VerticalContentAlignment" Value="Center"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox">
   <Border x:Name="B" CornerRadius="7" Padding="{TemplateBinding Padding}" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
    <ScrollViewer x:Name="PART_ContentHost" Focusable="False" HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="{TemplateBinding VerticalScrollBarVisibility}"/>
   </Border><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="{DynamicResource QrAccent}"/></Trigger>
   </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
 </Style>
 <DataTemplate x:Key="QuickStartupHeader"><TextBlock Text="{Binding}" MaxWidth="174" TextTrimming="CharacterEllipsis"/></DataTemplate>
</ResourceDictionary>
""";
}
