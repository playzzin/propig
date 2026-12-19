using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private const double DockEdge = 8;
    private readonly Dictionary<string, Button> dockButtons = new(StringComparer.Ordinal);
    private LauncherAppearance appearance = new(), accountAppearance = new();
    private Grid? dockRoot, expandedDock, foldedDock;
    private Grid? dockBody;
    private Border? foldedShell;
    private QuickLauncherCompanion? openArt, foldedArt;
    private readonly Func<string,string,System.Windows.Media.Imaging.BitmapSource?>? readSkinImage;
    private Action<string>? shapeHost;
    private QuickLauncherPalette Colors { get; set; } = QuickLauncherSkins.Palette(new(), true, SystemParameters.HighContrast);
    private bool dockDark;
    private Border? dockShell;
    private Canvas? dockList;
    private Action<Size,Size>? extentHost;
    private Button? dockMascot, foldedMascot;
    private Button? CharacterButton => stripActive ? profileName : dockMascot;
    private TextBlock? dockStatus;
    private Popup? notification;
    private DispatcherTimer? noticeTimer;
    private Action<bool>? foldHost;
    private Action? moveHost, settingsHost, closeHost, centerHost;
    private Action<int>? resizeHost;
    private bool dockFolded;
    private int lastRows = -1;

    internal void ConfigureDock(Action<bool> fold, Action move, Action settings, Action close, Action center, Action<int> rows, Action<string>? shape = null, Action<Size,Size>? extent = null)
    {
        shapeHost = shape;
        extentHost = extent;
        (foldHost, moveHost, settingsHost, closeHost, centerHost, resizeHost) = (fold, move, settings, close, center, rows);
        lastRows = -1;
        ReportRows();
        ArrangeDockArt();
    }

    internal void SetDockFolded(bool folded)
    {
        if (!compact || expandedDock == null || foldedMascot == null) return;
        if (dockFolded != folded)
        {
            lifetime++; // An in-flight read, drag or launch belongs to the previous surface.
            ClearLayoutEditing(); readAttempted = false;
            drag = null;
            ClearHighlight();
            CloseDockWindows();
            CloseForm();
            SetBusy(false);
            dockFolded = folded;
            if (folded) { StopAppSwitch(); StopKnob(); }
        }
        expandedDock.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        foldedDock!.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        ArrangeDockArt();
        if (!folded && IsLoaded)
        {
            if (Live) Reload(); else QueueRefresh();
        }
    }

    private void RequestFold(bool folded)
    {
        if (disposed) return;
        if (foldHost != null) foldHost(folded);
        else SetDockFolded(folded);
    }

    private UIElement MakeDock()
    {
        dockRoot = Identify(new Grid { HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent }, "QuickLauncherDock", "그뚠 런처 도크");
        expandedDock = new Grid { Background = Brushes.Transparent };
        LauncherActivity.Face(expandedDock,store,ShowSignal);
        foldedDock = new Grid { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
        dockRoot.Children.Add(expandedDock);
        dockRoot.Children.Add(foldedDock);
        dockShell = Shell();
        expandedDock.Children.Add(dockShell);
        dockBody = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        dockBody.RowDefinitions.Add(new() { Height = new(QuickLauncherArrangement.HeaderHeight) });
        dockBody.RowDefinitions.Add(new() { Height = GridLength.Auto });
        dockBody.RowDefinitions.Add(new() { Height = new(0) });
        expandedDock.Children.Add(dockBody);

        dockMascot = DockButton("QuickLauncherMascot", "그뚠이 · 바로가기 추가 및 런처 관리", 64, 38);
        dockMascot.VerticalAlignment = VerticalAlignment.Top;
        DuoCharacter.Attach(dockMascot,() => Live && !busy && !dockFolded && !editingLayout &&
            (ManagerWindow==null || showingConfiguration) && !profileActionPending, FindProgram,
            () => ShowLauncherConfiguration());
        dockMascot.Click += (_, _) => { if(!LauncherActivity.Open(store.FilePath)) ShowLauncherConfiguration(LauncherTab.Character); };
        WireDrop(dockMascot, null);
        // A slot owns its right click. The character and the remaining surface share one menu.
        expandedDock.MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Right) return;
            e.Handled = true;
            ShowDockMenu(atPointer: true);
        };
        expandedDock.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            ShowDockMenu();
        };
        WireMove(dockMascot);
        expandedDock.Children.Add(dockMascot);

        BuildArrangementChrome();
        dockList = Identify(new Canvas { HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true }, "QuickLauncherDockSlots","바로가기 버튼");
        dockList.IsEnabledChanged += (_,_) => RefreshNavigationAvailability();
        Grid.SetRow(dockList,1);
        dockBody.Children.Add(dockList);
        WireBackgroundMove(expandedDock);
        foldedShell = Shell();
        foldedDock.Children.Add(foldedShell);
        foldedMascot = DockButton("QuickLauncherCharacter", "런처 펼치기 · 끌어서 이동", 58, 34);
        foldedMascot.VerticalContentAlignment = VerticalAlignment.Bottom;
        foldedMascot.Click += (_, _) => RequestFold(false);
        WireMove(foldedMascot);
        foldedDock.Children.Add(foldedMascot);
        dockStatus = Identify(new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false },
            "QuickLauncherStatus", "런처 상태");
        AutomationProperties.SetLiveSetting(dockStatus, AutomationLiveSetting.Polite);
        dockRoot.Children.Add(dockStatus);
        Panel.SetZIndex(signalMark,50);
        expandedDock.Children.Add(signalMark);
        PaintDock();
        Loaded += DockLoaded;
        Unloaded += DockUnloaded;
        return dockRoot;
    }

    private static Border Shell() => new() { CornerRadius = new CornerRadius(14),
        Child = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) },
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = System.Windows.Media.Colors.Black,
            Opacity = .16, BlurRadius = 8, ShadowDepth = 2, Direction = 270 }, IsHitTestVisible = false };

    private sealed class DockCellButton(bool pressFeedback) : Button
    {
        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            PaintMotion();
        }
        private void PaintMotion()
        {
            if (pressFeedback && Content is FrameworkElement { IsHitTestVisible: false } art)
                GeuttunDeckBrandFace.PressSurface(art, IsPressed, IsMouseOver && Mouse.LeftButton == MouseButtonState.Released);
        }
        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); PaintMotion(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); PaintMotion(); }
    }

    private static Button DockButton(string id, string name, double width, double height, bool pressFeedback = false)
    {
        var button = Identify(new DockCellButton(pressFeedback) { Padding = new Thickness(0), Width = width, Height = height,
            MinWidth = 0, MinHeight = 0, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand, ToolTip = name }, id, name);
        button.SetResourceReference(StyleProperty, "QuickLauncherCellButton");
        return button;
    }

    private static TextBlock GlyphLabel(string glyph, double size) => new() { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center, IsHitTestVisible = false };

    private void DockLoaded(object sender, RoutedEventArgs e)
    {
        AttachInputMonitor();
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        SystemParameters.StaticPropertyChanged += DockSystemChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= LauncherPreferenceChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += LauncherPreferenceChanged;
    }
    private void DockUnloaded(object sender, RoutedEventArgs e)
    {
        DetachInputMonitor();
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= LauncherPreferenceChanged;
    }
    private void LauncherPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (appearance.Theme == "system" && (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color))
            QueueDockRefresh();
    }
    private void DetachDockEvents()
    {
        DetachInputMonitor();
        Loaded -= DockLoaded;
        Unloaded -= DockUnloaded;
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= LauncherPreferenceChanged;
        RemoveArt();
        managerRoot.PreviewKeyDown -= OnKeyDown;
    }
    private void DockSystemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast) or null or "") { PaintDock(); RenderDock(); }
    }

    private void ReadDockAppearance()
    {
        try { SetDockAppearance(store.ReadAppearance(rememberedPages)); }
        catch (Exception error) when (Expected(error))
        {
            SetDockAppearance(new());
            Say("모양 설정을 읽을 수 없어 기본 모양을 표시합니다.", true);
        }
    }

    internal void SetDockAppearance(LauncherAppearance value)
    {
        accountAppearance = value;
        var effective = state?.ProfileMascot is {} pet ? value with { Mascot = pet } : value;
        if (appearance == effective && dockShell != null) return;
        appearance = effective;
        PaintDock();
    }

    private static SolidColorBrush ColorBrush(uint rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private Brush DockInk => Colors.Ink;
    private Brush DockLine => Colors.Edge;
    private Brush DockTile => Colors.Slot;
    private Brush Accent => Colors.Accent;

    private static FrameworkElement Mark(string kind, Brush ink)
    {
        return new System.Windows.Shapes.Path { Width = kind == "plus" ? 10.7 : 8.4, Height = kind == "plus" ? 10.7 : 5.0,
            Stretch = Stretch.Fill, Data = Geometry.Parse(kind switch { "plus" => "M7 1 V13 M1 7 H13", "up" => "M1 5 L5 1 9 5", _ => "M1 1 L5 5 9 1" }),
            Stroke = ink, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    }

    private void RemoveArt()
    {
        if (openArt != null) { expandedDock?.Children.Remove(openArt.Back); expandedDock?.Children.Remove(openArt.Front); openArt.Dispose(); openArt = null; }
        if (foldedArt != null) { foldedDock?.Children.Remove(foldedArt.Back); foldedDock?.Children.Remove(foldedArt.Front); foldedArt.Dispose(); foldedArt = null; }
    }

    private void PaintDock()
    {
        dockDark = QuickLauncherSkins.Dark(appearance.Theme);
        Colors = QuickLauncherSkins.Palette(appearance, dockDark, SystemParameters.HighContrast);
        if (dockShell == null) return;
        RemoveArt();
        bool skin = QuickLauncherCompanion.Supports(appearance.Mascot);
        if (skin)
        {
            void Attach(Grid host, QuickLauncherCompanion art)
            {
                Panel.SetZIndex(art.Back,-1); Panel.SetZIndex(art.Front,3);
                host.Children.Add(art.Back); host.Children.Add(art.Front);
            }
            openArt = new(appearance.Mascot, false, dockDark, expandedDock!, readSkinImage);
            foldedArt = new(appearance.Mascot, true, dockDark, foldedDock!, readSkinImage);
            Attach(expandedDock!,openArt); Attach(foldedDock!,foldedArt);
        }
        dockMascot!.Content = null;
        dockMascot.Visibility = skin ? Visibility.Visible : Visibility.Collapsed;
        dockShell.Background = foldedShell!.Background = Colors.Panel;
        ((Border)dockShell.Child).BorderBrush = ((Border)foldedShell.Child).BorderBrush = Colors.Ring;
        var handle = new Border { Width = 44, Height = 20, CornerRadius = new CornerRadius(8), Margin = new Thickness(0,0,0,7),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Background = DockTile, BorderBrush = DockLine, BorderThickness = new Thickness(1), Child = Mark("up", Colors.Dim) };
        panelFoldHandle = handle; foldedMascot!.Content = handle;
        TintArrangementChrome();
        ArrangeDockArt();
        shapeHost?.Invoke(appearance.Mascot);
    }

    private void PositionDockHint(Button button)
    {
        if (button.ToolTip is not string text || dockRoot == null) return;
        // Keep a long hint off the neighbouring shortcuts, including on a narrow strip.
        var tip = new ToolTip { Content = text, Tag = "LauncherHint", Foreground = Colors.SheetInk,
            Background = Colors.Sheet, BorderBrush = Colors.SheetEdge };
        // A keyboard hint must not cover the adjacent undo button or copy feedback.
        button.ToolTipOpening += (_, e) =>
        {
            if (notification?.IsOpen == true || ManagerWindow != null || drag != null) e.Handled = true;
        };
        tip.SetResourceReference(StyleProperty, "QuickLauncherHint");
        ToolTipService.SetPlacementTarget(button, dockRoot);
        ToolTipService.SetPlacement(button, arrangement.Layout == "horizontal" ? PlacementMode.Bottom : PlacementMode.Right);
        button.ToolTip = tip;
    }

    private GroupCard MakeDockSlot(At at, LauncherGroup group, QuickLauncherArrangement.Cell cell, int absoluteSlot)
    {
        var tile = Identify(new GroupCard { IsDock = true, Tag = group.Id, Width = cell.Bounds.Width, Height = cell.Bounds.Height,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0),
            Clip = cell.Face(), SnapsToDevicePixels = true }, "QuickLauncherGroup-" + group.Id, group.Name);
        var grid = new Grid { Background = Brushes.Transparent };
        tile.Child = grid;
        var run = DockButton("QuickLauncherRun-" + group.Id, group.Name, cell.Bounds.Width, cell.Bounds.Height, pressFeedback: true);
        var picture = GroupPicture(group);
        var art = new Grid { Width = cell.Bounds.Width, Height = cell.Bounds.Height, IsHitTestVisible = false };
        var surface = CellSurface(cell,false);
        art.Children.Add(surface);
        bool names = appearance.ShowNames && !editingLayout;
        var strip = QuickLauncherArrangement.IsStrip(arrangement.Layout);
        double pictureSize = names ? strip ? 16 : 22 : strip ? 27 : Math.Min(33,cell.Bounds.Width-12);
        if (names && (cell.Hex || cell.Round)) pictureSize = 19;
        var face = new Viewbox { Width = pictureSize, Height = pictureSize, Child = picture,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            StretchDirection = StretchDirection.DownOnly };
        if (names)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(face);
            if (cell.Hex || cell.Round) stack.Margin = new Thickness(0, 0, 0, 5);
            var label = new TextBlock { Text = group.Name, FontSize = strip ? 9 : group.Name.Length >= 4 ? 9.5 : 10.5,
                FontWeight = FontWeights.SemiBold,
                // Keep everyday Korean titles on one line. Bound their natural
                // width before shrinking so extra-long titles use an ellipsis.
                MaxWidth = strip ? 43 : 46,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, Foreground = DockInk, Margin = new Thickness(0,1,0,0) };
            stack.Children.Add(new Viewbox
            {
                MaxWidth = cell.Bounds.Width - (cell.Round ? 8 : cell.Hex ? 5 : strip ? 3 : 4),
                Height = strip ? 13 : 14, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Child = Identify(label,"QuickLauncherName-" + group.Id, group.Name)
            });
            art.Children.Add(stack);
        }
        else art.Children.Add(face);
        if(editingLayout) { surface.Stroke=moveSource==group.Id?Accent:Colors.Edge; AddMoveMark(art,moveSource==group.Id); }
        if (!editingLayout) LauncherActivity.Badge(art,run,store,group.Items is [{ Action:"app" } only]?only.Target:null,
            group.Id,group.Workspace is {} work && work.Machine!=LauncherWorkspace.Here, above: names);
        AddFaceFocus(run,art,cell);
        run.Content = art;
        run.MouseEnter += (_, _) => surface.Fill = Colors.Hover;
        run.MouseLeave += (_, _) => surface.Fill = DockTile;
        WireDrag(run, group.Id);
        AttachSlotKeys(run,absoluteSlot);
        run.ToolTip = $"{absoluteSlot + 1}번 칸 · {group.Name}" + (group.Items.Count == 0 ? " · 빈 실행 그룹" :
            $" · {group.Items.Count}개 열기\n" + string.Join("\n", group.Items.Select(item => "• " + item.Title)) +
            "\n" + (group.Workspace==null?LauncherGroupChoice.ReuseHint:"작업 환경 · 일치하는 창을 찾아 배치합니다."));
        run.ToolTip += "\n" + LauncherSlotShortcuts.Hint + "\n" + LauncherSlotShortcuts.DragHint;
        AutomationProperties.SetHelpText(run, "Ctrl+클릭으로 선택, Enter로 열기, 우클릭 또는 F2로 편집, Delete로 비우기, Ctrl+K로 찾기, Ctrl+C로 복사, Ctrl+X로 이동, 빈칸에서 Ctrl+V 또는 Ctrl+끌기로 복사, Ctrl+방향키로 순서를 변경합니다. Page Up·Down으로 더 많은 칸을 봅니다.");
        if(editingLayout)
        {
            run.Cursor=Cursors.SizeAll;
            run.ToolTip=$"{absoluteSlot + 1}번 칸 · " + (moveSource==null?group.Name+" · 끌거나 클릭하여 이동 선택":"선택한 바로가기를 이 버튼 앞에 놓기");
            AutomationProperties.SetName(run,group.Name+" · 배치 편집");
            AutomationProperties.SetHelpText(run,"끌어서 이동하거나 Enter로 선택하고 놓을 칸을 누르세요. F2 편집, Delete 삭제 확인.");
            if(moveSource==group.Id) AutomationProperties.SetItemStatus(run,"이동할 바로가기");
        }
        PositionDockHint(run);
        run.Click += (_, _) =>
        {
            if(DockInputBlocked || !Valid(at) || !dockButtons.TryGetValue(group.Id,out var actual) || !ReferenceEquals(run,actual)) return;
            if(editingLayout) PickMoveSource(at,group);
            else if (group.Items.Count == 0) ShowInput(at,group.Id); else _=Run(at,group.Id,null);
        };
        run.PreviewKeyDown += (_, e) =>
        {
            if (busy || !Valid(at) || DockInputBlocked || dockFolded || dockButtons.GetValueOrDefault(group.Id) != run) return;
            if (e.Key is Key.F2 or Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                if (!e.IsRepeat && e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.Shift &&
                    group is { Workspace:null, Items.Count:1 }) QuickEditShortcut(at,group);
                else if (!e.IsRepeat) EditGroup(at, group);
                e.Handled = true;
            }
            else if ((e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key) == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (!e.IsRepeat && !DockInputBlocked) ShowRemove(at, group, null);
            }
            else if ((e.Key is Key.Up or Key.Down or Key.Left or Key.Right) && Keyboard.Modifiers == ModifierKeys.Control)
            {
                BumpGroup(at, group.Id, e.Key is Key.Down or Key.Right);
                e.Handled = true;
            }
        };
        tile.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (!Valid(at) || busy || DockInputBlocked || dockFolded || dockButtons.GetValueOrDefault(group.Id) != run) return;
            e.Handled = true;
            EditGroup(at, group);
        };

        dockButtons[group.Id] = run;
        grid.Children.Add(run);
        if(editingLayout)
        {
            Side("QuickLauncherEdit-", "편집", "\uE70F", HorizontalAlignment.Left, () => EditGroup(at, group));
            Side("QuickLauncherDelete-", "칸 비우기", "\uE711", HorizontalAlignment.Right, () => ShowRemove(at, group, null));
        }
        Button Side(string id, string name, string symbol, HorizontalAlignment side, Action click)
        {
            double buttonSize = QuickLauncherArrangement.IsStrip(arrangement.Layout) ? 14 : 18;
            var action = DockButton(id + group.Id, group.Name + " " + name, buttonSize, buttonSize);
            action.HorizontalAlignment = side;
            action.VerticalAlignment = VerticalAlignment.Top;
            action.Margin = new Thickness(cell.Hex || cell.Round ? 4 : 1,cell.Hex || cell.Round ? 7 : 1,cell.Hex || cell.Round ? 4 : 1,0);
            var mark = GlyphLabel(symbol, buttonSize<16 ? 8 : 9);
            mark.Foreground = Colors.SheetInk;
            action.Content = new Border { Width = buttonSize, Height = buttonSize, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(9), Background = Colors.Sheet, BorderBrush = Colors.SheetEdge, BorderThickness = new Thickness(1), Child = mark };
            action.Click += (_, _) => { if (editingLayout && !busy && Valid(at) && dockList?.IsAncestorOf(action)==true) click(); };
            grid.Children.Add(action);
            return action;
        }
        tile.BeforeGuide = EdgeLayer(false);
        tile.AfterGuide = EdgeLayer(true);
        Border EdgeLayer(bool after)
        {
            var surface = Identify(new Grid { Width = cell.Bounds.Width,Height = cell.Bounds.Height,Background = Brushes.Transparent },
                "QuickLauncherInsert" + (after ? "After-" : "Before-") + group.Id, after ? "다음에 놓기" : "앞에 놓기");
            var line = Identify(ArrangementGuide(cell, after),
                "QuickLauncherGuide" + (after ? "After-" : "Before-") + group.Id, after ? "뒤 삽입선" : "앞 삽입선");
            surface.Children.Add(line);
            surface.IsHitTestVisible = false;
            grid.Children.Add(surface);
            WireDrop(surface, group.Id, tile, after, observed: at);
            return line;
        }
        WireDrop(tile, group.Id, tile, cell: cell, observed: at);
        return tile;
    }

    private FrameworkElement GroupPicture(LauncherGroup group)
    {
        if (group.Workspace is {} workspace)
            return new TextBlock { Text=workspace.Icon, FontSize=24, Foreground=DockInk, ToolTip="작업 환경",
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
        if (group.Items.Count == 0)
        {
            var folder = GlyphLabel("\uE8B7", 21);
            folder.Foreground = Colors.Dim;
            return folder;
        }
        if (group.Items.Count == 1)
        {
            var item = group.Items[0];
            var canvas = new Grid();
            canvas.Children.Add(ItemPicture(item,30));
            if (!appearance.ShowNames && item.Action is "folder" or "web")
            {
                var mark = GlyphLabel(item.Action == "folder" ? "\uE8B7" : "\uE8A7",9);
                mark.Foreground = Colors.Dim;
                canvas.Children.Add(new Border { Width = 13, Height = 13, Margin = new Thickness(0,0,1,1),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    CornerRadius = new CornerRadius(4), Background = Colors.Sheet, Child = mark });
            }
            return canvas;
        }
        var mosaic = new Canvas { Width = 32, Height = 32 };
        for (int n=0; n<Math.Min(4,group.Items.Count); n++)
        {
            var part = ItemPicture(group.Items[n],15);
            Canvas.SetLeft(part,n%2*17); Canvas.SetTop(part,n/2*17);
            mosaic.Children.Add(part);
        }
        return mosaic;
    }

    private static readonly uint[] InitialColours = [0x4f6ef2, 0xdc6a52, 0x2f9268, 0x9b5fd0, 0xc8912c, 0x3a8fb0, 0xc9557a];
    private FrameworkElement ItemPicture(LauncherItem item, double size)
    {
        if (!SystemParameters.HighContrast && GeuttunDeckArtwork.Preview(item.DeckImage?.Text) is { } picture)
            return new Image { Source = picture, Width = size, Height = size, Stretch = Stretch.Uniform };
        bool small = size < 20;
        var title = item.Title.Trim();
        var letter = title.Length == 0 ? "?" : System.Globalization.StringInfo.GetNextTextElement(title).ToUpperInvariant();
        var fill = ColorBrush(InitialColours[title.Aggregate(0,(sum,c)=>(sum+c)%InitialColours.Length)]);
        var glyph = new TextBlock { Text = letter, FontFamily = new FontFamily("Segoe UI"), FontSize = small ? 9 : 15,
            Foreground = SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Brushes.White,
            FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(small ? 4 : 6),
            Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : fill, Child = glyph,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (item.Action == "web" && item.Icon != null)
            tile.Child = GeuttunDeckEditor.Graphic(item.Icon, size * .65,
                SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Brushes.White);
        if (item is { Action: "web", Icon: "globe", DeckImage: null } && !SystemParameters.HighContrast)
            WebLogos?.Bind(tile, item.Target, size, logo =>
            {
                tile.Background = Brushes.Transparent;
                tile.Child = logo;
            });
        if ((item.Action is "app" or "folder" or "file") && !SystemParameters.HighContrast)
        {
            async void LoadIcon(object sender, RoutedEventArgs args)
            {
                tile.Loaded -= LoadIcon;
                var ticket = lifetime;
                try
                {
                    var image = await QuickLauncherIcons.LoadAsync(item);
                    if (image != null && tile.IsLoaded && ticket == lifetime && Live && !SystemParameters.HighContrast)
                    {
                        tile.Background = Brushes.Transparent;
                        tile.Child = new Image { Source = image, Stretch = Stretch.Uniform, IsHitTestVisible = false };
                    }
                }
                catch (Exception error) when (Expected(error)) { }
            }
            tile.Loaded += LoadIcon;
        }
        return tile;
    }

    private void Reorder(At at, string source, string neighbor, bool after) =>
        Save(at, () => store.Reorder(at.Revision, source, neighbor, after), "바로가기 순서를 변경했습니다.", source);

    private void BumpGroup(At at, string id, bool down)
    {
        if (!Valid(at) || state == null) return;
        var i = state.Groups.FindIndex(g => g.Id == id) + (down ? 1 : -1);
        if ((uint)i < (uint)state.Groups.Count) Reorder(at, id, state.Groups[i].Id, down);
    }

    private void WireMove(Button handle, Func<bool>? enabled = null)
    {
        Point? down = null;
        handle.PreviewMouseLeftButtonDown += (_, e) => down = enabled?.Invoke()!=false ? e.GetPosition(this) : null;
        handle.PreviewMouseLeftButtonUp += (_, _) => down = null;
        handle.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { down = null; return; }
            if (down is not { } point) return;
            var delta = e.GetPosition(this) - point;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            handle.ReleaseMouseCapture();
            e.Handled = true;
            if (!disposed) moveHost?.Invoke();
        };
    }

    private void WireBackgroundMove(Grid area)
    {
        area.MouseLeftButtonDown += (_, e) =>
        {
            if (disposed || e.Handled || CardUnder(e.OriginalSource as DependencyObject ?? area) != null) return;
            // Button presses are handled by ButtonBase. Only the unoccupied surface reaches here.
            e.Handled = true;
            moveHost?.Invoke();
        };
    }

    private Image? hubPortrait, stripPortrait;
    private Action? restorePose;
    private void ShowPose(string id)
    {
        if (!QuickLauncherCompanion.Supports(appearance.Mascot) || SystemParameters.HighContrast) return;
        var source = readSkinImage == null ? QuickLauncherCompanion.Portrait(id) : readSkinImage(id,"portrait");
        if (source == null) return;
        void Pose(Image? image)
        {
            if (image?.IsVisible != true) return;
            var original = image.Source;
            image.Source = source;
            restorePose += () => image.Source = original;
        }
        Pose(hubPortrait);
        Pose(stripPortrait);
        if (openArt != null)
            foreach (var image in openArt.Back.Children.OfType<Image>().Concat(openArt.Front.Children.OfType<Image>())) Pose(image);
    }

    private Action? undoClear;
    private (TextBlock Label, ScaleTransform Progress)? dialHint;

    // One low-frequency timer for the thin bar and its deadline. A continuous
    // animation on a popup can wait for presentation on an inactive display.
    private void RefreshDialHint()
    {
        if (noticeTimer == null || dialHint is not { } hint) return;
        var left = SelectionLifetime - Stopwatch.GetElapsedTime(knobSelectedAt);
        if (left <= TimeSpan.Zero || knobGroup == null || notification?.IsOpen != true)
        {
            StopNotice();
            return;
        }
        bool animate = SystemParameters.ClientAreaAnimation;
        hint.Progress.ScaleX = animate ? left / SelectionLifetime : 1;
        double next = animate ? Math.Min(80, left.TotalMilliseconds) : left.TotalMilliseconds;
        noticeTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, next));
        noticeTimer.Start();
    }

    private void DockNotice(string message, bool warning, LauncherGroup? cleared = null, bool offerUndo = false,
        bool dialTurn = false)
    {
        if (DuoPrivacy.Current.Active || dockStatus == null || !IsVisible || dockFolded) return;
        // A new status must not leave an old, now invisible selection armed.
        if (!dialTurn && knobGroup != null) ClearKnobSelection();
        AnnounceStatus(dockStatus, message);
        foreach (var button in slotFocus.Values)
            if (button.ToolTip is ToolTip { IsOpen: true } tip)
                tip.SetCurrentValue(System.Windows.Controls.ToolTip.IsOpenProperty, false);
        // A wheel burst should not create and tear down a native popup for
        // every detent. Only a passive selection hint can be reused.
        bool selecting = dialTurn && knobGroup != null;
        if (selecting && dialHint is { } hint && noticeTimer != null &&
            notification is { IsOpen: true, IsHitTestVisible: false })
        {
            hint.Label.Text = message;
            ShowPose("geuttun-think");
            noticeTimer.Stop();
            RefreshDialHint();
            return;
        }
        // Turning, pressing and showing a result are one continuous interaction.
        // Keep the native window only for a matching, passive surface. Each state
        // still owns fresh text, progress, timer and portrait restoration.
        Border? reuse = (selecting || dialHint != null) && !warning && !offerUndo && cleared == null &&
            notification is { IsOpen: true, IsHitTestVisible: false, Child: Border frame } &&
            notification.PlacementTarget == dockShell && frame.Background == Colors.Sheet &&
            frame.BorderBrush == Accent ? frame : null;
        if (reuse != null) ResetNoticeContent();
        else StopNotice();
        if (knobGroup != null) ShowPose("geuttun-think");
        else if (warning) ShowPose("geuttun-rest");
        else if ((busy || offerUndo) && SystemParameters.ClientAreaAnimation) ShowPose("geuttun-cheer");
        var text = Label(message, 12);
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxWidth = 240;
        text.Foreground = DockInk;
        var content = new StackPanel();
        content.Children.Add(text);
        if (knobGroup != null)
        {
            var amount = new ScaleTransform(1,1);
            content.Children.Add(new Border { Background = Accent, Height = 2, Margin = new(0,5,0,0),
                RenderTransform = amount, IsHitTestVisible = false });
            if (selecting) dialHint = (text, amount);
        }
        if (offerUndo && Position() is { } afterEdit && (lastEdit ?? redoEdit)?.Revision == afterEdit.Revision)
        {
            void Replay(bool redo)
            {
                if (undoClear == Undo && !dockFolded && ManagerWindow == null && Position() == afterEdit) UndoEdit(afterEdit, redo);
            }
            void Undo() => Replay(false);
            undoClear = Undo;
            var row = new UniformGrid { Rows = 1, Margin = new(-2, 5, -2, 1) };
            if (lastEdit?.Revision == afterEdit.Revision)
            {
                var restore = cleared != null
                    ? Command("실행 취소", "QuickLauncherUndoClear", $"{cleared.Name} 복원 (Ctrl+Z)", Undo)
                    : Command("실행 취소", "QuickLauncherUndoEdit", "마지막 변경 되돌리기 (Ctrl+Z)", Undo);
                AutomationProperties.SetAcceleratorKey(restore, "Ctrl+Z");
                row.Children.Add(restore);
            }
            if (redoEdit?.Revision == afterEdit.Revision)
            {
                var redo = Command("다시 실행", "QuickLauncherRedoEdit", "방금 취소한 변경 다시 적용 (Ctrl+Y)", () => Replay(true));
                AutomationProperties.SetAcceleratorKey(redo, "Ctrl+Y");
                row.Children.Add(redo);
            }
            foreach (Button action in row.Children) { action.Margin = new Thickness(2); action.MinHeight = 34; }
            content.Children.Add(row);
        }
        bool interactive = undoClear != null || busy && warning && retryGroup != null;
        if (busy && warning && retryGroup is {} retry)
        {
            var again = Command($"실패한 {retry.Failed.Length}개만 다시 열기","LauncherRetryFailed","실패한 항목만 재시도",() =>
            {
                StopNotice();
                _ = Run(retry.At,retry.Group,null,retry);
            });
            again.Margin = new(0,6,0,3);
            content.Children.Add(again);
        }
        var surface = reuse ?? new Border
        {
            Background = Colors.Sheet, BorderBrush = warning ? DockLine : Accent,
            CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 8, 4)
        };
        if (selecting)
        {
            // Reserve two lines and the progress bar before opening the window.
            // Longer labels and large fonts can still expand the surface.
            surface.MinWidth = 242;
            surface.MinHeight = 54;
        }
        if (selecting || reuse != null) content.VerticalAlignment = VerticalAlignment.Center;
        surface.Child = content;
        if (reuse == null)
        {
            notification = new Popup { PlacementTarget = dockShell, Placement = PlacementMode.Right, AllowsTransparency = true,
                IsHitTestVisible = interactive, Focusable = false, Child = surface };
            notification.IsOpen = true;
        }
        noticeTimer = new DispatcherTimer();
        if (selecting)
        {
            noticeTimer.Tick += (_, _) => RefreshDialHint();
            RefreshDialHint();
        }
        else
        {
            noticeTimer.Interval = TimeSpan.FromSeconds(interactive ? 8 : warning ? 4 : 2);
            noticeTimer.Tick += (_, _) => StopNotice();
            noticeTimer.Start();
        }
    }

    private void ResetNoticeContent()
    {
        undoClear = null;
        if (dialHint != null) RemoveSelectionRing();
        dialHint = null;
        restorePose?.Invoke();
        restorePose = null;
        noticeTimer?.Stop();
        noticeTimer = null;
    }

    private void StopNotice()
    {
        ResetNoticeContent();
        if (notification != null) notification.IsOpen = false;
        notification = null;
    }
}
