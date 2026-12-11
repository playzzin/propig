using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private Canvas? stripLane;
    private Border? stripStartLine, stripEndLine;
    private FrameworkElement? panelFoldHandle, stripProfileFace, stripFoldFace;
    private string? stripPose;
    private Brush? stripInk;
    private bool stripActive;
    private int? entrySlot;
    private Button? DockEntryAnchor
    {
        get
        {
            if(!QuickLauncherArrangement.IsStrip(arrangement.Layout)) return dockAdd;
            if(entrySlot is {} selected && slotFocus.TryGetValue(selected,out var exact) && state?.Groups.All(g=>g.Slot!=selected)==true) return exact;
            if(FirstFreeInView() is {} first && slotFocus.TryGetValue(first,out var vacancy)) return vacancy;
            return profileName;
        }
    }
    private void BeginEmptySlot(At at,int slot)
    {
        if(busy || !Valid(at)) return;
        entrySlot=slot;
        ShowInput(at,null,slot);
    }

    // These are the actual panel buttons. Reparenting keeps focus/automation IDs, drag targets
    // and settings commands identical when the user switches between a strip and a two-dimensional layout.
    private static void ParentIn(FrameworkElement control, Panel panel)
    {
        if (ReferenceEquals(control.Parent,panel)) return;
        if (control.Parent is Panel old) old.Children.Remove(control);
        panel.Children.Add(control);
    }

    private void EnterStrip()
    {
        if(stripActive) return;
        stripActive=true;
        if(stripLane==null)
        {
            stripLane=Identify(new Canvas { UseLayoutRounding=false, HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top },
                "QuickLauncherStrip","한 줄 빠른 실행");
            Grid.SetRowSpan(stripLane,3);dockBody!.Children.Add(stripLane);
            stripStartLine=new Border { IsHitTestVisible=false };stripEndLine=new Border { IsHitTestVisible=false };
            stripLane.Children.Add(stripStartLine);stripLane.Children.Add(stripEndLine);
        }
        stripLane.Visibility=Visibility.Visible;
        profilePlate!.Visibility=pagePlate!.Visibility=Visibility.Collapsed;
        dockBody!.RowDefinitions[0].Height=new(1,GridUnitType.Star);
        dockBody.RowDefinitions[1].Height=dockBody.RowDefinitions[2].Height=new(0);
        foreach(var child in new FrameworkElement[]{profilePrev!,profileName!,profileNext!,dockList!,pagePrev!,pageNext!,dockMenu!,dockAdd!})
            ParentIn(child,stripLane);
    }

    private static void Shadow(Border shell,bool compactStrip)
    {
        if(shell.Effect is DropShadowEffect shadow && !shadow.IsFrozen)
        {
            shadow.BlurRadius=compactStrip?3:8;
            shadow.ShadowDepth=compactStrip?1:2;
        }
    }

    private void LayOutStrip(bool horizontal,Size natural,bool multipleProfiles,bool overflow)
    {
        EnterStrip();
        var shorter=QuickLauncherArrangement.StripBreadth;
        var rim=QuickLauncherArrangement.StripRim;
        var lane=stripLane!;
        dockBody!.Width=lane.Width=natural.Width;dockBody.Height=lane.Height=natural.Height;
        dockBody.Margin=new(0);dockShell!.Width=natural.Width-2*rim;dockShell.Height=natural.Height-2*rim;
        dockShell.Margin=new(rim,rim,0,0);
        dockShell.Background=Colors.Panel;
        ((Border)dockShell.Child).BorderBrush=Colors.Ring;
        dockShell.CornerRadius=((Border)dockShell.Child).CornerRadius=new(11);
        Shadow(dockShell,true);Shadow(foldedShell!,true);
        foreach(var art in new[]{openArt,foldedArt})
            if(art!=null) art.Back.Visibility=art.Front.Visibility=Visibility.Collapsed;
        dockMascot!.Visibility=Visibility.Collapsed;
        foldedShell!.Width=foldedShell.Height=shorter-2*rim;
        foldedShell.Margin=new(rim,rim,0,0);
        foldedMascot!.Width=foldedMascot.Height=shorter-2*rim;
        foldedMascot.HorizontalAlignment=HorizontalAlignment.Left;foldedMascot.VerticalAlignment=VerticalAlignment.Top;
        foldedMascot.Margin=new(rim,rim,0,0);
        EnsureStripPortrait();
        profileName!.Content=stripProfileFace;
        foldedMascot.Content=stripFoldFace;
        profilePrev!.Visibility=profileNext!.Visibility=multipleProfiles?Visibility.Visible:Visibility.Collapsed;
        pagePrev!.Visibility=pageNext!.Visibility=overflow?Visibility.Visible:Visibility.Collapsed;
        string pages=$"{dockPage+1} / {PageCount()}";
        pagePrev.ToolTip=$"이전 버튼 페이지 · {pages} (Page Up)";
        pageNext.ToolTip=$"다음 버튼 페이지 · {pages} (Page Down)";
        AutomationProperties.SetItemStatus(pagePrev,$"버튼 페이지 {pages}");
        AutomationProperties.SetItemStatus(pageNext,$"버튼 페이지 {pages}");
        int profileIndex=state?.Profiles.ToList().FindIndex(p=>p.Id==state.ActiveProfileId) ?? -1;
        if(multipleProfiles && profileIndex>=0)
        {
            int n=state!.Profiles.Count;
            profilePrev.ToolTip="이전 프로필 · "+state.Profiles[(profileIndex+n-1)%n].Name+" (Alt+←)";
            profileNext.ToolTip="다음 프로필 · "+state.Profiles[(profileIndex+1)%n].Name+" (Alt+→)";
        }
        TintStripArrows(pagePrev,horizontal,false);TintStripArrows(pageNext,horizontal,true);

        bool portraitAboveArrows = !horizontal && multipleProfiles;
        double cursor = portraitAboveArrows ? QuickLauncherArrangement.StripRim : QuickLauncherArrangement.StripPadding;
        double cross=shorter, slotSide=QuickLauncherArrangement.StripCell;
        void At(FrameworkElement element,double start,double span,double crossStart,double depth)
        {
            element.Width=horizontal?span:depth;element.Height=horizontal?depth:span;
            Canvas.SetLeft(element,horizontal?start:crossStart);
            Canvas.SetTop(element,horizontal?crossStart:start);
        }
        void Place(FrameworkElement element,double span,double depth)
        {
            At(element,cursor,span,(cross-depth)/2,depth);cursor+=span;
        }
        void EndCap(Button primary,Button prev,Button next,bool split,double simple)
        {
            if(!split) { Place(primary,simple,34); return; }
            double span=QuickLauncherArrangement.StripSplit, arrow=QuickLauncherArrangement.StripArrow;
            // The thin cross-axis is shared. At native size, primary = 34×25 DIP and each arrow = 17×17.
            At(primary,cursor,span,.5,25);
            At(prev,cursor,arrow,26.5,arrow);At(next,cursor+arrow,arrow,26.5,arrow);
            cursor+=span;
        }
        void Divider(Border line, double gap = QuickLauncherArrangement.StripSectionGap)
        {
            line.Background=Colors.Edge;line.Opacity=SystemParameters.HighContrast?1:.85;
            cursor+=(gap-1)/2;Place(line,1,16);cursor+=(gap-1)/2;
        }
        stripProfileFace!.Width=stripProfileFace.Height=multipleProfiles?24:27;
        if (portraitAboveArrows)
        {
            // A vertical dock reads top to bottom. Keep both profile arrows on the same row below the portrait.
            const double portraitHeight = 24, arrowWidth = 19, rowGap = 1, columnGap = 2;
            double side = (cross - 2 * arrowWidth - columnGap) / 2;
            At(profileName,cursor,portraitHeight,side,cross-2*side);
            cursor += portraitHeight + rowGap;
            At(profilePrev,cursor,QuickLauncherArrangement.StripArrow,side,arrowWidth);
            At(profileNext!,cursor,QuickLauncherArrangement.StripArrow,side+arrowWidth+columnGap,arrowWidth);
            cursor += QuickLauncherArrangement.StripArrow;
        }
        else EndCap(profileName,profilePrev,profileNext!,multipleProfiles,QuickLauncherArrangement.StripProfile);
        // Use the existing end padding and divider space for the second row. All slot and window sizes stay the same.
        Divider(stripStartLine!,portraitAboveArrows ? 1 : QuickLauncherArrangement.StripSectionGap);
        var cellSpan=slotSide*CountPerPage+QuickLauncherArrangement.StripGap*(CountPerPage-1);
        Place(dockList!,cellSpan,slotSide);
        Divider(stripEndLine!,portraitAboveArrows ? 2 : QuickLauncherArrangement.StripSectionGap);
        int first=dockPage*CountPerPage;
        bool full=state!=null && state.Groups.Count<QuickLauncherStore.MaxGroups &&
            Enumerable.Range(first,Math.Min(CountPerPage,QuickLauncherStore.MaxGroups-first)).All(n=>state.Groups.Any(g=>g.Slot==n));
        dockAdd!.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        if(full)
        {
            // A direct + shares the existing end cap. No empty page or bigger window is needed to add a shortcut.
            var plus=Mark("plus",Colors.Accent);
            dockAdd.Content=plus;dockAdd.ToolTip="빈칸에 바로가기 추가 · 또는 여기에 파일이나 링크 놓기";
            if(overflow)
            {
                double cap=QuickLauncherArrangement.StripSplit,half=cap/2;
                At(dockMenu!,cursor,half,.5,25);At(dockAdd,cursor+half,half,.5,25);
                At(pagePrev,cursor,half,26.5,17);At(pageNext,cursor+half,half,26.5,17);cursor+=cap;
            }
            else
            {
                double cap=QuickLauncherArrangement.StripMenu;
                At(dockMenu!,cursor,cap,3,18);At(dockAdd,cursor,cap,23,18);cursor+=cap;
            }
        }
        else EndCap(dockMenu!,pagePrev,pageNext,overflow,QuickLauncherArrangement.StripMenu);
    }

    private void EnsureStripPortrait()
    {
        if(stripPose==appearance.Mascot && ReferenceEquals(stripInk,DockInk) && stripProfileFace!=null) return;
        stripPose=appearance.Mascot;stripInk=DockInk;
        var skin=QuickLauncherCompanion.Supports(appearance.Mascot);
        var source=skin ? readSkinImage==null ? QuickLauncherCompanion.Portrait(appearance.Mascot) :
            readSkinImage(appearance.Mascot,"portrait") : null;
        if(skin && source==null && appearance.Mascot!=QuickLauncherSkins.DefaultMascot)
            source=readSkinImage==null?QuickLauncherCompanion.Portrait(QuickLauncherSkins.DefaultMascot):
                readSkinImage(QuickLauncherSkins.DefaultMascot,"portrait");
        FrameworkElement Face(bool folded)
        {
            var size=folded?34d:27d;
            var box=new Grid {Width=size,Height=size, IsHitTestVisible=false};
            if(source!=null)
            {
                var art=Identify(new Image { Source=source,Stretch=Stretch.Uniform,IsHitTestVisible=false },
                    folded?"QuickLauncherFoldedStripPortrait":"QuickLauncherStripPortrait","현재 프로필 캐릭터");
                if (!folded) stripPortrait=art;
                RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.HighQuality);box.Children.Add(art);
            }
            else
            {
                var profile=GlyphLabel("\uE77B",folded?19:16);profile.Foreground=DockInk;
                box.Children.Add(new Border { Background=DockTile,CornerRadius=new(size/2),Padding=new(3),
                    BorderBrush=DockLine,BorderThickness=new(1),Child=profile });
            }
            if(folded)
            {
                var up=Mark("up",Colors.SheetInk);
                box.Children.Add(new Border {Width=13,Height=10,Background=Colors.Sheet,BorderBrush=Colors.SheetEdge,
                    BorderThickness=new(1),CornerRadius=new(4),Child=up,
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom});
            }
            return box;
        }
        stripProfileFace=Face(false);stripFoldFace=Face(true);
    }

    private void TintStripArrows(Button button,bool horizontal,bool next)
    {
        // Page buttons carry a second stroke, visually distinct from the profile arrows at the other end.
        var ink=SystemParameters.HighContrast?DockInk:Colors.Dim;
        var glyph=new System.Windows.Shapes.Path { Width=8.5,Height=7,Stretch=Stretch.Fill,IsHitTestVisible=false,
            Data=Geometry.Parse(next?"M1 1 L4.5 4.5 1 8 M5 1 L8.5 4.5 5 8":"M8.5 1 L5 4.5 8.5 8 M4.5 1 L1 4.5 4.5 8"),
            Stroke=ink,StrokeThickness=1.2,StrokeLineJoin=PenLineJoin.Round,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,RenderTransformOrigin=new(.5,.5) };
        if(!horizontal) glyph.RenderTransform=new RotateTransform(90);
        button.Content=glyph;
    }

    private void RestorePanelChrome()
    {
        if(stripActive)
        {
            stripActive=false;
            var header=(Grid)profilePlate!.Child;var footer=(Grid)pagePlate!.Child;
            foreach(var child in new FrameworkElement[]{profilePrev!,profileName!,profileNext!}) ParentIn(child,header);
            ParentIn(dockMenu!, footer);
            ParentIn(dockAdd!,footer);dockAdd!.Width=22;dockAdd.Height=23;dockAdd.Visibility=Visibility.Visible;PaintDockAdd();
            ParentIn(pagePrev!,footer);ParentIn(pageNext!,footer);ParentIn(dockList!,dockBody!);
            stripLane!.Visibility=Visibility.Collapsed;
            profilePlate.Visibility=pagePlate.Visibility=Visibility.Visible;
            dockBody!.RowDefinitions[0].Height=new(QuickLauncherArrangement.HeaderHeight);
            dockBody.RowDefinitions[1].Height=GridLength.Auto;
            dockBody.RowDefinitions[2].Height=new(QuickLauncherArrangement.FooterHeight);
            foreach(var (button,w,h) in new[]{(profilePrev!,22d,24d),(profileName!,double.NaN,24d),(profileNext!,22d,24d),
                (dockMenu!,23d,24d),(pagePrev!,20d,23d),(pageNext!,20d,23d)})
            {button.Width=w;button.Height=h;button.Visibility=Visibility.Visible;}
            pagePrev!.ToolTip="이전 버튼 페이지 (Page Up)";pageNext!.ToolTip="다음 버튼 페이지 (Page Down)";
            profilePrev!.ToolTip="이전 프로필 (Alt+←)";profileNext!.ToolTip="다음 프로필 (Alt+→)";
            TintArrangementChrome();
            dockShell!.CornerRadius=((Border)dockShell.Child).CornerRadius=new(14);
            Shadow(dockShell,false);Shadow(foldedShell!,false);
        }
        foreach(var art in new[]{openArt,foldedArt})
            if(art!=null) art.Back.Visibility=art.Front.Visibility=Visibility.Visible;
        dockMascot!.Visibility=QuickLauncherCompanion.Supports(appearance.Mascot)?Visibility.Visible:Visibility.Collapsed;
        foldedMascot!.Content=panelFoldHandle;
    }
}
