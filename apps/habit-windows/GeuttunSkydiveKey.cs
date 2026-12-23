using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace ProPig.Habits;

// An inherited, private request/reply stream for a local hardware surface.
// There is no public activation URI, listener or unattended start verb.
internal sealed class GeuttunSkydiveKey(Func<SkydiveWindow> read,
    Func<SkydiveWindow, Func<bool>, Task<string>> press, Func<long> clock)
{
    private SkydiveWindow displayed;
    private long observedAt, blockedUntil;
    private static int Code(SkydiveWindow value) => GeuttunSkydiveCommand.Reading(value);

    internal async Task<string> Reply(string line, Func<bool> connected)
    {
        if (line == "?")
        {
            displayed = default;
            long start = clock();
            var fresh = read();
            if (clock() - start < 1500)
            {
                displayed = fresh;
                observedAt = start;
            }
            return $"state {Code(displayed)}";
        }

        var expected = displayed;
        displayed = default; // Every attempt consumes the observation, including a rejected press.
        if (expected.State == SkydiveState.Unknown || line != $"press {Code(expected)}" ||
            clock() - observedAt >= 1500 || !connected())
            return "changed 4";
        if (clock() < blockedUntil) return $"busy {Code(expected)}";
        string result;
        try { result = await press(expected, connected); }
        finally { blockedUntil = clock() + 500; }
        // One missing reading must not turn a finished press into an error on the key.
        var current = read();
        for (int i = 0; i < 4 && current.State == SkydiveState.Unknown; i++)
        {
            await Task.Delay(60);
            current = read();
        }
        var status = result switch
        {
            GeuttunDeckSkydive.Busy => "busy",
            GeuttunDeckSkydive.Changed => "changed",
            _ when result.StartsWith('✓') && current.State != SkydiveState.Unknown &&
                current.Working != expected.Working => "ok",
            _ => "error"
        };
        return $"{status} {Code(current)}";
    }

    // A hardware key displays the last reply, so it can lag behind a dismissed
    // input bar. A closed, replaced or already active bar revokes that start.
    internal static Task<string> StartMiraBox(GeuttunDeckSkydive controller, SkydiveWindow expected,
        Func<bool> live, Func<SkydiveWindow> read, Func<string> launch,
        Func<SkydiveWindow, Func<bool>, MicTap> tap, Func<SkydiveWindow, Func<bool>, MicTap> idle)
    {
        if (expected.State is not (SkydiveState.Open or SkydiveState.Closed) || !live() || read() != expected)
            return Task.FromResult(GeuttunDeckSkydive.Changed);
        return controller.Press(expected, live, launch, tap, _ => { }, idleCommand: idle);
    }

    // The host closes the streams when its key goes away. Never retain a gesture
    // after EOF, process exit, desktop lock, or an unexpected queued command.
    internal static int Run(string client)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 4;
        try
        {
            using var owner = TrustedOwner(client);
            if (owner == null) return 4;
            SkydiveWindow Read() => GeuttunSkydiveCommand.Interactive() && !owner.HasExited
                ? WindowsLaunchMonitor.ReadSkydive() : default;
            var controller = new GeuttunDeckSkydive(Read,
                w => WindowsLaunchMonitor.ActivateSkydive(w, w.State == SkydiveState.Closed, ended: true))
            {
                Limits = GeuttunDeckSkydive.DeviceKey,
                MicIdle = w => WindowsLaunchMonitor.SkydiveMic(w),
                SessionLeft = WindowsLaunchMonitor.SessionWindows,
                Report = line => GeuttunSkydiveLog.Append(client, line)
            };
            Task<string> Press(SkydiveWindow expected, Func<bool> live)
            {
                if (client == "mirabox" && !expected.Working)
                {
                    var delivery = new WindowsLaunchMonitor.DeckMicDelivery(
                        hardware: WindowsLaunchMonitor.MiraBoxFocus.Read());
                    return GeuttunSkydiveCommand.FromDeck(() => StartMiraBox(controller, expected, live, Read,
                        GeuttunSkydiveCommand.LaunchOfficial, delivery.Tap, delivery.RequestIdle));
                }
                return GeuttunSkydiveCommand.FromDeck(() => controller.Press(expected, live,
                    GeuttunSkydiveCommand.LaunchOfficial, WindowsLaunchMonitor.TapSkydive, _ => { }), stop: expected.Working);
            }
            var key = new GeuttunSkydiveKey(Read, Press, () => Environment.TickCount64);
            return Serve(key, ReadRequest, s => { Console.WriteLine(s); Console.Out.Flush(); },
                () => !owner.HasExited && GeuttunSkydiveCommand.Interactive());
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException or ArgumentException or COMException or TimeoutException or OperationCanceledException
            or ManagementException)
        {
            return 4;
        }
    }

    internal static int Serve(GeuttunSkydiveKey key, Func<string?> receive, Action<string> send, Func<bool> interactive)
    {
        var line = receive();
        while (line != null)
        {
            if (line is not ("?" or "press 10" or "press 11" or "press 12" or "press 13" or "press 14"))
                return 4;
            // One in-flight press, no action queue. EOF also revokes the pending
            // microphone gesture if the client is hidden or disconnected.
            var next = line == "?" ? null : Task.Run(receive);
            bool Connected() => next is not { IsCompleted: true } && interactive();
            send(key.Reply(line, Connected).GetAwaiter().GetResult());
            line = next == null ? receive() : next.GetAwaiter().GetResult();
            if (next != null && line is not (null or "?")) return 4;
        }
        return 0;
    }

    private static string? ReadRequest()
    {
        Span<char> buf = stackalloc char[10];
        for (int i = 0; i < buf.Length; i++)
        {
            int c = Console.Read();
            if (c < 0) return null;
            if (c == '\n') return new string(buf[..(i > 0 && buf[i - 1] == '\r' ? i - 1 : i)]);
            if (c > 127) return null;
            buf[i] = (char)c;
        }
        return null;
    }

    // Limit this additional entry to the local companion copy. Both Stream Dock's
    // bundled runtime and its parent must match, not an arbitrary Node process.
    private static Process? TrustedOwner(string client)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string dock = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "StreamDock");
        if (!string.Equals(Environment.ProcessPath, Path.Combine(local, "ProPig", "SkydiveKey", "ProPig.Habits.exe"),
                StringComparison.OrdinalIgnoreCase)) return null;
        var path = client switch
        {
            "xeneon" => Path.Combine(local, "XeneonPage56", "Dashboard", "Run", "XeneonDashboard.exe"),
            "mirabox" => Path.Combine(dock, "node", "node20.exe"),
            _ => null
        };
        if (path == null) return null;
        using var self = Process.GetCurrentProcess();
        var parent = Parent(self, path);
        if (parent == null || client == "xeneon") return parent;
        using var host = Parent(parent, Path.Combine(dock, "StreamDock.exe"));
        if (host != null && IsSkydivePlugin(parent)) return parent;
        parent.Dispose();
        return null;
    }

    private static bool IsSkydivePlugin(Process runtime)
    {
        // Other plugins run under the very same Node host. Verify the entry
        // script once on connection. Never log the launch arguments.
        var script = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HotSpot", "StreamDock", "plugins", "com.local.mirabox.skydive.sdPlugin", "plugin", "index.js");
        using var query = new ManagementObjectSearcher(
            $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {runtime.Id}");
        using var rows = query.Get();
        foreach (ManagementBaseObject row in rows)
        {
            using (row)
            {
                if (row["CommandLine"] is not string command) return false;
                var argv = CommandLineToArgvW(command, out int count);
                if (argv == 0) return false;
                try
                {
                    return count >= 2 && string.Equals(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)),
                        script, StringComparison.OrdinalIgnoreCase);
                }
                finally { LocalFree(argv); }
            }
        }
        return false;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    private static Process? Parent(Process child, string expected)
    {
        const uint processes = 2;
        var snapshot = CreateToolhelp32Snapshot(processes, 0);
        if (snapshot == -1) return null;
        try
        {
            var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
            if (!Process32First(snapshot, ref entry)) return null;
            do
            {
                if (entry.Id != child.Id) continue;
                var candidate = Process.GetProcessById((int)entry.ParentId);
                if (candidate.SessionId == child.SessionId && candidate.StartTime <= child.StartTime &&
                    string.Equals(candidate.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase))
                    return candidate;
                candidate.Dispose();
                return null;
            } while (Process32Next(snapshot, ref entry));
        }
        finally { CloseHandle(snapshot); }
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage, Id;
        public nuint HeapId;
        public uint ModuleId, Threads, ParentId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
    }
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint flags, uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32First(nint snapshot, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32Next(nint snapshot, ref Entry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
