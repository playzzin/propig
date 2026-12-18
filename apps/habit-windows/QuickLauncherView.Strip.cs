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
    private TextBlock? stripPageNumber;
    private FrameworkElement? panelFoldHandle, stripProfileFace, stripFoldFace;
    private string? stripPose;
    private Brush? stripInk;
    private bool stripActive;
    private int? entrySlot;
    private Button? DockEntryAnchor
    {
        get
        {
            if(entrySlot is {} selected && slotFocus.TryGetValue(selected,out var exact) && state?.Groups.All(g=>g.Slot!=selected)==true) return exact;
            if(FirstFreeInView() is {} first && slotFocus.TryGetValue(first,out var vacancy)) return vacancy;
            return CharacterButton;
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
            stripPageNumber = Identify(new TextBlock
            {
                TextAlignment = TextAlignment.Center, FontFamily = new("Segoe UI"), FontSize = 10,
                FontWeight = FontWeights.SemiBold, IsHitTestVisible = false
            }, "QuickLauncherStripPage", "현재 버튼 페이지");
            stripLane.Children.Add(stripPageNumber);
        }
        stripLane.Visibility=Visibility.Visible;
        profilePlate!.Visibility=pagePlate!.Visibility=Visibility.Collapsed;
        dockBody!.RowDefinitions[0].Height=new(1,GridUnitType.Star);
        dockBody.RowDefinitions[1].Height=dockBody.RowDefinitions[2].Height=new(0);
        foreach(var child in new FrameworkElement[]{profilePrev!,profileName!,profileNext!,dockList!,pagePrev!,pageNext!})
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
        profilePrev!.Visibility=multipleProfiles && !touchNavigation ? Visibility.Visible : Visibility.Collapsed;
        profileNext!.Visibility=multipleProfiles?Visibility.Visible:Visibility.Collapsed;
        pagePrev!.Visibility=pageNext!.Visibility=overflow?Visibility.Visible:Visibility.Collapsed;
        string pages=$"{dockPage+1} / {PageCount()}";
        stripPageNumber!.Visibility = touchNavigation && overflow ? Visibility.Visible : Visibility.Collapsed;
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
        if (profileNext.Content is StackPanel && !touchNavigation) TintArrangementChrome();
        TintStripArrows(pagePrev,horizontal,false);TintStripArrows(pageNext,horizontal,true);

        bool portraitAboveArrows = !horizontal && multipleProfiles;
        var rail = QuickLauncherArrangement.Rail(horizontal, multipleProfiles, overflow);
        double cursor = touchNavigation ? QuickLauncherArrangement.StripRim : rail.Start;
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
        void Divider(Border line, double gap = QuickLauncherArrangement.StripSectionGap)
        {
            line.Background=Colors.Edge;line.Opacity=SystemParameters.HighContrast?1:.85;
            cursor+=(gap-1)/2;Place(line,1,16);cursor+=(gap-1)/2;
        }
        double portrait = multipleProfiles ? QuickLauncherArrangement.StripProfileFace : Math.Min(27, rail.Header);
        stripProfileFace!.Width = stripProfileFace.Height = touchNavigation ? 27 : portrait;
        if (touchNavigation)
        {
            Place(profileName,slotSide,slotSide);
            if (multipleProfiles && state != null)
            {
                // A single full-size cycle target replaces two small arrows.
                // Keep the count visible even when adjacent profiles share a portrait.
                var face = new StackPanel { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
                var glyph = GlyphLabel("\uE8AB", 13);
                glyph.Foreground = DockInk;
                face.Children.Add(glyph);
                string position = $"{profileIndex + 1}/{state.Profiles.Count}";
                face.Children.Add(new TextBlock { Text = position, TextAlignment = TextAlignment.Center,
                    FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = DockInk });
                profileNext.Content = face;
                AutomationProperties.SetItemStatus(profileNext, $"프로필 {position}");
                cursor += QuickLauncherArrangement.TouchSeparation;
                Place(profileNext,slotSide,slotSide);
            }
            Divider(stripStartLine!,QuickLauncherArrangement.TouchDivider);
            Place(dockList!,slotSide*CountPerPage+QuickLauncherArrangement.StripGap*(CountPerPage-1),slotSide);
            stripEndLine!.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
            if (overflow)
            {
                Divider(stripEndLine,QuickLauncherArrangement.TouchDivider);
                Place(pagePrev,slotSide,slotSide);
                stripPageNumber.Text = $"{dockPage + 1}/{PageCount()}";
                stripPageNumber.Foreground = DockInk;
                AutomationProperties.SetName(stripPageNumber, $"버튼 페이지 {pages}");
                double counter = QuickLauncherArrangement.CounterSpan(horizontal);
                Place(stripPageNumber, counter, horizontal ? 16 : slotSide);
                Place(pageNext,slotSide,slotSide);
            }
            return;
        }
        AutomationProperties.SetItemStatus(profileNext,"");
        // Keep both profile arrows below the character in either orientation.
        const double arrow = QuickLauncherArrangement.StripProfileArrow;
        const double depth = QuickLauncherArrangement.StripArrowDepth;
        if (portraitAboveArrows)
        {
            At(profileName, cursor, portrait, 2, cross - 4);
            At(profilePrev, cursor + portrait, depth, 1, arrow);
            At(profileNext, cursor + portrait, depth, cross - 1 - arrow, arrow);
        }
        else if (multipleProfiles)
        {
            At(profileName, cursor, rail.Header, 1, portrait);
            At(profilePrev, cursor, arrow, 1 + portrait, depth);
            At(profileNext, cursor + arrow, arrow, 1 + portrait, depth);
        }
        else At(profileName, cursor, rail.Header, (cross - slotSide) / 2, slotSide);
        cursor += rail.Header;
        Divider(stripStartLine!, rail.Divider);
        var cellSpan=slotSide*CountPerPage+QuickLauncherArrangement.StripGap*(CountPerPage-1);
        Place(dockList!,cellSpan,slotSide);
        stripEndLine!.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (overflow)
        {
            Divider(stripEndLine, 1);
            Place(pagePrev, rail.Page, slotSide);
            Place(pageNext, rail.Page, slotSide);
        }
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
                if (!folded) box.Children.Add(SettingsBadge(12, new Thickness(0,0,-1,0)));
            }
            else
            {
                var profile=GlyphLabel(folded ? "\uE77B" : "\uE713",folded?19:16);profile.Foreground=DockInk;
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
        var ink=DockInk;
        var glyph=new System.Windows.Shapes.Path { Width=10,Height=8.5,Stretch=Stretch.Fill,IsHitTestVisible=false,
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
            var header=(Grid)profilePlate!.Child;
            foreach(var child in new FrameworkElement[]{profilePrev!,profileName!,profileNext!}) ParentIn(child,header);
            var footer = (Grid)pagePlate!.Child;
            ParentIn(pagePrev!,footer);ParentIn(pageNext!,footer);ParentIn(dockList!,dockBody!);
            stripLane!.Visibility=Visibility.Collapsed;
            profilePlate.Visibility=Visibility.Visible;
            dockBody!.RowDefinitions[0].Height=new(QuickLauncherArrangement.HeaderHeight);
            dockBody.RowDefinitions[1].Height=GridLength.Auto;
            foreach(var (button,w,h) in new[]{(profilePrev!,24d,24d),(profileName!,double.NaN,24d),(profileNext!,24d,24d),
                (pagePrev!,20d,23d),(pageNext!,20d,23d)})
            {button.Width=w;button.Height=h;button.Visibility=Visibility.Visible;}
            pagePrev!.ToolTip="이전 버튼 페이지 (Page Up)";pageNext!.ToolTip="다음 버튼 페이지 (Page Down)";
            profilePrev!.ToolTip="이전 프로필 (Alt+←)";profileNext!.ToolTip="다음 프로필 (Alt+→)";
            AutomationProperties.SetItemStatus(profileNext,"");
            TintArrangementChrome();
            dockShell!.CornerRadius=((Border)dockShell.Child).CornerRadius=new(14);
            Shadow(dockShell,false);Shadow(foldedShell!,false);
        }
        foreach(var art in new[]{openArt,foldedArt})
            if(art!=null) art.Back.Visibility=art.Front.Visibility=Visibility.Visible;
        dockMascot!.Visibility=Visibility.Visible;
        foldedMascot!.Content=panelFoldHandle;
    }
}
