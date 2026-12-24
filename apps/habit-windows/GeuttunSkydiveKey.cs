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
    // The device side drops a helper that leaves a question open for 1.45 seconds and starts another one. On a busy
    // PC that start takes about as long again, so a single slow Windows query used to end in a key that did not come
    // up any more. No question waits for such a query now: it goes on for the next question, and the last reading
    // answers as long as it is recent. After that the state is unknown.
    // A query that never ends would leave it unknown for good, so this helper then makes way for a new one.
    internal const int Soon = 250, Late = 900, Recent = 3000, Stuck = 10_000;
    // What the start of this process has left of the time for the first answer.
    internal int First { get; init; } = Late;
    // One line for a press that came to nothing here. Finished presses report themselves.
    internal Action<string>? Refused { get; init; }

    private SkydiveWindow displayed, last;
    private long lastAt, begun, blockedUntil;
    private bool asked;
    private Task<(SkydiveWindow Seen, long At)>? reading;
    private static int Code(SkydiveWindow value) => GeuttunSkydiveCommand.Reading(value);

    private async Task<SkydiveWindow> Look()
    {
        if (reading == null)
        {
            begun = clock();
            reading = Task.Run(() => { long at = clock(); return (read(), at); });
        }
        else if (clock() - begun >= Stuck) throw new TimeoutException();
        bool recent = last.State != SkydiveState.Unknown && clock() - lastAt < Recent;
        int patience = recent ? Soon : asked ? Late : First;
        asked = true;
        try
        {
            var (seen, at) = await reading.WaitAsync(TimeSpan.FromMilliseconds(patience));
            reading = null;
            // One query that Windows could not answer says nothing about the app.
            if (seen.State != SkydiveState.Unknown || !recent) (last, lastAt) = (seen, at);
        }
        catch (TimeoutException) when (reading is { IsCompleted: false }) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or TimeoutException or
            System.ComponentModel.Win32Exception or InvalidOperationException) { reading = null; }
        return clock() - lastAt < Recent ? last : default;
    }

    internal async Task<string> Reply(string line, Func<bool> connected)
    {
        if (line == "?") return $"state {Code(displayed = await Look())}";

        var expected = displayed;
        displayed = default; // Every attempt consumes the observation, including a rejected press.
        long age = clock() - lastAt;
        string? obstacle = expected.State == SkydiveState.Unknown ? "unread" : line != $"press {Code(expected)}" ? "other-state" :
            age >= Recent ? "stale" : !connected() ? "disconnected" : null;
        if (obstacle != null)
        {
            Refuse(obstacle);
            return "changed 4";
        }
        if (clock() < blockedUntil)
        {
            Refuse("bounce");
            return $"busy {Code(expected)}";
        }
        string result;
        try { result = await press(expected, connected); }
        finally
        {
            blockedUntil = clock() + 500;
            // Whatever was read before or during the press is out of date.
            reading = null;
            last = default;
        }
        if (result == GeuttunDeckSkydive.Busy) Refuse("busy");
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
            // The key then shows the bar that waits for the user, and no error.
            GeuttunDeckSkydive.BarOnly when current.State == SkydiveState.Open => "ok",
            _ when result.StartsWith('✓') && current.State != SkydiveState.Unknown &&
                current.Working != expected.Working => "ok",
            _ => "error"
        };
        return $"{status} {Code(current)}";

        void Refuse(string reason) =>
            Refused?.Invoke($"refused {reason} asked={line[(line.IndexOf(' ') + 1)..]} shown={Code(expected)} age={age}");
    }

    // The host closes the streams when its key goes away. Never retain a gesture
    // after EOF, process exit, desktop lock, or an unexpected queued command.
    internal static int Run(string client)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 4;
        try
        {
            long started = Environment.TickCount64;
            using (var self = Process.GetCurrentProcess())
                started -= Math.Clamp((long)(DateTime.Now - self.StartTime).TotalMilliseconds, 0, 60_000);
            using var owner = TrustedOwner(client);
            if (owner == null) return 4;
            SkydiveWindow Read() => GeuttunSkydiveCommand.Interactive() && !owner.HasExited
                ? WindowsLaunchMonitor.ReadSkydive() : default;
            var controller = new GeuttunDeckSkydive(Read,
                w => WindowsLaunchMonitor.ActivateSkydive(w, w.State == SkydiveState.Closed, ended: true))
            {
                Limits = GeuttunDeckSkydive.DeviceKey,
                MicIdle = WindowsLaunchMonitor.SkydiveIdle,
                SessionLeft = WindowsLaunchMonitor.SessionWindows,
                MicLeft = WindowsLaunchMonitor.SkydiveMicLeft,
                Answers = WindowsLaunchMonitor.SkydiveAnswers,
                Pointed = WindowsLaunchMonitor.SkydivePointed,
                Memory = GeuttunSkydiveMemory.Shared,
                Report = line => GeuttunSkydiveLog.Append(client, line)
            };
            // The commands need neither the pointer nor the foreground, so a hardware key works like the one on the deck.
            var key = new GeuttunSkydiveKey(Read, (expected, live) =>
                GeuttunSkydiveCommand.FromDeck(() => controller.Press(expected, live,
                    GeuttunSkydiveCommand.LaunchOfficial, _ => { }), stop: expected.Working),
                () => Environment.TickCount64)
            {
                First = (int)Math.Clamp(1150 - (Environment.TickCount64 - started), 0, Late),
                Refused = line => GeuttunSkydiveLog.Append(client, line)
            };
            bool first = true;
            return Serve(key, ReadRequest, s =>
            {
                Console.WriteLine(s);
                Console.Out.Flush();
                if (!first) return;
                first = false;
                // The device side may have given up on a start this slow. Then the key stays dead for a while.
                long took = Environment.TickCount64 - started;
                if (took >= 1300) GeuttunSkydiveLog.Append(client, $"slow-start {took}");
            }, () => !owner.HasExited && GeuttunSkydiveCommand.Interactive());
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
        if ((CommandLine(runtime.Id) ?? ManagedCommandLine(runtime.Id)) is not { } command) return false;
        var argv = CommandLineToArgvW(command, out int count);
        if (argv == 0) return false;
        try
        {
            return count >= 2 && string.Equals(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)),
                script, StringComparison.OrdinalIgnoreCase);
        }
        finally { LocalFree(argv); }
    }

    // The management service needs half a second and more for this on a busy PC, while the device side waits for the
    // first answer. The process itself is asked first. null: Windows does not answer this way.
    internal static string? CommandLine(int id)
    {
        const uint queryLimited = 0x1000;
        const int commandLine = 60; // ProcessCommandLineInformation: a UNICODE_STRING and its text
        var process = OpenProcess(queryLimited, false, id);
        if (process == 0) return null;
        nint buffer = 0;
        try
        {
            NtQueryInformationProcess(process, commandLine, 0, 0, out int size);
            if (size < 2 * IntPtr.Size || size > 80_000) return null;
            buffer = Marshal.AllocHGlobal(size);
            if (NtQueryInformationProcess(process, commandLine, buffer, size, out _) != 0) return null;
            int length = (ushort)Marshal.ReadInt16(buffer) / 2;
            nint text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            return length == 0 || text < buffer || text + 2 * length > buffer + size ? null : Marshal.PtrToStringUni(text, length);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(process);
        }
    }

    internal static string? ManagedCommandLine(int id)
    {
        using var query = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {id}");
        using var rows = query.Get();
        foreach (ManagementBaseObject row in rows)
            using (row) return row["CommandLine"] as string;
        return null;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int kind, nint buffer, int size, out int needed);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int id);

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
