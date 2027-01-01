using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// Stream Dock "Open": Xeneon-Prev.exe or Xeneon-Next.exe. iCUE's screen
// hotkeys require scan codes. Run once per tick, with no window or resident hook.
internal static class XeneonPages
{
    const uint Keyboard = 1, KeyUp = 2, Scancode = 8;
    [StructLayout(LayoutKind.Sequential)]
    struct KeyInput {
        public ushort vk, scan;
        public uint flags, time;
        public UIntPtr extraInfo;
    }
    // INPUT is 40 bytes on Win64 including the space reserved for MOUSEINPUT.
    [StructLayout(LayoutKind.Explicit, Size=40)]
    struct Input {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public KeyInput key;
    }
    [DllImport("user32.dll", SetLastError=true)]
    static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

    static bool Ready() {
        using (var self = Process.GetCurrentProcess()) {
            bool found = false;
            foreach (var app in Process.GetProcessesByName("iCUE"))
                using (app) if (app.SessionId == self.SessionId && !app.HasExited) found = true;
            if (!found) return false;
        }
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                   "Corsair", "CUE5", "config.cuecfg");
        using (var stream = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream)) {
            var cfg = reader.ReadToEnd();
            return cfg.Contains("name=\"DashLCDSWidgetsEnabled\">true<") &&
                   cfg.Contains("name=\"HotKeysActionsData\"") &&
                   cfg.Contains("%00%00%00%01%00%00%00%04%00%E0%00%E2%00%E1%00C" +
                                "%00%00%00%02%00%00%00%04%00%E0%00%E2%00%E1%00B");
        }
    }
    static bool ModifiersBusy() {
        return GetAsyncKeyState(0x10)<0 || GetAsyncKeyState(0x11)<0 ||
               GetAsyncKeyState(0x12)<0 || GetAsyncKeyState(0x5b)<0 || GetAsyncKeyState(0x5c)<0;
    }
    static Input Key(ushort scan, bool up) {
        return new Input {type=Keyboard,key=new KeyInput {scan=scan,flags=Scancode | (up ? KeyUp : 0)}};
    }
    static int Turn(bool next) {
        if (!Ready()) return 2;
        for (int i=0; i<8 && ModifiersBusy(); i++) Thread.Sleep(10);
        if (ModifiersBusy()) return 3;
        // Left Ctrl + Left Alt + Left Shift + F9 / F10.
        ushort[] scans = {0x1d,0x38,0x2a,(ushort)(next ? 0x44 : 0x43)};
        var batch = new Input[8];
        for (int i=0; i<4; i++) {
            batch[i] = Key(scans[i],false);
            batch[7-i] = Key(scans[i],true);
        }
        int size = Marshal.SizeOf(typeof(Input));
        uint sent = SendInput(8,batch,size);
        if (sent == 8) return 0;
        int held = Math.Min((int)sent, 8-(int)sent);
        if (held>0) {
            var release = new Input[held];
            Array.Copy(batch,8-held,release,0,held);
            SendInput((uint)held,release,size);
        }
        return 4;
    }
    static int Main() {
        int result = Run();
        try {
            string path = typeof(XeneonPages).Assembly.Location;
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(path),"last-action.txt"),
                DateTime.Now.ToString("s") + " " + Path.GetFileName(path) + " result=" + result);
        } catch (IOException) {} catch (UnauthorizedAccessException) {}
        return result;
    }
    static int Run() {
        string name = Path.GetFileNameWithoutExtension(typeof(XeneonPages).Assembly.Location);
        if (!name.Equals("Xeneon-Prev",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("Xeneon-Next",StringComparison.OrdinalIgnoreCase)) return 1;
        try {
            using (var gate = new Mutex(false,@"Local\MiraBoxN4XeneonPages")) {
                try { if (!gate.WaitOne(500)) return 5; } catch (AbandonedMutexException) {}
                try { return Turn(name.Equals("Xeneon-Next",StringComparison.OrdinalIgnoreCase)); }
                finally { gate.ReleaseMutex(); }
            }
        } catch (Exception) { return 6; }
    }
}
