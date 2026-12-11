using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace ProPig.Habits;

// Natural desktop DIPs. The same measured face is used for drawing, hit-testing, navigation and drop edges.
internal sealed class QuickLauncherArrangement
{
    internal sealed record Cell(Rect Bounds, Vector Advance, bool Hex, bool Round)
    {
        internal Point Center => new(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);
        // Only the standard clip, outline and selection ring are shared. Frozen geometry
        // is safe across dispatchers; callers which transform a shape already clone it.
        private sealed class Faces(Cell cell)
        {
            internal readonly Lazy<Geometry> Clip = new(() => cell.DrawFace(0));
            internal readonly Lazy<Geometry> Outline = new(() => cell.DrawFace(.9));
            internal readonly Lazy<Geometry> Selection = new(() => cell.DrawFace(2.5));
        }
        private static readonly ConditionalWeakTable<Cell, Faces> Shared = new();
        internal Geometry Face(double inset = 0)
        {
            var faces = Shared.GetValue(this, static cell => new(cell));
            return inset switch { 0 => faces.Clip.Value, .9 => faces.Outline.Value, 2.5 => faces.Selection.Value, _ => DrawFace(inset) };
        }

        private Geometry DrawFace(double inset)
        {
            var r = new Rect(inset,inset, Math.Max(1, Bounds.Width - 2*inset), Math.Max(1,Bounds.Height - 2*inset));
            Geometry result;
            if (Hex)
            {
                var h = r.Height; var w = r.Width;
                var figure = new StreamGeometry();
                using (var draw = figure.Open())
                {
                    draw.BeginFigure(new(r.X+w/2,r.Y),true,true);
                    draw.PolyLineTo([new(r.Right,r.Y+h/4),new(r.Right,r.Y+3*h/4),new(r.X+w/2,r.Bottom),
                        new(r.X,r.Y+3*h/4),new(r.X,r.Y+h/4)],true,false);
                }
                result = figure;
            }
            else result = Round ? new EllipseGeometry(r) : new RectangleGeometry(r,Math.Min(12,r.Width / 4),Math.Min(12,r.Height / 4));
            result.Freeze();
            return result;
        }

        // Positive progression follows the reading order (clockwise for radial). Center remains append/merge.
        internal double HalfSpan => Round ? Math.Min(Bounds.Width,Bounds.Height)/2 : Math.Max(Math.Abs(Advance.X) * Bounds.Width, Math.Abs(Advance.Y) * Bounds.Height) / 2;
        internal bool? Edge(Point local)
        {
            var along = (local - new Point(Bounds.Width / 2, Bounds.Height / 2)) * Advance;
            var threshold = Math.Max(6,HalfSpan - 8);
            return along <= -threshold ? false : along >= threshold ? true : null;
        }
    }

    internal Size Size { get; }
    internal IReadOnlyList<Cell> Slots { get; }
    internal string Layout { get; }

    internal const double FrameMargin = 8, HeaderHeight = 35, FooterHeight = 33;
    internal double ShellWidth => Math.Max(138,Size.Width+16);
    internal double ShellHeight => HeaderHeight+Size.Height+FooterHeight;

    internal const double StripCell = 34, StripGap = 3, StripBreadth = 44, StripRim = 2,
        StripPadding = 5, StripProfile = 28, StripMenu = 21, StripSectionGap = 4, StripArrow = 17, StripSplit = 2*StripArrow;
    internal static bool IsStrip(string? layout) => layout is "vertical" or "horizontal" || layout == null;
    internal static int PagesFor(LauncherState? state)
    {
        int per = Math.Clamp(state?.ButtonCount ?? 4,1,12);
        int last = state?.Groups.Select(g=>g.Slot ?? -1).DefaultIfEmpty(-1).Max() ?? -1;
        return Math.Clamp(Math.Max(0,last)/per+1,1,(QuickLauncherStore.MaxGroups+per-1)/per);
    }
    internal static bool HasOverflow(LauncherState? state) => PagesFor(state)>1;

    internal static Size Desired(string? layout,int buttonCount,string? mascot,bool folded = false,
        bool multipleProfiles = false,bool overflow = false)
    {
        if(IsStrip(layout))
        {
            if(folded) return new(StripBreadth,StripBreadth);
            int n=Math.Clamp(buttonCount,1,12);
            double length=n*StripCell+(n-1)*StripGap+2*StripPadding+2*StripSectionGap+
                (multipleProfiles?StripSplit:StripProfile)+(overflow?StripSplit:StripMenu);
            return layout=="horizontal" ? new(length,StripBreadth) : new(StripBreadth,length);
        }
        var inset = QuickLauncherCompanion.Insets(mascot,folded);
        if (folded) return new(74+inset.Left+inset.Right,50+inset.Top+inset.Bottom);
        var dimensions=Create(layout,buttonCount);
        return new(dimensions.ShellWidth+FrameMargin*2+inset.Left+inset.Right,
            dimensions.ShellHeight+FrameMargin*2+inset.Top+inset.Bottom);
    }

    private QuickLauncherArrangement(string layout, List<Cell> slots)
    {
        Layout = layout;
        var union = Rect.Empty;
        foreach (var slot in slots) union.Union(slot.Bounds);
        if (layout == "radial")
        {
            var origin=new Point(slots.Average(s=>s.Center.X),slots.Average(s=>s.Center.Y));
            var radius=(slots[0].Center-origin).Length+slots[0].Bounds.Width/2+5;
            double side=Math.Ceiling(radius*2);
            union=new(origin.X-side/2,origin.Y-side/2,side,side);
        }
        else if (layout == "honeycomb") union.Inflate(4,4);
        else if (layout == "square")
        {
            double side=Math.Max(union.Width,union.Height);
            union=new(union.X-(side-union.Width)/2,union.Y-(side-union.Height)/2,side,side);
        }
        Slots = slots.Select(s=>s with { Bounds = new Rect(s.Bounds.X-union.X,s.Bounds.Y-union.Y,s.Bounds.Width,s.Bounds.Height) }).ToArray();
        Size = new(Math.Ceiling(union.Width),Math.Ceiling(union.Height));
    }

    // Normalize first: at most 5 × 12 entries; no account, item or view references.
    private static readonly ConcurrentDictionary<(string Layout, int Count), QuickLauncherArrangement> Designs = new();
    internal static QuickLauncherArrangement Create(string? value,int count)
    {
        var layout = value is "horizontal" or "honeycomb" or "square" or "radial" ? value : "vertical";
        count = Math.Clamp(count,1,12);
        return Designs.GetOrAdd((layout, count), static key => Build(key.Layout, key.Count));
    }

    private static QuickLauncherArrangement Build(string layout, int count)
    {
        double side = IsStrip(layout) ? StripCell : 46;
        double gap = IsStrip(layout) ? StripGap : 6;
        var slots = new List<Cell>(count);
        void Slot(double x,double y,double w,double h,Vector forward,bool hex=false,bool round=false) =>
            slots.Add(new(new(x,y,w,h), forward,hex,round));
        if (layout == "vertical" || layout == "horizontal")
        {
            var horizontal = layout == "horizontal";
            for (var i=0;i<count;i++) Slot(horizontal ? i*(side+gap) : 0,horizontal ? 0 : i*(side+gap),side,side,horizontal ? new(1,0) : new(0,1));
        }
        else if (layout == "radial")
        {
            double radius = count == 1 ? 0 : Math.Max(33,(side+11)/(2*Math.Sin(Math.PI/count)));
            for (var i=0;i<count;i++)
            {
                var theta = -Math.PI/2 + 2*Math.PI*i/count;
                Slot(radius*Math.Cos(theta),radius*Math.Sin(theta),side,side,new(-Math.Sin(theta),Math.Cos(theta)),round:true);
            }
        }
        else if (layout == "honeycomb")
        {
            // Alternating short/long rows keep a 2–3–2 cluster centered and avoid overlapping hexagons.
            int longRow = Math.Max(2,(int)Math.Ceiling(Math.Sqrt(count + .25)));
            double width=47, height=width*2/Math.Sqrt(3), step=width+5, rowStep=height*.75+5*Math.Sqrt(3)/2;
            int used=0;
            for(int row=0;used<count;row++)
            {
                int rowCapacity=row%2==0 ? longRow-1 : longRow; int cols=Math.Min(count-used,rowCapacity);
                // Keep each row on its own hex lattice, even when its last cells are empty.
                double left=((row%2==0 ? .5 : 0) + (rowCapacity-cols)/2)*step;
                for(int col=0;col<cols;col++,used++) Slot(left+col*step,row*rowStep,width,height,new(1,0),hex:true);
            }
        }
        else
        {
            int cols=(int)Math.Ceiling(Math.Sqrt(count));
            for(int i=0;i<count;i++) Slot(i%cols*(side+gap),i/cols*(side+gap),side,side,new(1,0));
        }
        return new(layout,slots);
    }

    // Prefer the slot on the same axis, then the nearest slot across the requested half-plane.
    internal int Neighbour(int from, Vector direction)
    {
        if ((uint)from >= (uint)Slots.Count) return -1;
        double best=double.PositiveInfinity; int which=-1;
        for(int i=0;i<Slots.Count;i++)
        {
            var delta=Slots[i].Center-Slots[from].Center;
            double ahead=delta*direction;
            if(ahead<=1) continue;
            double lateral=Math.Abs(Vector.CrossProduct(direction,delta));
            double cost=delta.Length*(1+2*lateral/ahead);
            if(cost < best) { best=cost; which=i; }
        }
        return which;
    }
}
