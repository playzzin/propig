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
            return LauncherSlotShortcuts.InsertAfter(.5 + along / (2 * HalfSpan));
        }
    }

    internal Size Size { get; }
    internal IReadOnlyList<Cell> Slots { get; }
    internal string Layout { get; }
    internal bool Centered => Layout is "radial" or "honeycomb";
    internal bool HasHubProfile { get; }
    internal const double HubProfileWidth = 88, HubProfileHeight = 24, HubGap = 3;
    internal double HubDiameter => HasHubProfile
        ? Layout == "radial" ? Math.Clamp(Size.Width / 2 - 67, 42, 64) : 42
        : Layout == "radial" ? Math.Clamp(Size.Width - 110, 44, 76) : 44;
    internal double PortraitOffset => HasHubProfile ? -(HubProfileHeight + HubGap) / 2 : 0;
    internal double ProfileOffset => (HubDiameter + HubGap) / 2;

    internal const double FrameMargin = 8, HeaderHeight = 35, PageHeight = 28, SettingsHeight = 28;
    internal const double PanelTarget = 46;
    internal double ShellWidth => Math.Max(138,Size.Width+16);
    internal double PanelWidth(bool touch) => touch ? Math.Max(168, ShellWidth) : ShellWidth;
    // A single profile needs no selector. Leave a small inset under the square dock's portrait.
    internal double ProfileHeight(bool multiple, bool touch = false) => Centered ? 0 : !multiple ? 8 : touch ? PanelTarget : HeaderHeight;
    internal double BottomHeight(bool overflow, bool touch = false) => overflow ? touch ? PanelTarget + 4 : PageHeight : Centered ? 0 : 8;
    internal double ShellHeight(bool multiple, bool overflow, bool touch = false) =>
        ProfileHeight(multiple, touch) + Size.Height + BottomHeight(overflow, touch);

    internal static Thickness OpenInsets(string layout, string? mascot, bool touch = false)
    {
        if (layout != "square") return new Thickness();
        return QuickLauncherCompanion.Supports(mascot) ? QuickLauncherCompanion.Insets(mascot, false)
            : new Thickness(0, touch ? PanelTarget : SettingsHeight, 0, 0);
    }

    internal const double StripCell = 34, StripGap = 3, StripBreadth = 44, StripRim = 2, StripSectionGap = 4;
    internal const double StripProfileFace = 23, StripProfileArrow = 20, StripArrowDepth = 19;
    internal readonly record struct CompactRail(double Start, double Header, double Divider, double Page, double End)
    {
        internal double Length => Start + Header + Divider + (Page > 0 ? 1 + 2 * Page : 0) + End;
    }

    // Use the existing margins for the arrows. Keep the total length of each
    // saved frame (42, 48, 80 or 86 DIP in addition to the actual shortcut row).
    internal static CompactRail Rail(bool horizontal, bool profiles, bool pages)
    {
        if (!profiles) return pages ? new(3, 24, 1, 24, 3) : new(5, 28, StripSectionGap, 0, 5);
        double page = pages ? StripArrowDepth : 0;
        double end = pages ? 2 : 3;
        return horizontal ? new(3, 2 * StripProfileArrow, 2, page, end)
            : new(2, StripProfileFace + StripArrowDepth, 1, page, end);
    }
    internal static bool IsStrip(string? layout) => layout is "vertical" or "horizontal" || layout == null;
    private static int LastSlot(LauncherState? state)
    {
        int last = -1;
        if (state != null)
            foreach (var group in state.Groups) last = Math.Max(last, group.Slot ?? -1);
        return last;
    }

    internal static int PagesFor(LauncherState? state, int? perScreen = null)
    {
        int per = Math.Clamp(perScreen ?? state?.ButtonCount ?? 4,1,12);
        int last = LastSlot(state);
        return Math.Clamp(Math.Max(0,last)/per+1,1,(QuickLauncherStore.MaxGroups+per-1)/per);
    }
    internal static bool HasOverflow(LauncherState? state) => PagesFor(state)>1;

    // Retain the user's chosen button size on short displays. Rows are a
    // viewport preference, never a new slot assignment or profile write.
    internal static int VisibleCount(LauncherState? state, Size room, bool touch = false)
    {
        int requested = Math.Clamp(state?.ButtonCount ?? 4, 1, 12);
        if (state == null || room.IsEmpty) return requested;
        int last = LastSlot(state);
        if (!IsStrip(state.Layout))
        {
            if (!touch || room.Width <= 0 || room.Height <= 0) return requested;
            // Natural room already divides out the user's zoom. Keep profile and page actions
            // as large as the shortcuts. Include the page footer if the last slot moves off page.
            double best = 0;
            int result = requested;
            for (int n = requested; n > 0; n--)
            {
                var size = Desired(state.Layout, n, QuickLauncherSkins.DefaultMascot, false,
                    state.Profiles.Count > 1, last >= n, true);
                double fit = Math.Min(room.Width / size.Width, room.Height / size.Height);
                // The wide preset can be restored at 128% after pixel rounding.
                // Allow half a DIP for the final physical pixel at a 44 DIP target.
                if (fit * PanelTarget * ProPigWindow.LauncherTouchThreshold >= 44 - .5) return n;
                if (fit > best) { best = fit; result = n; }
            }
            return result;
        }
        bool horizontal = state.Layout == "horizontal";
        double span = horizontal ? room.Width : room.Height;
        if (!double.IsFinite(span) || span <= 0) return requested;
        for (int n = requested; n > 1; n--)
        {
            var size = Desired(state.Layout, n, null, false, state.Profiles.Count > 1, last >= n, touch);
            if ((horizontal ? size.Width : size.Height) <= span + .25) return n;
        }
        return 1;
    }

    internal const double TouchDivider = 2, TouchSeparation = 1;
    internal static double CounterSpan(bool horizontal) => horizontal ? 34 : 16;
    internal static Size Desired(string? layout,int buttonCount,string? mascot,bool folded = false,
        bool multipleProfiles = false,bool overflow = false, bool touch = false)
    {
        if(IsStrip(layout))
        {
            if(folded) return new(StripBreadth,StripBreadth);
            int n=Math.Clamp(buttonCount,1,12);
            // At the wide preset even the portrait and paging controls get a full
            // cell. A 12-button dual-profile strip still fits 672 DIPs at 130%.
            double chrome = touch
                ? 2 * StripRim + TouchDivider + StripCell + (multipleProfiles ? StripCell + TouchSeparation : 0) +
                    (overflow ? TouchDivider + 2 * StripCell + CounterSpan(layout == "horizontal") : 0)
                : Rail(layout == "horizontal", multipleProfiles, overflow).Length;
            // The default vertical strip is also the control tower's sizing reference. Keep
            // its frame stable when touch navigation swaps the header at 128% zoom.
            if (touch && layout == "vertical" && n == QuickLauncherStore.DefaultButtonCount && !multipleProfiles && !overflow)
                chrome = Math.Max(chrome, Rail(false, false, false).Length);
            double length = n * StripCell + (n - 1) * StripGap + chrome;
            return layout=="horizontal" ? new(length,StripBreadth) : new(StripBreadth,length);
        }
        var inset = folded ? QuickLauncherCompanion.Insets(mascot,true) : OpenInsets(layout!,mascot,touch);
        if (folded) return new(74+inset.Left+inset.Right,50+inset.Top+inset.Bottom);
        var dimensions=Create(layout,buttonCount,multipleProfiles,touch);
        return new(dimensions.PanelWidth(touch)+FrameMargin*2+inset.Left+inset.Right,
            dimensions.ShellHeight(multipleProfiles,overflow,touch)+FrameMargin*2+inset.Top+inset.Bottom);
    }

    // Before the character took over the toolbar, a strip ended in a 21 DIP menu and
    // a panel reserved 33 DIPs even on page one. Preserve zoom without reserving that space.
    internal static Size PreviousToolbarSize(string layout, int count, string mascot, bool multiple)
    {
        var current = PreviousHeaderSize(layout, count, mascot, multiple, false);
        if (layout == "vertical") return new(current.Width, current.Height + StripSectionGap + 21);
        if (layout == "horizontal") return new(current.Width + StripSectionGap + 21, current.Height);
        var panel = Create(layout, count);
        double removed = layout == "square" && !QuickLauncherCompanion.Supports(mascot) ? SettingsHeight : 0;
        return new(current.Width, current.Height + 33 - panel.BottomHeight(false) - removed);
    }

    // A saved zoom was measured against the old multi-profile header above the ring.
    internal static Size PreviousHeaderSize(string layout, int count, string mascot, bool multiple, bool overflow)
    {
        if (multiple && layout is "radial" or "honeycomb")
        {
            var single = Desired(layout, count, mascot, overflow: overflow);
            return new(single.Width, single.Height + HeaderHeight);
        }
        return Desired(layout, count, mascot, multipleProfiles: multiple, overflow: overflow);
    }

    private QuickLauncherArrangement(string layout, List<Cell> slots, bool hubProfile)
    {
        Layout = layout;
        HasHubProfile = hubProfile;
        var union = Rect.Empty;
        foreach (var slot in slots) union.Union(slot.Bounds);
        if (Centered)
        {
            // Both patterns are built around (0,0), including single and partially filled rings.
            var x = Math.Ceiling(Math.Max(-union.Left, union.Right) + 5);
            var y = Math.Ceiling(Math.Max(-union.Top, union.Bottom) + 5);
            if (layout == "honeycomb" && hubProfile) y = Math.Max(65, y);
            if (layout == "radial") x = y = Math.Ceiling((slots[0].Center - new Point()).Length + 28);
            union = new(-x,-y,2*x,2*y);
        }
        else if (layout == "square")
        {
            double side=Math.Max(union.Width,union.Height);
            union=new(union.X-(side-union.Width)/2,union.Y-(side-union.Height)/2,side,side);
        }
        Slots = slots.Select(s=>s with { Bounds = new Rect(s.Bounds.X-union.X,s.Bounds.Y-union.Y,s.Bounds.Width,s.Bounds.Height) }).ToArray();
        Size = new(Math.Ceiling(union.Width),Math.Ceiling(union.Height));
    }

    // Cache only layout geometry. Touch hubs reserve a separate row for the profile.
    private static readonly ConcurrentDictionary<(string Layout, int Count, bool Hub, bool Touch), QuickLauncherArrangement> Designs = new();
    internal static QuickLauncherArrangement Create(string? value,int count, bool multipleProfiles = false, bool touch = false)
    {
        var layout = value is "horizontal" or "honeycomb" or "square" or "radial" ? value : "vertical";
        count = Math.Clamp(count,1,12);
        var hub = multipleProfiles && layout is "radial" or "honeycomb";
        return Designs.GetOrAdd((layout, count, hub, hub && touch), static key => Build(key.Layout, key.Count, key.Hub, key.Touch));
    }

    private static QuickLauncherArrangement Build(string layout, int count, bool hubProfile, bool touch)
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
            double radius = count == 1 ? 50 : Math.Max(50,(side+8)/(2*Math.Sin(Math.PI/count)));
            // Axial buttons can sit closer to the hub. Diagonals need clearance at the capsule corners.
            if (hubProfile)
            {
                bool axial = count is 1 or 2 or 4;
                double clearance = touch ? (axial ? 72 : 92) : (axial ? 68 : 82);
                radius = Math.Max(clearance, radius);
            }
            for (var i=0;i<count;i++)
            {
                var theta = -Math.PI/2 + 2*Math.PI*i/count;
                Slot(radius*Math.Cos(theta)-side/2,radius*Math.Sin(theta)-side/2,side,side,new(-Math.Sin(theta),Math.Cos(theta)),round:true);
            }
        }
        else if (layout == "honeycomb")
        {
            // Leave the central hex for settings. The outer six fill the valleys of the inner ring.
            const double width=47, step=52;
            double height=width*2/Math.Sqrt(3);
            for(int ring=0;ring<2;ring++)
            {
                int n = Math.Min(6, count-ring*6);
                double radius=ring==0 ? step : step*Math.Sqrt(3);
                for(int i=0;i<n;i++)
                {
                    double theta=-Math.PI/2+(ring==0 ? Math.PI/6 : 0)+Math.Round(6d*i/n)*Math.PI/3;
                    // Two touch keys fit beside a tall profile selector on very short displays.
                    if (touch && count <= 2) theta = i * Math.PI;
                    double cx=radius*Math.Cos(theta), cy=radius*Math.Sin(theta);
                    if (hubProfile)
                    {
                        // Stretch only the central cell. Keep the stagger, pitch and slot order.
                        if (Math.Abs(cy)<1) cx=Math.CopySign(72,cx);
                        else cy = Math.CopySign((touch ? 76 : 64) + (Math.Abs(cy) > 80 ? 45 : 0), cy);
                    }
                    Slot(cx-width/2,cy-height/2,width,height,
                        new(-Math.Sin(theta),Math.Cos(theta)),hex:true);
                }
            }
        }
        else
        {
            int cols=(int)Math.Ceiling(Math.Sqrt(count));
            for(int i=0;i<count;i++) Slot(i%cols*(side+gap),i/cols*(side+gap),side,side,new(1,0));
        }
        return new(layout,slots,hubProfile);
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
