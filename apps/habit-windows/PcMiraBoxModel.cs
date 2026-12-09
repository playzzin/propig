namespace ProPig.Habits;

internal enum MiraBoxFamily { XL, N4 }
internal enum MiraBoxKnob { None, Scene, Volume }

internal static class PcMiraBoxModel
{
    internal const int N4Keys = 10, N4Knobs = 4;
    internal static string WidgetName(MiraBoxFamily family) => family == MiraBoxFamily.N4 ? "그뚠n4" : "그뚠xl";
    internal static bool IsDeck(DesktopSurface? surface) => surface is DesktopSurface.MiraBox or DesktopSurface.MiraBoxN4;
    internal static MiraBoxFamily ForSurface(DesktopSurface surface) =>
        surface == DesktopSurface.MiraBoxN4 ? MiraBoxFamily.N4 : MiraBoxFamily.XL;

    // Device UUIDs from Stream Dock and physical USB parents from the vendor's Device SDK.
    internal static (MiraBoxFamily Family, string UsbId)? Identify(string model) => model.ToUpperInvariant() switch
    {
        "XL" => (MiraBoxFamily.XL, "VID_5548&PID_1028"),
        "N4" or "MBOX-N4" or "MBOXN4" => (MiraBoxFamily.N4, "VID_6602&PID_1001"),
        "N4E" or "N4 E" or "MBOX-N4 E" or "MBOX-N4E" => (MiraBoxFamily.N4, "VID_6603&PID_1007"),
        "N4PRO" or "N4 PRO" or "MBOX-N4PRO" => (MiraBoxFamily.N4, "VID_5548&PID_1008"),
        "N4PROE" or "N4 PRO E" or "MBOX-N4PROE" => (MiraBoxFamily.N4, "VID_5548&PID_1021"),
        _ => null
    };

    // N4 counts upward from the knobs: row 2 is the upper LCD row, row 1 is the lower one.
    // Row 0 is reserved for knobs, whose assigned action is checked separately from LCD keys.
    internal static int Slot(MiraBoxFamily family, int x, int y) => family switch
    {
        MiraBoxFamily.XL when x is >= 0 and < 8 && y is >= 0 and < 4 => y * 8 + x,
        MiraBoxFamily.N4 when x is >= 0 and < 5 && y is 1 or 2 => (2 - y) * 5 + x,
        MiraBoxFamily.N4 when x is >= 0 and < N4Knobs && y == 0 => N4Keys + x,
        _ => -1
    };
}
