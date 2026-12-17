using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ProPig.Habits;

// Local to the desktop reader. None of these launch values become key or snapshot fields.
internal sealed partial record WindowsLaunchTarget(string Executable, string? Folder, string? AppId, string? Package,
    string? Arguments, string? WorkingDirectory, WindowsLaunchTarget.FileIdentity Identity)
{
    private const string AppsFolder = @"shell:AppsFolder\";
    private const string AppsFolderPidl = @"::{4234d49b-0245-4df3-b780-3893943456e1}\";
    private static readonly Guid AppsFolderId = new("1E87508D-89C2-42F0-8A7E-645A0F50CA58");
    private static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
    private static readonly Regex AppIdShape = new(@"\A[A-Za-z0-9.-]+_[A-Za-z0-9]{13}![A-Za-z0-9.-]+\z", RegexOptions.CultureInvariant);

    internal string? Shortcut { get; init; }
    internal string? Alias { get; init; }
    internal string? ShortcutHash { get; init; }
    internal FileIdentity? ShortcutIdentity { get; init; }
    internal FileIdentity? WorkingIdentity { get; init; }
    internal bool Packaged => Package != null;

    internal static uint ActivatePackage(string appId)
    {
        var activation = (IApplicationActivationManager)new ApplicationActivationManager();
        try
        {
            CoAllowSetForegroundWindow(activation, 0);
            activation.ActivateApplication(appId, null, 0, out var processId);
            return processId;
        }
        finally { Marshal.ReleaseComObject(activation); }
    }

    internal ProcessStartInfo StartInfo()
    {
        if (Document is string document) return new(document) { UseShellExecute = true, Verb = "open" };
        var start = new ProcessStartInfo(Executable) { UseShellExecute = false, WorkingDirectory = WorkingDirectory ?? "" };
        if (ComputerFolder) start.ArgumentList.Add("shell:MyComputerFolder");
        else if (Folder != null) start.ArgumentList.Add(Folder);
        else if (Packaged) start.ArgumentList.Add(AppsFolder + AppId);
        else if (Arguments != null) foreach (var argument in ParseArguments(Arguments)) start.ArgumentList.Add(argument);
        return start;
    }

    internal static WindowsLaunchTarget? Resolve(string? value) => ResolveCore(value, deck: false);

    internal static WindowsLaunchTarget? ResolveDeckPath(string value) => GeuttunDeckDropTargets.IsLocalShape(value)
        ? ResolveCore(value, deck: true) : null;

    private static WindowsLaunchTarget? ResolveCore(string? value, bool deck, Action<string>? problem = null)
    {
        if (value is not { Length: > 0 and <= 2048 } || value.Any(char.IsControl)) return null;
        try
        {
            var expanded = deck ? value : Environment.ExpandEnvironmentVariables(value.Trim());
            return AppIdFromPath(expanded) is { } app ? RegisteredApp(app) : ResolvePath(expanded, allowShortcut: true, deck, problem);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            COMException or InvalidOperationException or NotSupportedException or Win32Exception or System.Security.SecurityException or
            Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; }
    }

    private static WindowsLaunchTarget? ResolvePath(string value, bool allowShortcut, bool deck = false, Action<string>? problem = null)
    {
        if (deck && !GeuttunDeckDropTargets.IsLocalShape(value)) return null;
        var path = LocalPath(value, allowPercent: deck);
        if (path == null) return null;
        using var handle = OpenLocal(path);
        if (!TryIdentity(handle, out var identity, out var attributes) || deck && NeedsRecall(attributes)) return null;
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            return AliasApp(path, handle) is { } appId && RegisteredApp(appId) is { } alias ? alias with { Alias = path, Identity = identity } : null;
        if (attributes.HasFlag(FileAttributes.Directory))
            return new(Explorer, path, null, null, null, null, identity);
        if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && GetBinaryType(path, out var type) && type is 0 or 6)
            return new(path, null, null, null, null, Path.GetDirectoryName(path), identity);
        if (allowShortcut && Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return ResolveShortcut(path, identity, deck, problem);
        if (!deck) return null;
        if (Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase))
            return ReadInternetShortcut(path, identity);
        return GeuttunDeckDropTargets.IsDocumentShape(path) && ReadableDocument(path, identity)
            ? new WindowsLaunchTarget(path, null, null, null, null, null, identity) { Document = path } : null;
    }

    private static string? LocalPath(string value, bool allowPercent = false)
    {
        if (value.Length is < 3 or > 2048 || !char.IsAsciiLetter(value[0]) || value[1] != ':' || value[2] is not ('\\' or '/') ||
            value.AsSpan(2).ContainsAny(":\"<>|*?") || !allowPercent && value.Contains('%') || value.Any(char.IsControl)) return null;
        if (value[3..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Any(part =>
            part is not ("." or "..") && part[^1] is '.' or ' ')) return null;
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        var root = Path.GetPathRoot(path)!;
        if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram)) return null;
        // Reject directory reparse points before opening the leaf, so a junction/symlink cannot lead to a remote share.
        var parent = root;
        foreach (var part in path[root.Length..].Split('\\').SkipLast(1))
        {
            parent = Path.Combine(parent, part);
            if ((File.GetAttributes(parent) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory) return null;
        }
        return path;
    }

    private static SafeFileHandle OpenLocal(string path) => CreateFile(path, 0x80, 7, 0, 3, 0x02200000, 0);
    // FILE_READ_ATTRIBUTES, share read/write/delete, OPEN_EXISTING, BACKUP_SEMANTICS | OPEN_REPARSE_POINT.

    internal readonly record struct FileIdentity(uint Volume, ulong Index, long Changed, ulong Size, long Created);

    internal static FileIdentity? ReadFileIdentity(string path)
    {
        // FileStream handles long local paths even when the host has not
        // opted in to long Win32 paths. Re-open the very same path when
        // verifying a staged profile. Keep the reparse-point checks intact.
        if (path.Length >= 260 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
            path = @"\\?\" + Path.GetFullPath(path);
        using var handle = OpenLocal(path);
        return ReadFileIdentity(handle);
    }

    internal static FileIdentity? ReadFileIdentity(SafeFileHandle handle) =>
        TryIdentity(handle, out var id, out var attributes) &&
        (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0 ? id : null;

    private static bool TryIdentity(SafeFileHandle handle, out FileIdentity identity, out FileAttributes attributes)
    {
        identity = default;
        attributes = default;
        if (handle.IsInvalid || GetFileType(handle) != 1 || !GetFileInformationByHandle(handle, out var info)) return false;
        attributes = info.Attributes;
        // Directory changes to contents do not change the directory being opened.
        var changed = 0L;
        if (!attributes.HasFlag(FileAttributes.Directory))
        {
            if (!GetFileInformationByHandleEx(handle, 0, out var basic, (uint)Marshal.SizeOf<FileBasicInfo>())) return false;
            changed = basic.ChangeTime;
        }
        identity = new(info.Volume, (ulong)info.IndexHigh << 32 | info.IndexLow, changed,
            (ulong)info.SizeHigh << 32 | info.SizeLow, (long)info.CreationHigh << 32 | info.CreationLow);
        return true;
    }

    private static WindowsLaunchTarget? ResolveShortcut(string path, FileIdentity identity, bool deck, Action<string>? problem)
    {
        if (identity.Size is < 76 or > 1024 * 1024) return null;
        // Keep the file stable while Windows reads its metadata. The hash also fingerprints authored settings.
        using var stream = deck ? OpenMetadataFile(path, identity) : File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream == null || !TryIdentity(stream.SafeFileHandle, out var opened, out _) || opened != identity) return null;
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        var link = (IShellLink)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var buffer = new StringBuilder(32768);
            if (link.GetPath(buffer, buffer.Capacity, 0, 4) < 0) return null; // SLGP_RAWPATH; do not resolve or repair the shortcut.
            var rawPath = Environment.ExpandEnvironmentVariables(buffer.ToString());
            buffer.Clear();
            link.GetArguments(buffer, buffer.Capacity);
            var rawArgs = buffer.ToString();
            if (rawArgs.Length > 8192 || rawArgs.Any(char.IsControl)) return null;
            var args = ParseArguments(rawArgs);
            WindowsLaunchTarget? target;
            if (rawPath.Length == 0)
            {
                target = args.Length == 0 && deck && IsComputerFolder(link) ? Computer() :
                    args.Length == 0 && ShortcutApp(link) is { } id ? RegisteredApp(id) : null;
            }
            else if (deck && args.Length == 0 && IsComputerName(rawPath)) target = Computer();
            else if (AppIdFromPath(rawPath) is { } id)
            {
                target = args.Length == 0 ? RegisteredApp(id) : null;
            }
            else
            {
                target = ResolvePath(rawPath, allowShortcut: false, deck);
                if (target?.Executable.Equals(Explorer, StringComparison.OrdinalIgnoreCase) == true && target.Folder == null && args.Length != 0)
                {
                    if (args is not [var explorerArgument]) return null;
                    target = deck && IsComputerName(explorerArgument) ? Computer() :
                        AppIdFromPath(explorerArgument) is { } explorerApp ? RegisteredApp(explorerApp) :
                        ResolvePath(Environment.ExpandEnvironmentVariables(explorerArgument), allowShortcut: false) is { Folder: not null } folder ? folder : null;
                    args = [];
                }
            }
            if (target == null) return null;
            if (args.Length != 0 && (target.Folder != null || target.Packaged || deck && !DesktopAppOptions(target, args)))
            {
                problem?.Invoke("이 바로가기의 실행 옵션은 지원하지 않아요. 원본 프로그램(.exe)을 놓아 주세요.");
                return null;
            }
            if (target.Folder == null && !target.Packaged && target.Document == null && target.InternetAddress == null && !target.ComputerFolder)
            {
                buffer.Clear();
                link.GetWorkingDirectory(buffer, buffer.Capacity);
                if (buffer.Length > 0)
                {
                    var working = ResolvePath(Environment.ExpandEnvironmentVariables(buffer.ToString()), allowShortcut: false);
                    if (working?.Folder == null)
                    {
                        problem?.Invoke("바로가기의 ‘시작 위치’ 폴더를 찾을 수 없어요. 바로가기 속성을 확인해 주세요.");
                        return null;
                    }
                    target = target with { WorkingDirectory = working.Folder, WorkingIdentity = working.Identity };
                }
                target = target with { Arguments = args.Length == 0 ? null : rawArgs, AppId = WindowsLaunchMonitor.ShortcutAppId(path),
                    ShortcutIcon = deck ? LocalShortcutIcon(link) : null };
            }
            return target with { Shortcut = path, ShortcutHash = hash, ShortcutIdentity = identity };
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    private static string? ShortcutApp(IShellLink link)
    {
        link.GetIdList(out var idl);
        if (idl == 0) return null;
        try
        {
            if (SHGetKnownFolderIDList(in AppsFolderId, 0, 0, out var root) < 0) return null;
            try { if (!ILIsParent(root, idl, true)) return null; }
            finally { Marshal.FreeCoTaskMem(root); }
            if (SHGetNameFromIDList(idl, 0x80028000, out var name) < 0) return null; // SIGDN_DESKTOPABSOLUTEPARSING
            try
            {
                var path = Marshal.PtrToStringUni(name);
                return path?.StartsWith(AppsFolderPidl, StringComparison.OrdinalIgnoreCase) == true
                    ? path[AppsFolderPidl.Length..] : AppIdFromPath(path) ?? path;
            }
            finally { Marshal.FreeCoTaskMem(name); }
        }
        finally { Marshal.FreeCoTaskMem(idl); }
    }

    private static string? AppIdFromPath(string? value) => value?.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase) == true
        ? value[AppsFolder.Length..] : null;

    private static WindowsLaunchTarget? RegisteredApp(string id)
    {
        if (id.Length > 255 || !AppIdShape.IsMatch(id)) return null;
        object? shell = null, folder = null, item = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null || (shell = Activator.CreateInstance(type)) == null) return null;
            folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
            if (folder == null || (item = ((dynamic)folder).ParseName(id)) == null) return null;
            dynamic registered = item;
            string? exact = registered.ExtendedProperty("System.AppUserModel.ID");
            string? family = registered.ExtendedProperty("System.AppUserModel.PackageFamilyName");
            string? package = registered.ExtendedProperty("System.AppUserModel.PackageFullName");
            return string.Equals(exact, id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(family, id[..id.IndexOf('!')], StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(package)
                ? new(Explorer, null, exact, package, null, null, default) : null;
        }
        finally
        {
            if (item != null) Marshal.ReleaseComObject(item);
            if (folder != null) Marshal.ReleaseComObject(folder);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
    }

    private static string? AliasApp(string path, SafeFileHandle handle)
    {
        if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var data = new byte[16 * 1024];
        if (!DeviceIoControl(handle, 0x900A8, 0, 0, data, data.Length, out var size, 0) || size < 20 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x8000001B || // IO_REPARSE_TAG_APPEXECLINK
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != 3 || (size & 1) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4)) != size - 8) return null;
        var entries = Encoding.Unicode.GetString(data, 12, size - 12).Split('\0');
        // Use the registered identity. The executable path stored in the alias is not a launch input.
        return entries.Length == 5 && entries[^1].Length == 0 && entries[1].IndexOf('!') > 0 &&
            entries[1].StartsWith(entries[0] + "!", StringComparison.OrdinalIgnoreCase) ? entries[1] : null;
    }

    private static string[] ParseArguments(string arguments)
    {
        if (arguments.Length == 0) return [];
        // A dummy argv[0] gives the remaining tokens Windows' normal argument parsing rules.
        var values = CommandLineToArgvW("app " + arguments, out var count);
        if (values == 0) throw new Win32Exception();
        try
        {
            return Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(values, i * IntPtr.Size))!).ToArray();
        }
        finally { LocalFree(values); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public FileAttributes Attributes;
        public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
            Volume, SizeHigh, SizeLow, LinkCount, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo { public long Creation, Access, Write, ChangeTime; public uint Attributes; }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;

    [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, uint options, out uint processId);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, nint findData, uint flags);
        void GetIdList(out nint idl);
        void SetIdList(nint idl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(SafeFileHandle handle);
    [DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out FileBasicInfo info, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetBinaryType(string path, out uint type);
    [DllImport("kernel32.dll")] private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, nint input,
        int inputSize, [Out] byte[] output, int outputSize, out int size, nint overlapped);
    [DllImport("shell32.dll")] private static extern int SHGetNameFromIDList(nint idl, uint format, out nint name);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderIDList(in Guid id, uint flags, nint token, out nint idl);
    [DllImport("shell32.dll")] private static extern bool ILIsParent(nint parent, nint child, bool immediate);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CommandLineToArgvW(string arguments, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint handle);
    [DllImport("ole32.dll")] private static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object activation, nint reserved);
}
