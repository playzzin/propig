namespace ProPig.Habits;

// Each display has its own sequence. Split normalized coordinates so shared boundaries
// also meet on monitors with an odd number of usable pixels.
internal readonly record struct WorkspaceZones(int Mode,int Left,int Right,int Top)
{
    internal static readonly string[] Names = ["현재 배치 그대로","좌우 2분할","3분할 · 25 / 50 / 25","2 × 2"];
    internal int Capacity => Mode switch { 1 => 2, 2 => 3, 3 => 4, _ => int.MaxValue };
    internal WorkspaceFrame At(int position,WorkspaceFrame frame)
    {
        if (Mode==0) return frame;
        if ((uint)position>=Capacity) throw new ArgumentOutOfRangeException(nameof(position));
        var left=Math.Clamp(Left,10,Mode==2?45:90)/100d;
        var right=Math.Clamp(Right,55,90)/100d;
        var top=Math.Clamp(Top,10,90)/100d;
        bool lower=Mode==3 && position>=2;
        int col=Mode==3 ? position%2 : position;
        double x=col==0?0:col==1?left:right;
        double end=col==0?left:Mode==2 && col==1?right:1;
        return new(frame.Display,x,lower?top:0,end-x,Mode!=3?1:lower?1-top:top,1);
    }
}
