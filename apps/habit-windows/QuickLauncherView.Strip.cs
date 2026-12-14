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
        }
        stripLane.Visibility=Visibility.Visible;
        pagePlate!.Visibility=Visibility.Collapsed;
        dockBody!.RowDefinitions[0].Height=new(1,GridUnitType.Star);
        dockBody.RowDefinitions[1].Height=dockBody.RowDefinitions[2].Height=new(0);
        foreach(var child in new FrameworkElement[]{stripMascot!,dockList!,pagePrev!,pageNext!})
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

    private void LayOutStrip(bool horizontal,Size natural,bool overflow)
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
        stripMascot!.Content=stripProfileFace;
        foldedMascot.Content=stripFoldFace;
        pagePrev!.Visibility=pageNext!.Visibility=overflow?Visibility.Visible:Visibility.Collapsed;
        string pages=$"{dockPage+1} / {PageCount()}";
        pagePrev.ToolTip=$"이전 버튼 페이지 · {pages} (Page Up)";
        pageNext.ToolTip=$"다음 버튼 페이지 · {pages} (Page Down)";
        AutomationProperties.SetItemStatus(pagePrev,$"버튼 페이지 {pages}");
        AutomationProperties.SetItemStatus(pageNext,$"버튼 페이지 {pages}");
        TintStripArrows(pagePrev,horizontal,false);TintStripArrows(pageNext,horizontal,true);

        double cursor = QuickLauncherArrangement.StripPadding;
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
        void Divider(Border line)
        {
            line.Background=Colors.Edge; line.Opacity=SystemParameters.HighContrast?1:.85;
            const double gap = (QuickLauncherArrangement.StripSectionGap-1)/2;
            cursor+=gap; Place(line,1,16); cursor+=gap;
        }
        Place(stripMascot,QuickLauncherArrangement.StripProfile,34);
        Divider(stripStartLine!);
        var cellSpan=slotSide*CountPerPage+QuickLauncherArrangement.StripGap*(CountPerPage-1);
        Place(dockList!,cellSpan,slotSide);
        stripEndLine!.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (overflow)
        {
            Divider(stripEndLine);
            Place(pagePrev, QuickLauncherArrangement.StripArrow, slotSide);
            Place(pageNext, QuickLauncherArrangement.StripArrow, slotSide);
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
            ParentIn(pagePrev!,dockBody!); ParentIn(pageNext!,dockBody!); ParentIn(dockList!,dockBody!);
            stripLane!.Visibility=Visibility.Collapsed;
            dockBody!.RowDefinitions[1].Height=GridLength.Auto;
            dockShell!.CornerRadius=((Border)dockShell.Child).CornerRadius=new(14);
            Shadow(dockShell,false);Shadow(foldedShell!,false);
        }
        foreach(var art in new[]{openArt,foldedArt})
            if(art!=null) art.Back.Visibility=art.Front.Visibility=Visibility.Visible;
        dockMascot!.Visibility=Visibility.Visible;
        foldedMascot!.Content=panelFoldHandle;
    }
}
