using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace ProPig.Habits;

// Read artwork on explicit registration only. The embedded PNG or bounded GIF paints without reopening its source.
internal static class GeuttunDeckRegistrationArtwork
{
    internal static GeuttunDeckKey Apply(GeuttunDeckKey draft, WindowsLaunchTarget target)
    {
        if (draft.Action is not ("app" or "file")) return draft; // Keep built-in web brand artwork and folder styling.
        var ext = Path.GetExtension(target.Document ?? "").ToLowerInvariant();
        var (color, icon) = draft.Action == "app" ? (draft.Color, draft.Icon) : ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".ico" or ".webp" or ".avif" or ".tif" or ".tiff" or ".heic" => ("#584165", "star"),
            ".mp3" or ".wav" or ".flac" or ".aac" or ".m4a" or ".ogg" or ".opus" or ".mid" => ("#1B5650", "music"),
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" or ".m4v" => ("#384D70", "app"),
            ".xls" or ".xlsx" or ".csv" or ".ods" or ".tsv" => ("#276047", "chart"),
            ".pdf" => ("#71413C", "note"),
            ".ppt" or ".pptx" or ".odp" => ("#70502F", "grid"),
            ".zip" or ".7z" or ".rar" or ".gz" or ".tar" => ("#655532", "folder"),
            _ => ("#354869", "note")
        };
        try
        {
            string? image = null;
            if (target.Document is not null && GeuttunDeckArtwork.CanImportExtension(ext, legacyFormats: true))
            {
                using var source = target.OpenDocumentPreview();
                if (source != null)
                {
                    try { image = GeuttunDeckArtwork.Import(source, legacyFormats: true); }
                    catch (Exception error) when (Recoverable(error)) { /* Otherwise use the extension badge. */ }
                }
            }
            else if (draft.Action == "app") image = AppIcon(target);
            if (image == null)
            {
                var suffix = string.Concat(ext.TrimStart('.').Where(char.IsAsciiLetterOrDigit).Take(6)).ToUpperInvariant();
                image = Badge(draft.Action == "app" ? "APP" : suffix.Length > 0 ? suffix : "FILE", color);
            }
            return draft with { Image = image, Color = color, Icon = icon };
        }
        catch (Exception error) when (Recoverable(error)) { return draft with { Color = color, Icon = icon }; }
    }

    private static string? AppIcon(WindowsLaunchTarget target)
    {
        if (target.ShortcutArtwork() is { } artwork) return artwork;
        using var verified = target.PinAppIcon();
        if (verified == null) return null;
        // Ask User32 for the explicitly verified local executable's icon resource. Never consult shell extensions,
        // network resources or a thumbnail provider.
        var copied = PrivateExtractIconsW(target.Executable, 0, 96, 96, out var handle, out _, 1, 0);
        try
        {
            if (copied is 0 or uint.MaxValue || handle == 0) return null;
            using var icon = Icon.FromHandle(handle);
            using var bitmap = icon.ToBitmap();
            return Thumbnail(bitmap);
        }
        finally { if (handle != 0) DestroyIcon(handle); }
    }

    private static string Badge(string label, string color)
    {
        using var bitmap = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var paper = new SolidBrush(Color.FromArgb(251, 249, 246));
            using var fold = new SolidBrush(Color.FromArgb(172, 183, 192));
            using var stripe = new SolidBrush(ColorTranslator.FromHtml(color));
            using var ink = new SolidBrush(Color.White);
            g.FillPolygon(paper, [new Point(16, 5), new Point(59, 5), new Point(80, 26), new Point(80, 89), new Point(16, 89)]);
            g.FillPolygon(fold, [new Point(59, 5), new Point(80, 26), new Point(59, 26)]);
            g.FillRectangle(stripe, 7, 41, 82, 33);
            using var face = new Font("Segoe UI", label.Length > 4 ? 16 : 21, FontStyle.Bold, GraphicsUnit.Pixel);
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(label, face, ink, new RectangleF(7, 40, 82, 34), center);
        }
        return Thumbnail(bitmap);
    }

    private static string Thumbnail(Bitmap bitmap)
    {
        using var bytes = new MemoryStream(); bitmap.Save(bytes, ImageFormat.Png); bytes.Position = 0;
        return GeuttunDeckArtwork.Import(bytes);
    }

    private static bool Recoverable(Exception error) => error is IOException or InvalidDataException or ArgumentException or
        UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ExternalException or System.Security.SecurityException;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, out nint icon, out uint id, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
