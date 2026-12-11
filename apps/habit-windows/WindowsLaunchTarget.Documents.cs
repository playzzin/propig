using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

internal sealed partial record WindowsLaunchTarget
{
    internal string? Document { get; init; }
    internal string? InternetAddress { get; init; }
    internal bool ComputerFolder { get; init; }
    internal string DeckAction => InternetAddress != null ? "web" : Document != null ? "file" : Folder != null || ComputerFolder ? "folder" : "app";
    private static bool NeedsRecall(FileAttributes attrs) => ((uint)attrs & (0x1000 | 0x40000 | 0x400000)) != 0;

    private static bool ReadableDocument(string path, FileIdentity expected)
    {
        if (AssocIsDangerous(path)) return false;
        using var reader = OpenRegular(path, expected, 0x80000000, 7); // Test real read access, including exclusive file locks.
        return reader != null;
    }

    // Only direct local files. OPEN_NO_RECALL avoids intentionally hydrating an offline placeholder.
    private static SafeFileHandle? OpenRegular(string path, FileIdentity expected, uint access, uint share)
    {
        var handle = CreateFile(path, access, share, 0, 3, 0x00300000, 0); // OPEN_REPARSE_POINT | OPEN_NO_RECALL.
        if (TryIdentity(handle, out var actual, out var attrs) && actual == expected && !NeedsRecall(attrs) &&
            (attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0) return handle;
        handle.Dispose();
        return null;
    }

    private static FileStream? OpenMetadataFile(string path, FileIdentity identity)
    {
        var handle = OpenRegular(path, identity, 0x80000000, 1);
        return handle == null ? null : new(handle, FileAccess.Read);
    }

    internal FileStream? OpenDocumentPreview() => Document != null && Identity.Size is > 0 and <= 4 * 1024 * 1024 &&
        LocalPath(Document, allowPercent: true) != null ? OpenMetadataFile(Document, Identity) : null;

    internal IDisposable? PinAppIcon() => DeckAction == "app" && !Packaged && Alias == null && Identity.Size is > 0 and <= 256 * 1024 * 1024 &&
        LocalPath(Executable, allowPercent: true) != null ? OpenRegular(Executable, Identity, 0x80000000, 1) : null;

    internal IDisposable? PinDocument()
    {
        if (Document == null || LocalPath(Document, allowPercent: true) == null) return null;
        var doc = OpenRegular(Document, Identity, 0x80000000, 3); // Pin against deletion/rename only through ShellExecute, allow the viewer to open it.
        if (doc == null) return null;
        if (Shortcut == null) return doc;
        if (ShortcutIdentity is { } id && LocalPath(Shortcut, allowPercent: true) != null && OpenRegular(Shortcut, id, 0x80000000, 1) is {} link)
            return new Held(doc, link);
        doc.Dispose();
        return null;
    }

    private sealed class Held(IDisposable file, IDisposable link) : IDisposable
    {
        public void Dispose() { try { link.Dispose(); } finally { file.Dispose(); } }
    }

    private static WindowsLaunchTarget? ReadInternetShortcut(string path, FileIdentity identity)
    {
        if (identity.Size is < 1 or > 32768) return null;
        using var file = OpenMetadataFile(path, identity);
        if (file == null) return null;
        var bytes = new byte[(int)identity.Size];
        file.ReadExactly(bytes);
        string source;
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            source = reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            // Older Explorer-created shortcuts may use the local Windows ANSI code page.
            if (CodePagesEncodingProvider.Instance.GetEncoding(0) is not { } ansi) return null;
            source = ansi.GetString(bytes);
        }
        if (source.Contains('\0')) return null;
        bool inShortcut = false;
        Uri? url = null;
        using var lines = new StringReader(source);
        while (lines.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inShortcut = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inShortcut || line.IndexOf('=') is not (> 0 and var split) ||
                !line[..split].Trim().Equals("URL", StringComparison.OrdinalIgnoreCase)) continue;
            if (url != null || GeuttunDeckDropTargets.Web(line[(split + 1)..].Trim()) is not { } valid) return null;
            url = valid;
        }
        return url == null ? null : new WindowsLaunchTarget(path, null, null, null, null, null, identity) { InternetAddress = url.AbsoluteUri };
    }

    // Exactly the Windows "This PC" location. Do not accept arbitrary shell verbs, namespaces, or explorer arguments.
    private static readonly Guid ComputerFolderId = new("0AC0837C-BBF8-452A-850D-79D08E667CA7");
    private static bool IsComputerName(string name) => name.Equals("shell:MyComputerFolder", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", StringComparison.OrdinalIgnoreCase);
    private static WindowsLaunchTarget Computer() => new(Explorer, null, null, null, null, null, default) { ComputerFolder = true };
    private static bool IsComputerFolder(IShellLink shortcut)
    {
        shortcut.GetIdList(out var child);
        if (child == 0) return false;
        try
        {
            if (SHGetKnownFolderIDList(in ComputerFolderId, 0, 0, out var known) < 0) return false;
            try { return ILIsEqual(known, child); }
            finally { Marshal.FreeCoTaskMem(known); }
        }
        finally { Marshal.FreeCoTaskMem(child); }
    }

    internal static string? DocumentOpenProblem(string path)
    {
        const string missing = "이 파일 형식을 열 기본 앱이 없습니다. Windows 설정에서 기본 앱을 선택해 주세요.";
        var ext = Path.GetExtension(path);
        if (ext.Length == 0) return missing;
        var buffer = new StringBuilder(2048);
        uint n = (uint)buffer.Capacity;
        if (AssocQueryStringW(0x1000, 2, ext, "open", buffer, ref n) == 0)
        {
            string exe = buffer.ToString();
            if (Path.GetFileName(exe).Equals("OpenWith.exe", StringComparison.OrdinalIgnoreCase)) return missing;
            if (!GeuttunDeckDropTargets.IsLocalShape(exe) || Interpreter(Path.GetFileNameWithoutExtension(exe)))
                return "이 형식은 명령 실행기나 로컬에서 확인할 수 없는 앱에 연결되어 있어 열 수 없습니다.";
            return null;
        }
        buffer.Clear(); n = (uint)buffer.Capacity;
        // Registered Windows applications can handle documents through the shell's DelegateExecute contract.
        return AssocQueryStringW(0x1000, 18, ext, "open", buffer, ref n) == 0 && Guid.TryParse(buffer.ToString(), out _) ? null : missing;
    }

    private static bool Interpreter(string name) => name.ToLowerInvariant() is
        "cmd" or "powershell" or "powershell_ise" or "pwsh" or "wscript" or "cscript" or "mshta" or "rundll32" or "regsvr32" or
        "reg" or "regedit" or "msiexec" or "wsl" or "bash" or "sh" or "python" or "pythonw" or "py" or "node" or "deno" or
        "ruby" or "perl" or "java" or "javaw" or "msbuild" or "dotnet" or "installutil" or "hh" or "mmc";

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool AssocIsDangerous(string path);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int AssocQueryStringW(
        uint flags, uint value, string association, string verb, StringBuilder output, ref uint size);
    [DllImport("shell32.dll")] private static extern bool ILIsEqual(nint first, nint second);
}
