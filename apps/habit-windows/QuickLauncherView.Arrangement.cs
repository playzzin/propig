using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private sealed class DockCellHost(int number) : Grid { internal int Number { get; } = number; }
    private QuickLauncherArrangement arrangement = QuickLauncherArrangement.Create("vertical",4);
    private Button? profilePrev, profileName, profileNext, pagePrev, pageNext;
    private TextBlock? pageLabel;
    private Border? profilePlate,pagePlate;
    private readonly Dictionary<int, Button> slotFocus = [];
    private string? shownProfile;
    // Keep the absolute slot across repeated zoom, monitor and KVM changes.
    // Rounding to the first item of each intermediate page would drift toward slot 1.
    private int pageAnchor;
    private int dockPage => pageAnchor / CountPerPage;
    private Size lastOpen, lastFold;
    private Size dockRoom = Size.Empty;
    private bool touchNavigation;
    private int CountPerPage { get; set; } = 4;

    internal void FitDockToScreen(Size naturalRoom, bool touch = false)
    {
        bool changed = touchNavigation != touch;
        touchNavigation = touch;
        dockRoom = naturalRoom;
        if (changed && ManagerWindow != null) LayoutSheet();
        if (!Live || !IsVisible || dockFolded || state == null ||
            !changed && QuickLauncherArrangement.VisibleCount(state, dockRoom, touch) == CountPerPage) return;
        drag = null;
        ClearHighlight();
        ResetPendingDial(WorkspaceReconnect.Settle);
        RenderDock();
        if (showingConfiguration && launcherTab == LauncherTab.Buttons && !profileActionPending && recordingDial == null)
            DrawConfiguration("", null, "QuickLauncherTab-Buttons");
    }
    private static int SlotUnder(DependencyObject? origin)
    {
        for(var node=origin; node != null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if(node is DockCellHost cell) return cell.Number;
        return -1;
    }

    private void BuildArrangementChrome()
    {
        // Keep one set of selectors as the layout switches between the strip, header and hub.
        var header = new Grid { Margin = new(5,5,5,4), MaxWidth = 244, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach(var w in new[]{24d,-1,24}) header.ColumnDefinitions.Add(new() { Width = w < 0 ? new(1,GridUnitType.Star) : new(w) });
        var footer = new Grid { Margin = new(4,1,4,2), MaxWidth = 130, HorizontalAlignment = HorizontalAlignment.Stretch };
        footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new());
        footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        void Add(Grid row, UIElement item,int col) { Grid.SetColumn(item,col); row.Children.Add(item); }
        Border Section(Grid section,int row,double cap)
        {
            var plate=new Border { HorizontalAlignment=HorizontalAlignment.Stretch, VerticalAlignment=VerticalAlignment.Center,
                MaxWidth=cap, Margin=new(2,0,2,0),CornerRadius=new(11),BorderThickness=new(1),Child=section };
            Grid.SetRow(plate,row);dockBody!.Children.Add(plate);return plate;
        }
        profilePlate=Section(header,0,248);pagePlate=Section(footer,2,187);
        profilePrev=DockButton("QuickLauncherProfilePrevious","이전 프로필 (Alt+←)",24,24);
        profileName=DockButton("QuickLauncherProfileName","프로필 전환",double.NaN,24);
        profileName.HorizontalAlignment = HorizontalAlignment.Stretch;
        profileNext=DockButton("QuickLauncherProfileNext","다음 프로필 (Alt+→)",24,24);
        profilePrev.Click+=(_,_)=>StepProfileFromDock(-1);
        profileNext.Click+=(_,_)=>StepProfileFromDock(1);
        profileName.Click += (_, _) =>
        {
            bool portrait=QuickLauncherArrangement.IsStrip(arrangement.Layout);
            if(!portrait || !LauncherActivity.Open(store.FilePath)) ShowLauncherConfiguration(portrait?LauncherTab.Character:LauncherTab.Profiles);
        };
        WireMove(profileName,()=>QuickLauncherArrangement.IsStrip(arrangement.Layout));
        Add(header,profilePrev,0); Add(header,profileName,1); Add(header,profileNext,2);
        WireDrop(profileName,null);

        pagePrev=DockButton("QuickLauncherPagePrevious","이전 버튼 페이지 (Page Up)",20,23);
        pageNext=DockButton("QuickLauncherPageNext","다음 버튼 페이지 (Page Down)",20,23);
        pagePrev.Click+=(_,_)=>ChangePage(-1,false); pageNext.Click+=(_,_)=>ChangePage(1,false);
        pagePrev.Visibility = pageNext.Visibility = Visibility.Collapsed;
        Add(footer, pagePrev, 0);
        Add(footer, pageNext, 2);
        pageLabel=Identify(new TextBlock { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center,
            FontFamily=new("Segoe UI Symbol"), FontSize=11, Cursor=Cursors.Hand, Background=Brushes.Transparent,
            Padding = new(3,4,3,4) },"QuickLauncherPageLabel","버튼 페이지");
        Point? start = null;
        pageLabel.MouseLeftButtonDown += (_, e) =>
        {
            if (PageCount() < 2 || busy || !Live || dockFolded) return;
            e.Handled = true;
            if (pageLabel.CaptureMouse()) start = e.GetPosition(pageLabel);
        };
        pageLabel.MouseLeftButtonUp += (_, e) =>
        {
            if (start is not { } origin) return;
            e.Handled = true;
            var end = e.GetPosition(pageLabel);
            pageLabel.ReleaseMouseCapture();
            int delta = PageGesture(origin.X, end.X, pageLabel.ActualWidth, PageCount(), dockPage);
            if (delta != 0) ChangePage(delta, false);
        };
        pageLabel.LostMouseCapture += (_, _) => start = null;
        Add(footer, pageLabel, 1);
        expandedDock!.PreviewKeyDown+=NavigationKeys;
        expandedDock.PreviewMouseWheel += (_, e) =>
        {
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.None)
            {
                pendingWheel = 0;
                return;
            }
            e.Handled = HandleDockWheel(e.Delta, dockList?.IsMouseOver == true);
        };
        expandedDock.MouseLeave += (_, _) => pendingWheel = 0;
        expandedDock.PreviewMouseDown+=(_,e)=>
        {
            if (e.ChangedButton==MouseButton.Middle && dockList?.IsMouseOver==true && appearance.UseWheel)
                e.Handled=PressWheel();
            else ClearKnobSelection();
        };
    }

    private void StepProfileFromDock(int delta)
    {
        if(Position()==null || dockFolded || (state?.Profiles.Count ?? 0)<2) return;
        StepLauncherProfile(delta);
    }

    private void TintArrangementChrome()
    {
        if(profilePrev==null || profileNext==null || pagePrev==null || pageNext==null) return;
        foreach(var (button,right) in new[] {(profilePrev,false),(profileNext,true),(pagePrev,false),(pageNext,true)})
        {
            var chevron = new System.Windows.Shapes.Path { Width=5, Height=8,Stretch=Stretch.Fill,
                Data=Geometry.Parse(right ? "M1 1 L5 5 1 9" : "M5 1 L1 5 5 9"),
                Stroke=ReferenceEquals(button,profilePrev)||ReferenceEquals(button,profileNext)?DockInk:Colors.Dim,
                StrokeThickness=1.3, StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round };
            button.Content=chevron;
        }
        pageLabel!.Foreground=Colors.Dim;
        if(profileName?.Content is TextBlock name) name.Foreground=DockInk;
    }

    private int? FirstFreeInView()
    {
        if(state==null) return null;
        int start=dockPage*CountPerPage;
        int visible=Math.Min(QuickLauncherStore.MaxGroups,PageCount()*CountPerPage);
        var used=state.Groups.Select(g=>g.Slot).ToHashSet();
        // Prefer gaps on existing pages. Moving to a new page waits for the first successful write.
        for(int i=0;i<visible;i++)
        {
            int slot=(start+i)%visible;
            if(!used.Contains(slot)) return slot;
        }
        return visible<QuickLauncherStore.MaxGroups?visible:null;
    }

    private void OpenFirstEmpty(At at)
    {
        if (state==null || !Valid(at)) return;
        int available=FirstFreeInView() ?? -1;
        if(available<0) { Say("24칸을 모두 사용하고 있습니다. 그룹에 추가하거나 빈칸을 만든 뒤 다시 시도하세요.",true); return; }
        BeginEmptySlot(at,available);
    }

    private int PageCount() => QuickLauncherArrangement.PagesFor(state, CountPerPage);

    // A bounded strip of dots keeps even a 24-page, one-button profile compact.
    private static int DotStart(int pages, int current) => Math.Clamp(current - 2, 0, Math.Max(0, pages - 5));
    internal static int PageGesture(double start, double end, double width, int pages, int current)
    {
        if (Math.Abs(end - start) >= 10) return end < start ? 1 : -1;
        if (end < 0 || end >= width || width <= 0 || pages < 2) return 0;
        return DotStart(pages, current) + (int)(end / width * Math.Min(pages, 5)) - current;
    }

    private bool ChangePage(int delta,bool refocus)
    {
        if(busy || dockFolded || !Live) return false;
        int page=Math.Clamp(dockPage+delta,0,PageCount()-1);
        if(page==dockPage) return false;
        ClearKnobSelection();
        int old=SlotUnder(Keyboard.FocusedElement as DependencyObject);
        int relative=old>=0 ? old%CountPerPage : 0;
        pageAnchor = page * CountPerPage;
        RenderDock();
        if((refocus||old>=0) && slotFocus.TryGetValue(page*CountPerPage+Math.Min(relative,slotFocus.Count-1),out var first)) first.Focus();
        // Only a deliberate page change becomes the next starting point. Automatic
        // reveals, keyboard focus recovery and display reflow stay local to this view.
        if (state is { } current && Live && shownProfile == current.ActiveProfileId)
        {
            var slot = dockPage * CountPerPage;
            rememberedPages[current.ActiveProfileId] = slot;
            try { store.SavePageStart(current, slot); }
            catch (Exception error) when (Expected(error))
            {
                Say("페이지를 열었어요. 다시 열 때 표시할 위치는 저장하지 못했어요.", true);
            }
        }
        return true;
    }

    private void RevealAbsolute(int slot)
    {
        if(!compact || slot<0 || slot>=QuickLauncherStore.MaxGroups) return;
        int previousPage = dockPage;
        pageAnchor = slot;
        if (dockPage != previousPage) RenderDock();
    }

    internal void RevealDockGroup(string? groupId)
    {
        if(state!=null && groupId!=null) RevealAbsolute(QuickLauncherStore.SlotOf(state,groupId));
    }

    private void NavigationKeys(object sender,KeyEventArgs e)
    {
        if(busy || dockFolded || DockInputBlocked || !Live || e.Handled || e.Key==Key.ImeProcessed) return;
        // Held Enter must not re-open a previous focus target after a dial press.
        if (e.IsRepeat && e.Key is Key.Enter or Key.Space) { e.Handled = true; return; }
        if (knobGroup!=null && e.Key is Key.Escape or Key.Enter)
        {
            if (e.Key == Key.Escape) ClearKnobSelection();
            else if (!e.IsRepeat && Keyboard.Modifiers == ModifierKeys.None)
                HandleDial(0, wheel: wheelSelected);
            e.Handled=true;
            return;
        }
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Tab or Key.Home or Key.End
            or Key.PageUp or Key.PageDown or Key.F2 or Key.Delete or Key.Space or Key.Apps)
            ClearKnobSelection();
        if(Keyboard.Modifiers==ModifierKeys.Alt && (key is Key.Left or Key.Right))
        { if((state?.Profiles.Count ?? 0)>1) { StepProfileFromDock(key==Key.Left ? -1 : 1); e.Handled=true; } return; }
        if(Keyboard.Modifiers!=ModifierKeys.None) return;
        if(key is Key.PageUp or Key.PageDown) { e.Handled=ChangePage(key==Key.PageUp?-1:1,true); return; }
    }

    private void AttachSlotKeys(Button button,int slot)
    {
        LauncherSlotShortcuts.Attach(button, () => editingLayout);
        KeyboardNavigation.SetDirectionalNavigation(button,KeyboardNavigationMode.Contained);
        button.PreviewKeyDown+=(_,e)=>
        {
            if(e.Handled || busy || dockFolded || !Live) return;
            if (e.Key == Key.ImeProcessed && Keyboard.Modifiers == ModifierKeys.Control && button.IsKeyboardFocused &&
                e.ImeProcessedKey is Key.C or Key.V or Key.X)
            {
                e.Handled = HandleTransferKey(e.ImeProcessedKey, button, e.IsRepeat);
                return;
            }
            if (Keyboard.Modifiers!=ModifierKeys.None) return;
            if (!editingLayout && e.Key == Key.Escape && clip?.Button is { Move: true })
            {
                e.Handled = true;
                clip = null;
                PaintCutMark();
                Say("이동을 취소했어요.");
                return;
            }
            int first=dockPage*CountPerPage;
            int dest;
            if(e.Key==Key.Home) dest=first;
            else if(e.Key==Key.End) dest=first+slotFocus.Count-1;
            else
            {
                Vector direction=e.Key switch { Key.Up=>new(0,-1),Key.Down=>new(0,1),Key.Left=>new(-1,0),Key.Right=>new(1,0),_=>new() };
                if(direction.LengthSquared==0) return;
                int next=arrangement.Neighbour(slot-first,direction);
                if(next<0) return;
                dest=first+next;
            }
            if(slotFocus.TryGetValue(dest,out var target)) {target.Focus();e.Handled=true;}
        };
    }

    private void RefreshNavigationAvailability()
    {
        if(profileName==null || profilePrev==null || profileNext==null || pagePrev==null || pageNext==null) return;
        bool ready=state!=null && !busy && !dockFolded;
        bool several=(state?.Profiles.Count ?? 0)>1;
        profileName.IsEnabled=ready;
        if (dockMascot != null) dockMascot.IsEnabled=ready;
        profilePrev.IsEnabled=profileNext.IsEnabled=ready&&several;
        pagePrev.IsEnabled=ready&&dockPage>0;
        pageNext.IsEnabled=ready&&dockPage+1<PageCount();
    }
    private void ReportRows()
    {
        if(resizeHost==null || lastRows==CountPerPage) return;
        lastRows=CountPerPage; resizeHost(CountPerPage);
    }

    private void ArrangeDockArt()
    {
        if(dockRoot==null || dockBody==null || foldedShell==null) return;
        var layout=state?.Layout ?? (readAttempted ? "square" : "vertical");
        bool multipleProfiles=(state?.Profiles.Count ?? 0)>1, overflow=PageCount()>1;
        var open=QuickLauncherArrangement.Desired(layout,CountPerPage,appearance.Mascot,false,multipleProfiles,overflow,touchNavigation);
        var folded=QuickLauncherArrangement.Desired(layout,CountPerPage,appearance.Mascot,true);
        bool shaped = layout is "honeycomb" or "radial";
        var oi=QuickLauncherArrangement.OpenInsets(layout,appearance.Mascot,touchNavigation);
        var fi=QuickLauncherCompanion.Insets(appearance.Mascot,true);
        double x=8+oi.Left, y=8+oi.Top;
        var natural=dockFolded ? folded : open;
        dockRoot.Width=natural.Width; dockRoot.Height=natural.Height;
        if(QuickLauncherArrangement.IsStrip(layout))
        {
            LayOutStrip(layout=="horizontal",open,multipleProfiles,overflow);
            ReportExtent(open,folded);
            return;
        }
        RestorePanelChrome();
        // Preserve the swipeable dots in the middle. The edge buttons provide
        // generous touch targets without changing the compact desktop footer.
        bool pageButtons = touchNavigation && overflow;
        pagePrev!.Visibility = pageNext!.Visibility = pageButtons ? Visibility.Visible : Visibility.Collapsed;
        const double target = QuickLauncherArrangement.PanelTarget;
        pagePrev.Width = pageNext.Width = pagePrev.Height = pageNext.Height = pageButtons ? target : 34;
        ((Grid)pagePlate!.Child).MaxWidth = pageButtons ? 162 : 130;
        ((Grid)pagePlate!.Child).Margin = pageButtons ? new Thickness(0, 1, 0, 1) : new Thickness(4, 1, 4, 2);
        pageLabel!.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        var headerHeight = arrangement.ProfileHeight(multipleProfiles, touchNavigation);
        dockBody.RowDefinitions[0].Height = new(headerHeight);
        profilePlate!.Visibility = multipleProfiles ? Visibility.Visible : Visibility.Collapsed;
        var headerGrid = (Grid)profilePlate.Child;
        var hub = arrangement.HasHubProfile;
        // On a ring a single full-width profile picker avoids aiming at three
        // overlapping controls inside the hub. Alt+Left/Right remain available.
        bool picker = hub && touchNavigation;
        bool arrows = multipleProfiles && !picker;
        profilePrev!.Visibility = profileNext!.Visibility = arrows ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRow(profilePlate, hub ? 1 : 0);
        Panel.SetZIndex(profilePlate, 1);
        profilePlate.Width = hub ? QuickLauncherArrangement.HubProfileWidth : double.NaN;
        profilePlate.Height = picker ? target + 2 : hub ? QuickLauncherArrangement.HubProfileHeight : double.NaN;
        profilePlate.Margin = hub ? new Thickness(0, picker ? target + 2 : 2 * arrangement.ProfileOffset, 0, 0) : new Thickness(2,0,2,0);
        profilePlate.HorizontalAlignment = hub ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        profilePlate.CornerRadius = new(hub ? 12 : 11);
        // The hub already has a 24 DIP face. Let the buttons reach its thin outline.
        headerGrid.Margin = hub && !touchNavigation ? new Thickness(-1)
            : hub || touchNavigation ? new Thickness(0) : new Thickness(5,5,5,4);
        // In the square dock the border is transparent. Give those pixels to
        // the hit target when fitting the dock to a short, high-DPI display.
        profilePlate.BorderThickness = touchNavigation && !hub ? new Thickness(0) : new Thickness(1);
        profilePrev.Height = profileNext.Height = profileName!.Height = touchNavigation ? target : 24;
        profilePrev.Width = profileNext.Width = touchNavigation ? target : 24;
        headerGrid.ColumnDefinitions[0].Width = headerGrid.ColumnDefinitions[2].Width = new(arrows ? profilePrev.Width : 0);
        dockBody.RowDefinitions[2].Height = new(arrangement.BottomHeight(overflow, touchNavigation));
        pagePlate!.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        pagePlate.HorizontalAlignment = HorizontalAlignment.Center;
        // Keep the bounds of the shell alive for accessible status popups in every arrangement.
        dockShell!.Background=shaped?Brushes.Transparent:Colors.Panel;
        ((Border)dockShell.Child).BorderBrush=shaped?Brushes.Transparent:Colors.Ring;
        // Keep the selector distinct from the portrait without adding another floating bar.
        foreach(var plate in new[]{profilePlate,pagePlate})
            if(plate!=null) { plate.Background=shaped?Colors.Panel:Brushes.Transparent;
                plate.BorderBrush=shaped?Colors.Ring:Brushes.Transparent; }
        if(hub) { profilePlate.Background=Colors.Slot; profilePlate.BorderBrush=Colors.Edge; }
        dockShell.Width=dockBody.Width=arrangement.PanelWidth(touchNavigation);
        dockShell.Height=dockBody.Height=arrangement.ShellHeight(multipleProfiles,overflow,touchNavigation);
        dockShell.Margin=dockBody.Margin=new(x,y,0,0);
        if(shaped)
        {
            if(openArt!=null) openArt.Front.Visibility=openArt.Back.Visibility=Visibility.Collapsed;
            var size=picker ? target : touchNavigation ? Math.Max(target, arrangement.HubDiameter) : arrangement.HubDiameter;
            dockMascot!.Visibility=Visibility.Visible;
            dockMascot.Width=dockMascot.Height=size;
            dockMascot.Margin=new(0,y+headerHeight+(arrangement.Size.Height-size)/2+(picker ? -(target + 2) / 2 : arrangement.PortraitOffset),0,0);
            dockMascot.Clip=new EllipseGeometry(new Point(size/2,size/2),size/2,size/2);
            dockMascot.Content=CenterControl(size);
        }
        else
        {
            bool hasArt = QuickLauncherCompanion.Supports(appearance.Mascot);
            dockMascot!.Clip=null;
            dockMascot.Height=oi.Top; dockMascot.Margin=new(0,8,0,0);
            dockMascot.Width=hasArt ? 65 : oi.Top;
            if (hasArt)
            {
                var surface = new Grid { Width=dockMascot.Width, Height=dockMascot.Height, IsHitTestVisible=false };
                surface.Children.Add(SettingsBadge(16, new(0,0,0,3)));
                dockMascot.Content=surface;
            }
            else dockMascot.Content=CenterControl(oi.Top);
        }
        foldedShell.Width=58; foldedShell.Height=34;
        foldedShell.Margin=new(8+fi.Left,8+fi.Top,0,0);
        foldedMascot!.Width=58; foldedMascot.Height=34+fi.Top;
        foldedMascot.HorizontalAlignment=HorizontalAlignment.Center; foldedMascot.VerticalAlignment=VerticalAlignment.Top;
        foldedMascot.Margin=new(0,8,0,0);
        foreach(var art in new[]{openArt,foldedArt})
        {
            if(art==null) continue;
            foreach(var canvas in new[]{art.Back,art.Front})
            { canvas.Width=74; canvas.HorizontalAlignment=HorizontalAlignment.Center; canvas.VerticalAlignment=VerticalAlignment.Stretch; }
        }
        ReportExtent(open,folded);
    }

    private Grid CenterControl(double size)
    {
        var face=new Grid { Width=size,Height=size,IsHitTestVisible=false };
        var rim=new Ellipse {Fill=Colors.Slot,Stroke=Colors.Ring,StrokeThickness=1.2};
        face.Children.Add(rim);
        var portrait=QuickLauncherCompanion.Supports(appearance.Mascot)
            ? (readSkinImage==null ? QuickLauncherCompanion.Portrait(appearance.Mascot) : readSkinImage(appearance.Mascot,"portrait"))
            : null;
        if(portrait!=null)
        {
            var image=new Image { Source=portrait,Stretch=Stretch.Uniform,Width=size*.88,Height=size*.84,Margin=new(0,0,0,size*.08) };
            hubPortrait = image;
            AutomationProperties.SetAutomationId(image,"QuickLauncherHub-"+appearance.Mascot);
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            face.Children.Add(image);
        }
        if(portrait==null)
        {
            var gear=GlyphLabel("\uE713",size*.46);
            gear.Foreground=DockInk;
            face.Children.Add(gear);
        }
        else face.Children.Add(SettingsBadge(16, new(0,0,size*.09,size*.08)));
        rim.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding(nameof(Button.IsMouseOver))
            {Source=dockMascot,Converter=new HubBrush(Colors.Ring,Accent)});
        return face;
    }

    private sealed class HubBrush(Brush normal,Brush active) : System.Windows.Data.IValueConverter
    {
        public object Convert(object value,Type type,object parameter,System.Globalization.CultureInfo culture) => value is true ? active : normal;
        public object ConvertBack(object value,Type type,object parameter,System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    private void ReportExtent(Size open,Size folded)
    {
        // Before the first read the view only has a placeholder four-key strip.
        // The host may already know the real profile and be restoring its zoom.
        // Reading the saved colours can paint once with the preceding layout.
        // Wait for RenderDock to bind the actual profile and its visible rows.
        if (!readAttempted || state != null && (shownProfile != state.ActiveProfileId ||
            arrangement.Layout != state.Layout || CountPerPage != QuickLauncherArrangement.VisibleCount(state, dockRoom, touchNavigation))) return;
        if (Window.GetWindow(this) is ProPigWindow { HasLauncherDock: true } owner)
            owner.ReportLauncherContent(state == null, open);
        if(extentHost!=null && (lastOpen!=open||lastFold!=folded))
        {
            lastOpen=open; lastFold=folded; extentHost(open,folded);
        }
    }

    private void RenderDock()
    {
        if(dockList==null || profileName==null) return;
        // A rebuild replaces the focused Button. Keep the logical shortcut,
        // including when undo/redo takes it back to a different page.
        var focused = !busy && ManagerWindow == null && dockList.IsKeyboardFocusWithin
            ? Keyboard.FocusedElement as DependencyObject : null;
        int focusedSlot = SlotUnder(focused);
        var focusedGroup = focusedSlot >= 0 && focused != null ? CardUnder(focused) : null;
        ClearKnobSelection();
        SyncKnob();
        RefreshAppSwitch();
        vacantPaint.Clear();
        ClearHighlight();
        // Reserve a square panel for recovery. A failed read must not leave
        // the only two recovery actions squeezed into a narrow strip.
        bool recovery = state == null && readAttempted;
        CountPerPage = recovery ? 9 : QuickLauncherArrangement.VisibleCount(state, dockRoom, touchNavigation);
        int per=CountPerPage;
        if(shownProfile!=state?.ActiveProfileId)
        {
            if(shownProfile!=null && state?.Profiles.Any(p=>p.Id==shownProfile)==true)
                rememberedPages[shownProfile] = pageAnchor;
            shownProfile=state?.ActiveProfileId;
            pageAnchor = shownProfile == null ? 0 : rememberedPages.GetValueOrDefault(shownProfile);
        }
        if (dockPage >= PageCount()) pageAnchor = (PageCount() - 1) * per;
        arrangement=QuickLauncherArrangement.Create(recovery ? "square" : state?.Layout,per,(state?.Profiles.Count ?? 0)>1,touchNavigation);
        dockList.Width=arrangement.Size.Width; dockList.Height=arrangement.Size.Height;
        dockList.Children.Clear(); dockButtons.Clear(); slotFocus.Clear();
        var at = VisibleStamp();
        string name=state?.Profiles.FirstOrDefault(p=>p.Id==state.ActiveProfileId)?.Name ?? "기본";
        var caption=new TextBlock { Text=name, Foreground=DockInk, FontSize=11,FontWeight=FontWeights.SemiBold,
            TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center };
        if (!QuickLauncherArrangement.IsStrip(arrangement.Layout))
        {
            profileName.Content = touchNavigation && arrangement.HasHubProfile ? ProfilePickerFace(caption) : caption;
            profileName.ToolTip = name + " · 프로필 전환 및 관리";
            AutomationProperties.SetName(profileName, name + " 프로필 · 프로필 전환 및 관리");
            AutomationProperties.SetHelpText(profileName, "프로필 전환 및 관리");
            AutomationProperties.SetItemStatus(profileName, "");
            profileName.Background = Brushes.Transparent;
        }
        RefreshNavigationAvailability();
        int pages=PageCount();
        var dots = string.Concat(Enumerable.Range(DotStart(pages, dockPage), Math.Min(pages, 5))
            .Select(p => p == dockPage ? "●" : "○"));
        pageLabel!.TextAlignment = TextAlignment.Center;
        pageLabel.Text = touchNavigation && pages > 1 ? $"{dockPage + 1} / {pages}\n{dots}" : dots;
        pageLabel.ToolTip = $"{dockPage+1} / {pages} · 점을 누르거나 좌우로 끌어 넘기세요. 휠과 Page Up·Down도 쓸 수 있어요.";
        AutomationProperties.SetName(pageLabel,$"버튼 페이지 {dockPage+1}/{pages}");
        AutomationProperties.SetHelpText(dockList,$"{arrangement.Layout} 배치, {per}칸. 방향키로 이동하고 Page Up·Down으로 페이지를 전환합니다.");
        DrawArrangementSurface();
        if (recovery) DrawRecoveryPanel(dockList, arrangement.Size);
        for (int i = 0; state != null && i < per; i++)
        {
            var slot=dockPage*per+i;
            if(slot>=QuickLauncherStore.MaxGroups) break;
            var cell=arrangement.Slots[i];
            var host=Identify(new DockCellHost(slot) {Width=cell.Bounds.Width,Height=cell.Bounds.Height,Clip=cell.Face()},
                "QuickLauncherSlot-"+(slot+1),$"{slot+1}번 버튼 칸");
            Canvas.SetLeft(host,cell.Bounds.X); Canvas.SetTop(host,cell.Bounds.Y);
            var group=state.Groups.FirstOrDefault(g=>g.Slot==slot);
            if(group!=null) {host.Children.Add(MakeDockSlot(at,group,cell,slot));slotFocus[slot]=dockButtons[group.Id];}
            else {var empty=EmptySlot(at,slot,cell);host.Children.Add(empty);slotFocus[slot]=empty;}
            dockList.Children.Add(host);
        }
        PaintCutMark();
        ArrangeDockArt(); PaintLayoutMode(); ReportRows();
        if (focusedSlot >= 0 && !dockFolded && !DockInputBlocked && ManagerWindow == null &&
            Window.GetWindow(this)?.IsActive == true)
        {
            Button? replacement = focusedGroup != null ? dockButtons.GetValueOrDefault(focusedGroup) : null;
            replacement ??= slotFocus.GetValueOrDefault(focusedSlot) ?? slotFocus.Values.FirstOrDefault();
            replacement?.Focus();
        }
    }

    private DockPanel ProfilePickerFace(TextBlock label)
    {
        var panel = new DockPanel { Margin = new Thickness(3, 0, 3, 0), IsHitTestVisible = false };
        var more = GlyphLabel("\uE70D", 10);
        more.Foreground = DockInk;
        more.Margin = new Thickness(3, 0, 0, 0);
        DockPanel.SetDock(more, Dock.Right);
        panel.Children.Add(more);
        panel.Children.Add(label);
        return panel;
    }

    private void DrawArrangementSurface()
    {
        if(dockList==null) return;
        if(arrangement.Layout=="radial")
        {
            var diameter=arrangement.Size.Width;
            var plate=Identify(new Ellipse { Width=diameter-2,Height=diameter-2, Fill=Colors.Panel,
                Stroke=Colors.Ring,StrokeThickness=1.2,IsHitTestVisible=false },"QuickLauncherRadialPlate","원형 버튼판");
            Canvas.SetLeft(plate,1);Canvas.SetTop(plate,1);dockList.Children.Add(plate);
            if(arrangement.Slots.Count<2) return;
            var c=new Point(diameter/2,diameter/2);
            var r=(arrangement.Slots[0].Center-c).Length;
            var orbit=Identify(new Ellipse {Width=2*r,Height=2*r,Stroke=DockLine,StrokeDashArray=[2,3.3],
                StrokeThickness=1.15,IsHitTestVisible=false},"QuickLauncherRadialOrbit","버튼 위치를 잇는 고리");
            Canvas.SetLeft(orbit,c.X-r);Canvas.SetTop(orbit,c.Y-r);dockList.Children.Add(orbit);
        }
        else if(arrangement.Layout=="honeycomb")
        {
            // Fill the space behind the portrait so the desktop never shows through its rim.
            var center = new Point(arrangement.Size.Width / 2, arrangement.Size.Height / 2);
            Geometry cluster = touchNavigation && arrangement.HasHubProfile
                ? new RectangleGeometry(new Rect(center.X - 53, center.Y - 62, 106, 124), 23, 23)
                : new EllipseGeometry(center, arrangement.HasHubProfile ? 55 : 29, arrangement.HasHubProfile ? 53 : 29);
            foreach(var cell in arrangement.Slots)
            {
                var hex=cell.Face().Clone();
                var m=Matrix.Identity;m.ScaleAt(1.135,1.135,cell.Bounds.Width/2,cell.Bounds.Height/2);
                m.Translate(cell.Bounds.X,cell.Bounds.Y);hex.Transform=new MatrixTransform(m);
                cluster=Geometry.Combine(cluster,hex,GeometryCombineMode.Union,null);
            }
            cluster.Freeze();
            var plate=Identify(new System.Windows.Shapes.Path {Data=cluster,Fill=Colors.Panel,Stroke=Colors.Ring,
                StrokeThickness=1.2,StrokeLineJoin=PenLineJoin.Round,IsHitTestVisible=false},
                "QuickLauncherHoneycombPlate","육각 버튼판");
            dockList.Children.Add(plate);
        }
    }
    private System.Windows.Shapes.Path CellSurface(QuickLauncherArrangement.Cell cell,bool empty)
    {
        var surface = new System.Windows.Shapes.Path { Data=cell.Face(.9), Fill=empty?Brushes.Transparent:DockTile, Stroke=DockLine,
            StrokeThickness=empty?1.15:1, Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Top, IsHitTestVisible=false };
        if(empty) surface.StrokeDashArray=[2.2,2.1];
        return surface;
    }

    private void AddFaceFocus(Button button,Grid content,QuickLauncherArrangement.Cell cell)
    {
        var focus=new System.Windows.Shapes.Path { Data=cell.Face(2),Fill=null,Stroke=SystemColors.HighlightBrush,
            StrokeThickness=2,Visibility=Visibility.Hidden,IsHitTestVisible=false };
        content.Children.Add(focus);
        button.IsKeyboardFocusedChanged+=(_,_)=>focus.Visibility=button.IsKeyboardFocused?Visibility.Visible:Visibility.Hidden;
    }
    private readonly Dictionary<string,int> rememberedPages = new();
    private readonly List<Action> vacantPaint = [];
    private Button EmptySlot(At at,int absolute,QuickLauncherArrangement.Cell cell)
    {
        var text=$"{absolute+1}번 빈칸 · 클릭하거나 파일·폴더·웹 주소 놓기";
        var button=DockButton("QuickLauncherEmpty-"+(absolute+1),text,cell.Bounds.Width,cell.Bounds.Height,pressFeedback:true);
        var content=new Grid {Width=cell.Bounds.Width,Height=cell.Bounds.Height,IsHitTestVisible=false};
        var face=CellSurface(cell,true);content.Children.Add(face);
        var plus=Mark("plus",Colors.Dim);content.Children.Add(plus);
        bool first = state?.Groups.Count==0 && absolute==FirstFreeInView() && !editingLayout && showDropHint;
        var hint = new TextBlock { Text = "파일·링크\n놓기", FontSize = 10, Foreground = DockInk, TextAlignment=TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if(first)
        {
            var fit = new Viewbox { Child=hint, StretchDirection=StretchDirection.DownOnly,
                Width=cell.Bounds.Width*(cell.Hex || cell.Round ? .73 : .91), Height=cell.Bounds.Height*.78 };
            content.Children.Add(fit);
        }
        AddFaceFocus(button,content,cell); button.Content=content;
        if (!editingLayout) button.ToolTip = text + "\n" + LauncherSlotShortcuts.VacancyHint;
        AutomationProperties.SetHelpText(button,"Enter로 바로가기를 등록합니다. " + LauncherSlotShortcuts.VacancyHint);
        if(editingLayout && moveSource!=null)
        {
            AutomationProperties.SetName(button,$"{absolute+1}번 빈칸에 선택한 바로가기 놓기");
            button.ToolTip=$"선택한 바로가기를 {absolute+1}번 칸에 놓기";
        }
        PositionDockHint(button);
        bool ActiveSlot() => !busy && !dockFolded && !DockInputBlocked && Valid(at) && slotFocus.GetValueOrDefault(absolute) == button;
        button.Click+=(_,_)=>{if(ActiveSlot() && !PlaceSelectionInVacancy(at,absolute)) BeginEmptySlot(at,absolute);};
        button.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!ActiveSlot()) return;
            if (moveSource == null) BeginEmptySlot(at, absolute);
            else ShowDockMenu(atPointer: true);
        };
        void Paint()
        {
            bool over=button.IsMouseOver||button.IsKeyboardFocused||ReferenceEquals(highlighted,button);
            bool show=over||editingLayout||highlighted!=null||SystemParameters.HighContrast;
            // A fully transparent pixel on a layered window can pass Explorer's drag through to the desktop.
            face.Fill = over ? Colors.Hover : Colors.Slot;
            face.Opacity=show||first?1:.38;
            plus.Opacity=first?0:show?1:.25;
        }
        vacantPaint.Add(Paint);Paint();
        button.MouseEnter+=(_,_)=>Paint();button.MouseLeave+=(_,_)=>Paint();
        button.GotKeyboardFocus+=(_,_)=>Paint();button.LostKeyboardFocus+=(_,_)=>Paint();
        AttachSlotKeys(button,absolute); WireDrop(button,null,emptySlot:absolute,observed:at);
        return button;
    }

    private Border ArrangementGuide(QuickLauncherArrangement.Cell cell,bool after)
    {
        var v=cell.Advance;
        var dist=cell.HalfSpan-5;
        int sign=after?1:-1;
        var g=new Border { Width=Math.Min(23,cell.Bounds.Width*.47), Height=3, CornerRadius=new(1.5),Background=Accent,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Visibility=Visibility.Hidden, IsHitTestVisible=false,RenderTransformOrigin=new(.5,.5) };
        var trans=new TransformGroup();
        trans.Children.Add(new RotateTransform(Math.Atan2(v.Y,v.X)*180/Math.PI+90));
        trans.Children.Add(new TranslateTransform(sign*dist*v.X,sign*dist*v.Y));
        g.RenderTransform=trans; return g;
    }
}
