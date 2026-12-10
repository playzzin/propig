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
    private const double SlotHeight = 50, DockEdge = 8;
    private readonly Dictionary<string, Button> dockButtons = new(StringComparer.Ordinal);
    private LauncherAppearance appearance = new();
    private Grid? dockRoot, expandedDock, foldedDock;
    private StackPanel? dockBody;
    private Border? foldedShell;
    private QuickLauncherCompanion? openArt, foldedArt;
    private readonly Func<string,string,System.Windows.Media.Imaging.BitmapSource?>? readSkinImage;
    private Action<string>? shapeHost;
    private QuickLauncherPalette Colors { get; set; } = QuickLauncherSkins.Palette(new(), true, SystemParameters.HighContrast);
    private bool dockDark;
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

    internal void ConfigureDock(Action<bool> fold, Action move, Action settings, Action close, Action center, Action<int> rows, Action<string>? shape = null)
    {
        shapeHost = shape;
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
        foldedDock = new Grid { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
        dockRoot.Children.Add(expandedDock);
        dockRoot.Children.Add(foldedDock);
        dockShell = Shell();
        expandedDock.Children.Add(dockShell);
        dockBody = new StackPanel { Width = 58, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        expandedDock.Children.Add(dockBody);

        // This transparent handle covers just the overhang, never the cells beneath the paws.
        dockMascot = DockButton("QuickLauncherMascot", "런처 메뉴 · 캐릭터를 끌어 이동", 58, 34);
        dockMascot.VerticalAlignment = VerticalAlignment.Top;
        dockMascot.Click += (_, _) => ShowDockMenu();
        WireMove(dockMascot);
        expandedDock.Children.Add(dockMascot);

        dockMenu = DockButton("QuickLauncherDockMenu", "런처 메뉴", 44, 14);
        dockMenu.Margin = new Thickness(0,0,0,6);
        dockMenu.Click += (_, _) => ShowDockMenu();
        WireMove(dockMenu);
        dockBody.Children.Add(dockMenu);
        dockList = new StackPanel { Width = 58 };
        dockScroll = Identify(new ScrollViewer { Content = dockList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, CanContentScroll = false, MaxHeight = SlotHeight * 5,
            Focusable = false }, "QuickLauncherDockScroll", "저장한 바로가기");
        dockBody.Children.Add(dockScroll);
        dockAdd = DockButton("QuickLauncherDrop", "파일·폴더·웹 주소 추가", 44, 44);
        dockAdd.Click += (_, _) => { if (Position() is { } at) ShowInput(at, null); };
        dockBody.Children.Add(dockAdd);
        WireDrop(dockAdd, null);
        dockFold = DockButton("QuickLauncherDockFold", "런처 접기", 44, 16);
        dockFold.Margin = new Thickness(0,6,0,0);
        dockFold.Click += (_, _) => RequestFold(true);
        dockBody.Children.Add(dockFold);
        WireBackgroundMove(expandedDock);
        WireDrop(expandedDock, null);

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
        PaintDock();
        Loaded += DockLoaded;
        Unloaded += DockUnloaded;
        return dockRoot;
    }

    private static Border Shell() => new() { Width = 58, CornerRadius = new CornerRadius(14),
        Child = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) },
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = System.Windows.Media.Colors.Black,
            Opacity = .16, BlurRadius = 8, ShadowDepth = 2, Direction = 270 }, IsHitTestVisible = false };

    private static Button DockButton(string id, string name, double width, double height)
    {
        var button = Identify(new Button { Padding = new Thickness(0), Width = width, Height = height,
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
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        SystemParameters.StaticPropertyChanged += DockSystemChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= LauncherPreferenceChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += LauncherPreferenceChanged;
    }
    private void DockUnloaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= DockSystemChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= LauncherPreferenceChanged;
    }
    private void LauncherPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (appearance.Theme == "system" && (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color))
            Dispatcher.BeginInvoke(new Action(() => { if (!disposed && IsLoaded) { PaintDock(); RenderDock(); } }));
    }
    private void DetachDockEvents()
    {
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
        try { SetDockAppearance(store.ReadAppearance()); }
        catch (Exception error) when (Expected(error))
        {
            SetDockAppearance(new());
            Say("모양 설정을 읽을 수 없어 기본 모양을 표시합니다.", true);
        }
    }

    internal void SetDockAppearance(LauncherAppearance value)
    {
        if (appearance == value && dockShell != null) return;
        appearance = value;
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
        if (kind == "menu")
        {
            var dots = new Canvas { Width = 20, Height = 8, Opacity = .85 };
            foreach (var x in new[] { 4, 10, 16 })
            {
                var dot = new Ellipse { Width = 3.2, Height = 3.2, Fill = ink };
                Canvas.SetLeft(dot,x-1.6); Canvas.SetTop(dot,2.4); dots.Children.Add(dot);
            }
            return dots;
        }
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
        bool legacyPet = appearance.Mascot is "pig" or "star";
        dockMascot!.Content = legacyPet ? Character(false) : null;
        dockMascot.Visibility = appearance.Mascot == "none" ? Visibility.Collapsed : Visibility.Visible;
        dockShell.Background = foldedShell!.Background = Colors.Panel;
        ((Border)dockShell.Child).BorderBrush = ((Border)foldedShell.Child).BorderBrush = Colors.Ring;
        dockMenu!.Content = Mark("menu", Colors.Dim);
        dockFold!.Content = Mark("down", Colors.Dim);
        var handle = new Border { Width = 44, Height = 20, CornerRadius = new CornerRadius(8), Margin = new Thickness(0,0,0,7),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Background = DockTile, BorderBrush = DockLine, BorderThickness = new Thickness(1), Child = Mark("up", Colors.Dim) };
        foldedMascot!.Content = legacyPet ? Character(true) : handle;
        PaintDockAdd();
        ArrangeDockArt();
        shapeHost?.Invoke(appearance.Mascot);
    }

    private void ArrangeDockArt()
    {
        if (dockRoot == null || dockBody == null || foldedShell == null) return;
        var rows = Math.Clamp(state?.Groups.Count ?? 0, 0, 5);
        var open = ProPigWindow.LauncherInsets(appearance.Mascot,false);
        var folded = ProPigWindow.LauncherInsets(appearance.Mascot,true);
        var edge = dockFolded ? folded : open;
        dockRoot.Width = 74 + edge.Left + edge.Right;
        dockRoot.Height = (dockFolded ? 50 : 116 + 50 * rows) + edge.Top;
        dockShell!.Margin = new Thickness(8+open.Left,8+open.Top,0,0);
        dockShell.Height = 100 + 50 * rows;
        dockBody.Margin = new Thickness(8+open.Left,15+open.Top,0,0);
        dockMascot!.Height = open.Top;
        dockMascot.Width = 58 + open.Left + open.Right;
        dockMascot.Margin = new Thickness(0,8,0,0);
        foldedShell.Margin = new Thickness(8+folded.Left,8+folded.Top,0,0);
        foldedShell.Height = 34;
        foldedMascot!.Width = 58;
        foldedMascot.Height = 34+folded.Top;
        foldedMascot.HorizontalAlignment = HorizontalAlignment.Left;
        foldedMascot.VerticalAlignment = VerticalAlignment.Top;
        foldedMascot.Margin = new Thickness(8+folded.Left,8,0,0);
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
        var face = new Grid { Width = 44, Height = 44, IsHitTestVisible = false };
        face.Children.Add(new Rectangle { RadiusX = 11, RadiusY = 11, StrokeThickness = .8, Stroke = DockLine,
            Fill = Brushes.Transparent, StrokeDashArray = new DoubleCollection { 2, 2 } });
        var plus = Mark("plus", Colors.Dim);
        face.Children.Add(plus);
        dockAdd.Content = face;
    }

    private void ReportRows()
    {
        var rows = Math.Clamp(state?.Groups.Count ?? 0, 0, 5);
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
        if (state != null) foreach (var group in state.Groups) dockList.Children.Add(MakeDockSlot(at, group));
        ArrangeDockArt();
        dockScroll.ScrollToVerticalOffset(offset);
        ReportRows();
    }

    private GroupCard MakeDockSlot(At at, LauncherGroup group)
    {
        var tile = Identify(new GroupCard { IsDock = true, Tag = group.Id, Width = 58, Height = SlotHeight,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(11), SnapsToDevicePixels = true }, "QuickLauncherGroup-" + group.Id, group.Name);
        var grid = new Grid { Background = Brushes.Transparent };
        tile.Child = grid;
        var run = DockButton("QuickLauncherRun-" + group.Id, group.Name, 44, 44);
        run.VerticalAlignment = VerticalAlignment.Top;
        var art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(11), Background = DockTile,
            Child = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
                BorderBrush = DockLine, Child = GroupPicture(group) }, IsHitTestVisible = false };
        run.Content = art;
        run.MouseEnter += (_, _) => { art.Background = Colors.Hover; if (SystemParameters.ClientAreaAnimation) art.RenderTransform = new ScaleTransform(1.05,1.05,22,22); };
        run.MouseLeave += (_, _) => { art.Background = DockTile; art.RenderTransform = Transform.Identity; };
        run.ToolTip = group.Name + (group.Items.Count == 0 ? " · 빈 그룹" : $" · {group.Items.Count}개 열기");
        AutomationProperties.SetHelpText(run, "Enter로 열기, F2로 편집, Delete로 삭제, Ctrl+위·아래로 순서를 변경합니다.");
        run.Click += (_, _) => { if (group.Items.Count == 0) ShowInput(at, group.Id); else _ = Run(at, group.Id, null); };
        run.PreviewKeyDown += (_, e) =>
        {
            if (busy || !Valid(at)) return;
            if (e.Key == Key.F2) { EditGroup(at, group); e.Handled = true; }
            else if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                if (tile.ContextMenu != null) { tile.ContextMenu.PlacementTarget = run; tile.ContextMenu.IsOpen = true; }
                e.Handled = true;
            }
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
        DecorateLauncherMenu(equivalent);
        tile.ContextMenu = equivalent;
        dockButtons[group.Id] = run;
        WireDrag(run, group.Id);
        grid.Children.Add(run);
        var edit = Side("QuickLauncherEdit-", "편집", "\uE70F", HorizontalAlignment.Left, () => EditGroup(at, group));
        var delete = Side("QuickLauncherDelete-", "삭제", "\uE711", HorizontalAlignment.Right, () => ShowRemove(at, group, null));
        Button Side(string id, string name, string symbol, HorizontalAlignment side, Action click)
        {
            var action = DockButton(id + group.Id, group.Name + " " + name, 18, 18);
            action.HorizontalAlignment = side;
            action.VerticalAlignment = VerticalAlignment.Top;
            action.Margin = new Thickness(1,0,1,0);
            var mark = GlyphLabel(symbol, 9);
            mark.Foreground = Colors.SheetInk;
            action.Content = new Border { Width = 18, Height = 18, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(9), Background = Colors.Sheet, BorderBrush = Colors.SheetEdge, BorderThickness = new Thickness(1), Child = mark };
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
            var line = Identify(new Border { Height = 3, Width = 44, CornerRadius = new CornerRadius(1), Background = Accent,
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
            if (item.Action is "folder" or "web")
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
            IsHitTestVisible = false, Focusable = false, Child = new Border { Background = Colors.Sheet, BorderBrush = warning ? DockLine : Accent,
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
