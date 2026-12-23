using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ProPig.Habits;

// A listener exists only for a loaded, opted-in deck. Merely opening the page never reads the clipboard.
internal sealed class GeuttunShelfClipboard : IDisposable
{
    private const int UpdateMessage = 0x031D;
    private const uint UnicodeText = 13;
    internal const string OwnFormat = "ProPig.Shelf.Copy.v1";
    private readonly HwndSource source;
    private readonly Action<string> accept;
    private readonly Func<bool> enabled;
    private readonly DispatcherTimer retry;
    private uint pending;
    private int attempts;
    private bool stopped;
    internal Func<string?> ExcludedApps { get; set; } = () => null;

    internal GeuttunShelfClipboard(Window owner, Func<bool> enabled, Action<string> accept)
    {
        this.accept = accept;
        this.enabled = enabled;
        source = HwndSource.FromHwnd(new WindowInteropHelper(owner).Handle) ?? throw new InvalidOperationException("창을 다시 열어 주세요.");
        retry = new(DispatcherPriority.Background, owner.Dispatcher);
        retry.Tick += ReadAfterNotification;
        pending = GetClipboardSequenceNumber();
        if (!AddClipboardFormatListener(source.Handle))
            throw new InvalidOperationException("Windows가 복사 기록을 시작하지 못했습니다. 다시 시도해 주세요.");
        source.AddHook(OnMessage);
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != UpdateMessage || stopped || DuoPrivacy.Current.Active || !enabled()) return 0;
        var sequence = GetClipboardSequenceNumber();
        if (pending == sequence) return 0;
        pending = sequence;
        attempts = 0;
        retry.Stop();
        retry.Interval = TimeSpan.FromMilliseconds(1);
        retry.Start();
        return 0;
    }

    private void ReadAfterNotification(object? sender, EventArgs args)
    {
        retry.Stop();
        if (stopped || DuoPrivacy.Current.Active || !enabled() || pending != GetClipboardSequenceNumber() || !IsClipboardFormatAvailable(UnicodeText)) return;
        if (!OpenClipboard(0))
        {
            if (++attempts < 5)
            {
                retry.Interval = TimeSpan.FromMilliseconds(35 * attempts);
                retry.Start();
            }
            return;
        }
        string? value = null;
        try
        {
            if (pending != GetClipboardSequenceNumber() || Excluded() || ExcludedSource(ExcludedApps())) return;
            var handle = GetClipboardData(UnicodeText);
            if (handle == 0) return;
            int chars = (int)Math.Min((ulong)GlobalSize(handle) / 2, ShelfState.MaxChars + 1UL);
            if (chars == 0) return;
            var ptr = GlobalLock(handle);
            if (ptr == 0) return;
            try
            {
                var text = Marshal.PtrToStringUni(ptr, chars);
                var length = text.IndexOf('\0');
                if (length > 0) value = text[..length];
            }
            finally { GlobalUnlock(handle); }
        }
        finally { CloseClipboard(); }
        if (!stopped && enabled() && ShelfState.ValidText(value)) accept(value!);
    }

    internal static string[] AppNames(string? names) => (names ?? "")
        .Split([',',';','\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool ExcludedSource(string? names)
    {
        if (string.IsNullOrWhiteSpace(names)) return false;
        // If Windows can't tell us who owns the clipboard, fail closed before reading its text.
        if (GetWindowThreadProcessId(GetClipboardOwner(), out var id) == 0 || id == 0) return true;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)id);
            return AppNames(names).Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return true; }
    }

    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);

    // Do not deserialize private formats. Honour the Windows exclusion markers even for mixed content.
    private static bool Excluded()
    {
        foreach (var name in new[] { OwnFormat, "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore",
                     "PasswordManager", "org.nspasteboard.ConcealedType" })
            if (IsClipboardFormatAvailable(RegisterClipboardFormatW(name))) return true;
        uint flag = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        if (!IsClipboardFormatAvailable(flag)) return false;
        var handle = GetClipboardData(flag);
        if (handle == 0 || GlobalSize(handle) < 4) return true;
        var ptr = GlobalLock(handle);
        if (ptr == 0) return true;
        try { return Marshal.ReadInt32(ptr) != 1; }
        finally { GlobalUnlock(handle); }
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        retry.Stop();
        retry.Tick -= ReadAfterNotification;
        if (source.IsDisposed) return;
        source.RemoveHook(OnMessage);
        RemoveClipboardFormatListener(source.Handle);
    }

    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint block);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint block);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint block);
}
