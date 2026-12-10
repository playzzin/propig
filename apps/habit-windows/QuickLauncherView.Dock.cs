using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private const double SlotHeight = 49, DockEdge = 8;
    private readonly Dictionary<string, Button> dockButtons = new(StringComparer.Ordinal);
    private LauncherAppearance appearance = new();
    private Grid? dockRoot, expandedDock;
    private Border? dockShell;
    private StackPanel? dockList;
    private ScrollViewer? dockScroll;
    private Button? dockMenu, dockAdd, dockFold, dockMascot, foldedMascot;
    private TextBlock? dockStatus;
    private Popup? notification;
    private DispatcherTimer? noticeTimer;
    private Action<bool>? foldHost;
    private Action? moveHost, settingsHost, closeHost, centerHost;
    private Action<int>? resizeHost;
    private bool dockFolded;
    private int lastRows = -1;

    internal void ConfigureDock(Action<bool> fold, Action move, Action settings, Action close, Action center, Action<int> rows)
    {
        (foldHost, moveHost, settingsHost, closeHost, centerHost, resizeHost) = (fold, move, settings, close, center, rows);
        lastRows = -1;
        ReportRows();
    }

    internal void SetDockFolded(bool folded)
    {
        if (!compact || expandedDock == null || foldedMascot == null) return;
        if (dockFolded != folded)
        {
            lifetime++; // An in-flight read, drag or launch belongs to the previous surface.
            readAttempted = false;
            drag = null;
            ClearHighlight();
            CloseDockWindows();
            CloseForm();
            SetBusy(false);
            dockFolded = folded;
        }
        expandedDock.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        foldedMascot.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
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
        dockRoot = Identify(new Grid { Width = 76, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent }, "QuickLauncherDock", "그뚠 런처 도크");
        expandedDock = new Grid { Background = Brushes.Transparent };
        dockRoot.Children.Add(expandedDock);
        dockShell = new Border { Width = 58, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 42, 0, 8) };
        expandedDock.Children.Add(dockShell);
        var content = new StackPanel();
        expandedDock.Children.Add(content);
        var head = new Grid { Height = 68, Background = Brushes.Transparent };
        content.Children.Add(head);
        dockMascot = DockButton("QuickLauncherMascot", "런처 메뉴 · 캐릭터를 끌어 이동", 65, 56);
        dockMascot.VerticalAlignment = VerticalAlignment.Top;
        dockMascot.ToolTip = "캐릭터를 끌어 이동";
        dockMascot.Click += (_, _) => ShowDockMenu();
        WireMove(dockMascot);
        head.Children.Add(dockMascot);
        dockMenu = DockButton("QuickLauncherDockMenu", "런처 메뉴", 34, 18);
        dockMenu.VerticalAlignment = VerticalAlignment.Bottom;
        dockMenu.Margin = new Thickness(0, 0, 0, 2);
        dockMenu.Content = GlyphLabel("\uE712", 16);
        dockMenu.Click += (_, _) => ShowDockMenu();
        head.Children.Add(dockMenu);
        dockList = new StackPanel { Width = 76 };
        dockScroll = Identify(new ScrollViewer { Content = dockList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, CanContentScroll = false, MaxHeight = SlotHeight * 5,
            Focusable = false }, "QuickLauncherDockScroll", "저장한 바로가기");
        content.Children.Add(dockScroll);
        dockAdd = DockButton("QuickLauncherDrop", "파일·폴더·웹 주소 추가", 44, 44);
        dockAdd.Click += (_, _) => { if (Position() is { } at) ShowInput(at, null); };
        var plusSlot = new Grid { Height = SlotHeight };
        plusSlot.Children.Add(dockAdd);
        content.Children.Add(plusSlot);
        WireDrop(dockAdd, null);
        dockFold = DockButton("QuickLauncherDockFold", "런처 접기", 35, 23);
        dockFold.Content = GlyphLabel("\uE70D", 13);
        dockFold.Click += (_, _) => RequestFold(true);
        var foot = new Grid { Height = 34 };
        dockFold.VerticalAlignment = VerticalAlignment.Top;
        foot.Children.Add(dockFold);
        content.Children.Add(foot);
        WireBackgroundMove(expandedDock);
        WireDrop(expandedDock, null);
        foldedMascot = DockButton("QuickLauncherCharacter", "런처 펼치기 · 끌어서 이동", 57, 45);
        foldedMascot.Visibility = Visibility.Collapsed;
        foldedMascot.Click += (_, _) => RequestFold(false);
        WireMove(foldedMascot);
        dockRoot.Children.Add(foldedMascot);
        dockStatus = Identify(new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false },
            "QuickLauncherStatus", "런처 상태");
        AutomationProperties.SetLiveSetting(dockStatus, AutomationLiveSetting.Polite);
        dockRoot.Children.Add(dockStatus);
        PaintDock();
        Loaded += DockLoaded;
        Unloaded += DockUnloaded;
        return dockRoot;
    }

    private static Button DockButton(string id, string name, double width, double height)
    {
        var button = Identify(new Button { Padding = new Thickness(0), Width = width, Height = height,
            MinWidth = 0, MinHeight = 0, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand, ToolTip = name }, id, name);
        button.SetResourceReference(StyleProperty, "WidgetManagerButton");
        return button;
    }

    private static TextBlock GlyphLabel(string glyph, double size) => new() { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center, IsHitTestVisible = false };

    private void DockLoaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        SystemParameters.StaticPropertyChanged += DockSystemChanged;
    }
    private void DockUnloaded(object sender, RoutedEventArgs e) => SystemParameters.StaticPropertyChanged -= DockSystemChanged;
    private void DetachDockEvents()
    {
        Loaded -= DockLoaded;
        Unloaded -= DockUnloaded;
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        managerRoot.PreviewKeyDown -= OnKeyDown;
    }
    private void DockSystemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast) or null or "") { PaintDock(); RenderDock(); }
    }

    private void ReadDockAppearance()
    {
        try { SetDockAppearance(store.ReadAppearance()); }
        catch (Exception error) when (Expected(error))
        {
            SetDockAppearance(new());
            Say("모양 설정을 읽을 수 없어 기본 모양을 표시합니다.", true);
        }
    }

    internal void SetDockAppearance(LauncherAppearance value)
    {
        appearance = value;
        PaintDock();
    }

    private static SolidColorBrush ColorBrush(uint rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private Brush DockPaint(string systemResource, uint dark, uint light, Brush accessible)
    {
        if (SystemParameters.HighContrast) return accessible;
        if (appearance.Theme == "system" && TryFindResource(systemResource) is Brush themeBrush) return themeBrush;
        return ColorBrush(appearance.Theme == "light" ? light : dark);
    }

    private Brush DockInk => DockPaint("HabitText", 0xeceef2, 0x222832, SystemColors.WindowTextBrush);
    private Brush DockLine => DockPaint("HabitControlLine", 0x51545d, 0x979ba4, SystemColors.WindowTextBrush);
    private Brush DockTile => DockPaint("GeuttunBrushSurfaceRaised", 0x383b42, 0xe5e7ed, SystemColors.WindowBrush);
    private Brush Accent => SystemParameters.HighContrast ? SystemColors.HighlightBrush :
        ColorBrush(appearance.Tint switch { "sky" => 0x78b9f1, "rose" => 0xe898af, "amber" => 0xe7b169, "violet" => 0xaa9cef, _ => 0x73cbb9 });

    private void PaintDock()
    {
        if (dockShell == null) return;
        dockShell.Background = DockPaint("GeuttunBrushSurface", 0x26292f, 0xf5f5f8, SystemColors.WindowBrush);
        dockShell.BorderBrush = DockPaint("HabitLine", 0x42454e, 0xa4a9b2, SystemColors.WindowTextBrush);
        dockMenu!.Foreground = dockFold!.Foreground = DockInk;
        dockMascot!.Visibility = appearance.Mascot == "none" ? Visibility.Hidden : Visibility.Visible;
        dockMascot.Content = Character(false);
        foldedMascot!.Content = Character(true);
        PaintDockAdd();
    }

    private FrameworkElement Character(bool folded)
    {
        if (appearance.Mascot == "none")
        {
            var back = GlyphLabel("\uE70E", 18);
            back.Foreground = DockInk;
            return new Border { Background = DockTile, BorderBrush = DockLine, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Width = 32, Height = 23, Child = back };
        }
        if (appearance.Mascot == "star")
        {
            var star = new Viewbox { Width = folded ? 39 : 47, Height = folded ? 38 : 47, Stretch = Stretch.Uniform };
            var shape = new Polygon { Points = new PointCollection { new(20,2),new(25,13),new(38,15),new(29,24),
                new(31,37),new(20,30),new(9,37),new(11,24),new(2,15),new(15,13) }, Fill = Accent,
                Stroke = DockInk, StrokeThickness = 1.1, StrokeLineJoin = PenLineJoin.Round };
            star.Child = shape;
            return star;
        }
        var pig = new Image { Width = folded ? 55 : 64, Height = folded ? 44 : 55, Stretch = Stretch.Uniform,
            IsHitTestVisible = false };
        pig.SetResourceReference(Image.SourceProperty, "QuickLauncherRestingPig");
        return pig;
    }

    private void PaintDockAdd()
    {
        if (dockAdd == null) return;
        dockAdd.ClearValue(BorderBrushProperty);
        dockAdd.Background = Brushes.Transparent;
        var face = new Grid { Width = 43, Height = 43, IsHitTestVisible = false };
        face.Children.Add(new Rectangle { RadiusX = 11, RadiusY = 11, StrokeThickness = 1, Stroke = DockLine,
            Fill = Brushes.Transparent, StrokeDashArray = new DoubleCollection { 2.5, 2 } });
        var plus = GlyphLabel("\uE710", 16);
        plus.Foreground = Accent;
        face.Children.Add(plus);
        dockAdd.Content = face;
    }

    private void ReportRows()
    {
        var rows = Math.Clamp(state?.Groups.Count ?? 0, 1, 5);
        if (lastRows == rows || resizeHost == null) return;
        lastRows = rows;
        resizeHost(rows);
    }

    private void RenderDock()
    {
        if (dockList == null || dockScroll == null) return;
        var offset = dockScroll.VerticalOffset;
        dockList.Children.Clear();
        dockButtons.Clear();
        var at = new At(lifetime, state?.Revision ?? 0);
        if (state == null || state.Groups.Count == 0)
        {
            // Reserve a single slot at startup. A click or drop here works like the + slot below.
            var parent = new Grid { Height = SlotHeight };
            var empty = DockButton("QuickLauncherEmpty", "첫 바로가기 추가", 43, 43);
            var picture = GlyphLabel("\uE8FD", 20);
            picture.Foreground = DockLine;
            empty.Content = picture;
            empty.Click += (_, _) => { if (Position() is { } pos) ShowInput(pos, null); };
            WireDrop(empty, null);
            parent.Children.Add(empty);
            dockList.Children.Add(parent);
        }
        else foreach (var group in state.Groups) dockList.Children.Add(MakeDockSlot(at, group));
        dockScroll.ScrollToVerticalOffset(offset);
        ReportRows();
    }

    private GroupCard MakeDockSlot(At at, LauncherGroup group)
    {
        var tile = Identify(new GroupCard { IsDock = true, Tag = group.Id, Width = 76, Height = SlotHeight,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), SnapsToDevicePixels = true }, "QuickLauncherGroup-" + group.Id, group.Name);
        var grid = new Grid { Background = Brushes.Transparent };
        tile.Child = grid;
        var run = DockButton("QuickLauncherRun-" + group.Id, group.Name, 44, 44);
        var art = new Border { Width = 43, Height = 43, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
            Background = DockTile, BorderBrush = DockLine, Child = GroupPicture(group), IsHitTestVisible = false };
        run.Content = art;
        run.ToolTip = group.Name + (group.Items.Count == 0 ? " · 빈 그룹" : $" · {group.Items.Count}개 열기");
        AutomationProperties.SetHelpText(run, "Enter로 열기, F2로 편집, Delete로 삭제, Ctrl+위·아래로 순서를 변경합니다.");
        run.Click += (_, _) => { if (group.Items.Count == 0) ShowInput(at, group.Id); else _ = Run(at, group.Id, null); };
        run.PreviewKeyDown += (_, e) =>
        {
            if (busy || !Valid(at)) return;
            if (e.Key == Key.F2) { EditGroup(at, group); e.Handled = true; }
            else if (e.Key == Key.Delete) { ShowRemove(at, group, null); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Control)
            {
                BumpGroup(at, group.Id, e.Key == Key.Down);
                e.Handled = true;
            }
        };
        tile.PreviewMouseRightButtonUp += (_, e) => { if (Valid(at) && !busy) { e.Handled = true; EditGroup(at, group); } };
        var equivalent = MakeMenu(at, group);
        var editMenu = new MenuItem { Header = "그룹 편집…" };
        editMenu.Click += (_, _) => EditGroup(at, group);
        equivalent.Items.Insert(0, editMenu);
        tile.ContextMenu = equivalent;
        dockButtons[group.Id] = run;
        WireDrag(run, group.Id);
        grid.Children.Add(run);
        var edit = Side("QuickLauncherEdit-", "편집", "\uE70F", HorizontalAlignment.Left, () => EditGroup(at, group));
        var delete = Side("QuickLauncherDelete-", "삭제", "\uE711", HorizontalAlignment.Right, () => ShowRemove(at, group, null));
        Button Side(string id, string name, string symbol, HorizontalAlignment side, Action click)
        {
            var action = DockButton(id + group.Id, group.Name + " " + name, 16, 22);
            action.HorizontalAlignment = side;
            var mark = GlyphLabel(symbol, 10);
            mark.Foreground = DockInk;
            action.Content = new Border { Width = 16, Height = 20, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(5), Background = DockTile, BorderBrush = DockLine, BorderThickness = new Thickness(1), Child = mark };
            action.Click += (_, _) => { if (!busy && Valid(at)) click(); };
            grid.Children.Add(action);
            return action;
        }
        void Reveal()
        {
            var visible = tile.IsMouseOver || tile.IsKeyboardFocusWithin;
            foreach (var side in new[] { edit, delete })
            {
                side.Opacity = visible ? 1 : 0;
                side.IsHitTestVisible = visible;
                side.IsTabStop = visible;
            }
        }
        tile.MouseEnter += (_, _) => Reveal();
        tile.MouseLeave += (_, _) => Reveal();
        tile.IsKeyboardFocusWithinChanged += (_, _) => Reveal();
        Reveal();
        tile.BeforeGuide = EdgeLayer(false);
        tile.AfterGuide = EdgeLayer(true);
        Border EdgeLayer(bool after)
        {
            var location = after ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            var surface = Identify(new Grid { Height = DockEdge, VerticalAlignment = location, Background = Brushes.Transparent },
                "QuickLauncherInsert" + (after ? "After-" : "Before-") + group.Id, after ? "다음에 놓기" : "앞에 놓기");
            var line = Identify(new Border { Height = 2, Width = 53, CornerRadius = new CornerRadius(1), Background = Accent,
                Visibility = Visibility.Hidden, VerticalAlignment = location, IsHitTestVisible = false },
                "QuickLauncherGuide" + (after ? "After-" : "Before-") + group.Id, after ? "뒤 삽입선" : "앞 삽입선");
            surface.Children.Add(line);
            // Pointer hits go to the underlying tile. OLE chooses the edge from its local y coordinate.
            // A routed drop delivered directly to an edge uses the same fixed before/after operation.
            surface.IsHitTestVisible = false;
            grid.Children.Add(surface);
            WireDrop(surface, group.Id, tile, after);
            return line;
        }
        WireDrop(tile, group.Id, tile);
        return tile;
    }

    private FrameworkElement GroupPicture(LauncherGroup group)
    {
        if (group.Items.Count <= 1)
        {
            if (group.Items.Count == 1) return ItemPicture(group.Items[0], 29);
            var folder = GlyphLabel("\uE8B7", 21);
            folder.Foreground = Accent;
            return folder;
        }
        var mosaic = new UniformGrid { Rows = 2, Columns = 2, Width = 31, Height = 31 };
        foreach (var item in group.Items.Take(4)) mosaic.Children.Add(ItemPicture(item, 14));
        return mosaic;
    }

    private FrameworkElement ItemPicture(LauncherItem item, double size)
    {
        bool small = size < 20;
        string label = item.Action == "web" && Uri.TryCreate(item.Target, UriKind.Absolute, out var url)
            ? url.IdnHost.Split('.').FirstOrDefault(part => part != "www") ?? "" : "";
        Brush fill = item.Action switch
        {
            "folder" => ColorBrush(0xdbad62), "app" => ColorBrush(0x8f96d8),
            "web" => new[] { ColorBrush(0x69aaec), ColorBrush(0x83b1a6), ColorBrush(0xc18ba9), ColorBrush(0x9e92d4) }[
                label.Aggregate(0, (sum, letter) => (sum + letter) % 4)], _ => ColorBrush(0x8aafc7)
        };
        var ink = SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : ColorBrush(0x18202b);
        var glyph = string.IsNullOrEmpty(label) ? GlyphLabel(Glyph(item), size * .59) :
            new TextBlock { Text = label[..1].ToUpperInvariant(), FontFamily = new FontFamily("Segoe UI"), FontSize = size * .70,
                FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        glyph.Foreground = ink;
        var tile = new Border { Width = size, Height = size, Margin = new Thickness(small ? .5 : 0),
            CornerRadius = new CornerRadius(small ? 3 : 7), Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : fill, Child = glyph,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (item.Action == "app" && !SystemParameters.HighContrast)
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

    private void WireMove(Button handle)
    {
        Point? down = null;
        handle.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(this);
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

    private void DockNotice(string message, bool warning)
    {
        if (dockStatus == null || !IsVisible || dockFolded) return;
        dockStatus.Text = message;
        AutomationProperties.SetName(dockStatus, message);
        UIElementAutomationPeer.FromElement(dockStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        StopNotice();
        var text = Label(message, 12);
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxWidth = 240;
        text.Foreground = DockInk;
        notification = new Popup { PlacementTarget = dockShell, Placement = PlacementMode.Right, AllowsTransparency = true,
            IsHitTestVisible = false, Focusable = false, Child = new Border { Background = DockTile, BorderBrush = warning ? DockLine : Accent,
                CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 8, 4), Child = text } };
        notification.IsOpen = true;
        noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(warning ? 4 : 2) };
        noticeTimer.Tick += (_, _) => StopNotice();
        noticeTimer.Start();
    }

    private void StopNotice()
    {
        noticeTimer?.Stop();
        noticeTimer = null;
        if (notification != null) notification.IsOpen = false;
        notification = null;
    }
}
