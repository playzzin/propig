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
    private string? sheetGroup;
    private bool standaloneForm, sheetPositionQueued;
    private Border? sheetFrame;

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
            WindowStartupLocation = WindowStartupLocation.Manual, SnapsToDevicePixels = true
        };
        Identify(surface, "QuickLauncherManager", "그뚠 런처 옆창");
        ManagerWindow = surface;
        status.Text = ""; status.Visibility = Visibility.Collapsed;
        var frame = sheetFrame = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        var layers = new Grid();
        frame.Child = layers;
        layers.Children.Add(managerRoot);
        var close = Identify(new Button { Content = "×", FontSize = 15, Width = 23, Height = 23, Padding = new Thickness(0),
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
        body.Margin = new Thickness(11, 10, 11, 9);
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
        r["QrHover"] = r["GeuttunBrushAccentSoft"] = p.Hover;
        r["QrAccent"] = r["HabitMint"] = r["GeuttunBrushAccentBorder"] = p.Accent;
        r["QrOnAccent"] = p.Accent is SolidColorBrush solid &&
            (.299 * solid.Color.R + .587 * solid.Color.G + .114 * solid.Color.B) > 153 ? Brushes.Black : Brushes.White;
        if (SystemParameters.HighContrast) r["QrOnAccent"] = SystemColors.HighlightTextBrush;
    }

    private void LayoutSheet()
    {
        if (ManagerWindow is not {} window) return;
        bool showingForm = formFrame.Visibility == Visibility.Visible;
        drop.Visibility = !showingForm && sheetGroup == null ? Visibility.Visible : Visibility.Collapsed;
        if (catalogHeading != null) catalogHeading.Visibility = drop.Visibility;
        groups.Visibility = showingForm ? Visibility.Collapsed : Visibility.Visible;
        var desired = showingConfiguration ? 354 : showingForm ? 291 : sheetGroup == null ? 321 : 288;
        window.Width = desired * (managerRoot.LayoutTransform is ScaleTransform zoom ? zoom.ScaleX : 1);
        if (form.Children.OfType<TextBlock>().FirstOrDefault() is {} title) title.Margin = new Thickness(1, 1, 24, 8);
        QueueSheetPosition();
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
            var surfaceBounds = ProPigWindow.WidgetScreenBounds(surface);
            if (surfaceBounds.IsEmpty) return;
            FrameworkElement? anchor = (formGroup ?? sheetGroup) is {} id && dockButtons.TryGetValue(id, out var tile)
                ? tile : formFrame.Visibility == Visibility.Visible && standaloneForm ? DockEntryAnchor : dockMenu;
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

    private GroupCard FocusedGroup(At at, LauncherGroup group)
    {
        var card = Identify(new GroupCard { Tag = group.Id, AllowDrop = true, Background = Brushes.Transparent },
            "QuickLauncherGroup-" + group.Id, group.Name);
        var list = new StackPanel();
        card.Child = list;
        var header = new DockPanel { Margin = new Thickness(0, 0, 23, 6) };
        var menuButton = Command("⋯", "QuickLauncherMenu-" + group.Id, group.Name + " 더보기", () => { });
        menuButton.MinWidth = 26;
        menuButton.Margin = new(5, 0, 0, 0);
        var popup = MakeMenu(at, group);
        card.ContextMenu = popup;
        menuButton.ContextMenu = popup;
        menuButton.Click += (_, _) => { if (!busy && Valid(at)) { popup.PlacementTarget = menuButton; popup.Placement = PlacementMode.Bottom; popup.IsOpen = true; } };
        DockPanel.SetDock(menuButton, Dock.Right); header.Children.Add(menuButton);
        var name = Identify(new TextBox { Text = group.Name, MaxLength = GeuttunDeckTargets.LabelLimit,
            FontWeight = FontWeights.SemiBold, FontSize = 12, ToolTip = "실행 그룹 이름 · Enter로 저장" }, "QuickLauncherGroupName-" + group.Id, "실행 그룹 이름 편집");
        name.SetResourceReference(StyleProperty, "QuickSheetField");
        void Rename()
        {
            if (!Valid(at) || busy || name.Text.Trim() == group.Name) return;
            Save(at, () => store.Rename(at.Revision, group.Id, name.Text), "실행 그룹 이름을 변경했습니다.", group.Id);
        }
        name.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Rename(); }
            else if (e.Key == Key.Escape && name.Text != group.Name) { e.Handled = true; name.Text = group.Name; }
        };
        // Keep a deliberate save control for touch and keyboard users; changing focus alone saves nothing.
        var saveName = Command("✓", "QuickLauncherGroupNameSave-" + group.Id, "실행 그룹 이름 저장", Rename);
        saveName.MinWidth = 23; saveName.Visibility = Visibility.Collapsed;
        name.TextChanged += (_, _) => saveName.Visibility = name.Text == group.Name ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(saveName, Dock.Right); header.Children.Add(saveName); header.Children.Add(name);
        list.Children.Add(header);
        var info = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(1, 1, 0, 7) };
        var position = Identify(Label($"{group.Slot + 1}번 칸", 11, "QrOnAccent"), "QuickLauncherSlotLabel", "편집 중인 칸");
        position.FontWeight = FontWeights.SemiBold;
        var badge = new Border { Child = position, CornerRadius = new(5), Padding = new(6, 2, 6, 2), Margin = new(0, 0, 7, 0) };
        badge.SetResourceReference(Border.BackgroundProperty, "QrAccent");
        info.Children.Add(badge);
        info.Children.Add(Label(group.Items.Count > 0 ? $"바로가기 {group.Items.Count}개" : "빈 실행 그룹", 11, "HabitMuted"));
        list.Children.Add(info);
        for (int i = 0; i < group.Items.Count; i++) list.Children.Add(MakeMember(at, group, i));
        if (group.Items.Count == 0) list.Children.Add(Label("이곳에 파일이나 링크를 놓으세요.", 11, "HabitMuted"));
        var rule = new Border { Height = 1, Margin = new Thickness(1, 6, 1, 5) };
        rule.SetResourceReference(Border.BackgroundProperty, "QrEdge"); list.Children.Add(rule);
        var footer = new WrapPanel();
        var open = group.Items.Count > 1 ? "모두 열기" : "열기";
        var run = Command(open, "QuickLauncherRun-" + group.Id, group.Name + " " + open,
            () => { if (Valid(at)) _ = Run(at, group.Id, null); }, primary: true);
        run.MinWidth = 60;
        var append = Command("+ 추가", "QuickLauncherGroupAppend-" + group.Id, "이 그룹에 항목 추가", () => ShowInput(at, group.Id));
        groupButtons[group.Id] = group.Items.Count > 0 ? run : append;
        if (group.Items.Count > 0) AddTo(footer, run);
        AddTo(footer, append);
        if (group.Items.Count == 0) AddTo(footer, Command("칸 비우기…", "QuickLauncherClearEmpty-" + group.Id,
            "빈 실행 그룹을 삭제하고 칸 비우기", () => ShowRemove(at, group, null)));
        if (group.Items.Count >= 2) AddTo(footer, Command("그룹 풀기", "QuickLauncherSplit-" + group.Id, "그룹 풀기", () => ConfirmUngroup(at, group)));
        list.Children.Add(footer);
        if (group.Items.Count > 0)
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

    private void AddSkinMenu(ContextMenu options, string id, string label, string selected, (string Id,string Text)[] catalog,
        Func<string,LauncherAppearance> next)
    {
        var ticket=Position();
        bool CurrentChoice() => ticket is {} at && Valid(at) && !busy && !dockFolded;
        var main = Identify(new MenuItem(), id, label);
        var line = new DockPanel { LastChildFill = true, MinWidth = 178 };
        var tag = Label(label, 11, "HabitMuted"); tag.Width = 48; DockPanel.SetDock(tag, Dock.Left); line.Children.Add(tag);
        var preview = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        line.Children.Add(preview);
        main.Header = line;
        foreach (var choice in catalog)
        {
            bool chosen = choice.Id == selected;
            var option = Identify(new MenuItem { Header = choice.Text, IsCheckable = true, IsChecked = chosen },
                id + "-" + choice.Id, choice.Text);
            if (id == "QuickLauncherTint")
            {
                option.Icon = ColorDot(choice.Id, 12);
                var dot = ColorDot(choice.Id, 14);
                var chip = ChoiceChip(dot, choice.Id, choice.Text, chosen);
                preview.Children.Add(chip);
            }
            else if (id == "QuickLauncherTheme")
            {
                var shortLabel = choice.Id switch { "system" => "자동", "midnight" => "어둡게", _ => "밝게" };
                var chip = ChoiceChip(shortLabel, choice.Id, choice.Text, chosen);
                preview.Children.Add(chip);
            }
            else
            {
                if (QuickLauncherCompanion.Portrait(choice.Id) is {} portrait)
                {
                    option.Icon = new Image { Source = portrait, Width = 22, Height = 23 };
                    if (chosen) preview.Children.Add(new Image { Source = portrait, Width = 25, Height = 25, Margin = new Thickness(0,0,5,0) });
                }
                if (chosen) preview.Children.Add(Label(choice.Text, 12));
            }
            option.Click += (_, _) => { if (CurrentChoice()) SetAppearance(next(choice.Id)); };
            main.Items.Add(option);
        }
        AutomationProperties.SetHelpText(main, "현재 선택 " + (catalog.FirstOrDefault(c => c.Id == selected).Text ?? ""));
        options.Items.Add(main);

        Button ChoiceChip(object face, string value, string name, bool chosen)
        {
            var chip = Identify(new Button { Content = face, Padding = new Thickness(id == "QuickLauncherTint" ? 1 : 3, 1, id == "QuickLauncherTint" ? 1 : 3, 1),
                Margin = new Thickness(1, 0, 0, 0), FontSize = 10.5, Background = chosen ? Colors.Hover : Brushes.Transparent,
                BorderBrush = chosen ? Colors.Accent : Brushes.Transparent, BorderThickness = new Thickness(1),
                MinWidth = id == "QuickLauncherTint" ? 17 : 30, MinHeight = 21, Focusable = false, ToolTip = name },
                id + "Inline-" + value, name + (chosen ? " 선택됨" : ""));
            chip.SetResourceReference(StyleProperty, "WidgetManagerButton");
            chip.Click += (_, e) => { e.Handled = true; if (!CurrentChoice()) return; options.IsOpen = false; SetAppearance(next(value)); };
            return chip;
        }
        Border ColorDot(string value, double size) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = QuickLauncherSkins.Swatch(value), BorderBrush = Colors.SheetEdge, BorderThickness = new Thickness(1) };
    }

    private void DecorateLauncherMenu(ContextMenu popup)
    {
        var styles = StyleSheet();
        if (!popup.Resources.MergedDictionaries.Contains(styles)) popup.Resources.MergedDictionaries.Add(styles);
        PaintSheetResources(popup.Resources);
        popup.SetResourceReference(StyleProperty, "QuickSheetMenu");
        foreach (var node in popup.Items.OfType<MenuItem>()) StyleItem(node);
        static void StyleItem(MenuItem item)
        {
            item.SetResourceReference(StyleProperty, "QuickSheetMenuItem");
            if (item.HasItems)
            {
                item.RemoveHandler(Keyboard.KeyDownEvent, OpenLauncherSubmenu);
                item.AddHandler(Keyboard.KeyDownEvent, OpenLauncherSubmenu, true);
            }
            foreach (var child in item.Items.OfType<MenuItem>()) StyleItem(child);
        }
    }

    private static readonly KeyEventHandler OpenLauncherSubmenu = (sender, e) =>
    {
        if (sender is not MenuItem item || e.Key is not (Key.Right or Key.Enter or Key.Space) ||
            !ReferenceEquals(e.OriginalSource, item) || !item.IsEnabled) return;
        item.IsSubmenuOpen = true;
        e.Handled = true;
        item.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (item.IsSubmenuOpen && item.IsKeyboardFocused) item.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled && m.IsVisible)?.Focus();
        }));
    };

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
 <Style x:Key="QuickSheetMenu" TargetType="ContextMenu">
  <Setter Property="MinWidth" Value="242"/>
  <Setter Property="Foreground" Value="{DynamicResource QrInk}"/><Setter Property="FontSize" Value="12"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu">
   <Border CornerRadius="11" Background="{DynamicResource QrSheet}" BorderBrush="{DynamicResource QrEdge}" BorderThickness="1" Padding="5">
    <ScrollViewer MaxHeight="450" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto" CanContentScroll="True"><ItemsPresenter/></ScrollViewer>
   </Border></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style x:Key="QuickSheetMenuItem" TargetType="MenuItem">
  <Setter Property="Foreground" Value="{DynamicResource QrInk}"/><Setter Property="MinHeight" Value="25"/><Setter Property="FontSize" Value="12"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem">
   <Border x:Name="B" Background="Transparent" Padding="4,2" CornerRadius="5"><Grid>
    <Grid.ColumnDefinitions><ColumnDefinition Width="17"/><ColumnDefinition Width="*"/><ColumnDefinition Width="12"/></Grid.ColumnDefinitions>
    <ContentPresenter ContentSource="Icon" HorizontalAlignment="Center" VerticalAlignment="Center"/>
    <TextBlock x:Name="Tick" Text="✓" Foreground="{DynamicResource QrInk}" FontWeight="Bold" Visibility="Collapsed" HorizontalAlignment="Center" VerticalAlignment="Center"/>
    <ContentPresenter Grid.Column="1" Margin="2,0,4,0" ContentSource="Header" RecognizesAccessKey="True" VerticalAlignment="Center"/>
    <TextBlock Grid.Column="2" x:Name="Arrow" Text="›" Visibility="Collapsed" VerticalAlignment="Center" HorizontalAlignment="Right"/>
    <Popup x:Name="PART_Popup" Placement="Right" PlacementTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}" IsOpen="{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}" AllowsTransparency="True" Focusable="False">
     <Border Background="{DynamicResource QrSheet}" BorderBrush="{DynamicResource QrEdge}" MinWidth="104" CornerRadius="9" BorderThickness="1" Padding="4">
      <ScrollViewer MaxHeight="400" CanContentScroll="True" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto"><ItemsPresenter x:Name="ItemsPresenter" KeyboardNavigation.DirectionalNavigation="Cycle"/></ScrollViewer>
     </Border></Popup>
   </Grid></Border>
   <ControlTemplate.Triggers><Trigger Property="HasItems" Value="True"><Setter TargetName="Arrow" Property="Visibility" Value="Visible"/></Trigger>
    <Trigger Property="IsChecked" Value="True"><Setter TargetName="Tick" Property="Visibility" Value="Visible"/><Setter Property="FontWeight" Value="SemiBold"/></Trigger>
    <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="B" Property="Background" Value="{DynamicResource QrHover}"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter TargetName="B" Property="Opacity" Value=".52"/></Trigger>
   </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
 </Style>
</ResourceDictionary>
""";
}
