using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows.Threading;

namespace ProPig.Habits;

internal static class PcWidgetWindows
{
    internal static readonly (DesktopSurface Surface, string Id, string Label)[] Panels = [
        (DesktopSurface.System,"system","시스템 정보"), (DesktopSurface.Clock,"clock","시계·날씨·달력"),
        (DesktopSurface.Usage,"usage","AI 사용량"),
        // The display name is independent of the published protocol ID and saved keys.
        (DesktopSurface.GeuttunXL,"geuttun-xl",PcMiraBoxModel.WidgetName(MiraBoxFamily.XL)),
        (DesktopSurface.Market,"market",MarketWidget.Title)
    ];
    internal static string? PanelId(DesktopSurface surface) =>
        surface == DesktopSurface.Calendar ? "clock" : Panels.FirstOrDefault(p => p.Surface == surface).Id;

    internal static WidgetEntry? SettingsEntry(string target) =>
        target.Split('/') is ["settings", var panel] && (panel == WidgetEntry.QuickLauncher.Id || panel == WidgetEntry.LegacyCalendarId || Panels.Any(p => p.Id == GeuttunDeckRoutes.CurrentId(panel)))
            ? WidgetEntry.ById(panel) : null;

    internal static bool IsRetiredTarget(string? target) => GeuttunDeckRoutes.IsRetired(target) ||
        target?.Split('/') is ["settings", var id] && GeuttunDeckRoutes.IsRetired(id);

    internal static bool IsRetiredActivation(string[] args) => args is [var uri] &&
        uri.StartsWith("propig-widgets:", StringComparison.OrdinalIgnoreCase) &&
        !DesktopWidgetCatalog.Windows.Accepts(uri["propig-widgets:".Length..].ToLowerInvariant());

    internal const string StartScreen = "open-app";
    internal static string? LaunchTarget(string[] args, bool automatic) => automatic || IsRetiredActivation(args) ? null :
        FromCommandLine(args) ?? (args.Length == 0 ? StartScreen : "main");

    internal static string? FromCommandLine(string[] args) =>
        ParseTarget(args) is { } id && DesktopWidgetCatalog.Windows.Accepts(id) ? id : null;

    // Decoding an old protocol identifier doesn't make it an installed activation target.
    internal static string? ParseTarget(string[] args)
    {
        const string scheme = "propig-widgets:";
        if (args.Length != 1 || args[0].Length > 140 || !args[0].StartsWith(scheme,StringComparison.Ordinal)) return null;
        var target = args[0][scheme.Length..];
        if (target is "main" or StartScreen) return target;
        if (WidgetEntry.ById(target) != null || SettingsEntry(target) != null) return target;
        var parts = target.Split('/');
        if (parts is ["dock", var deviceId, var named] && Guid.TryParseExact(deviceId, "N", out _) && IsWebAction(named)) return target;
        if (parts is ["dock", var action] && IsWebAction(action)) return target;
        // Physical Stream Dock keys: summon the XL or turn its pages (see HabitApp.GeuttunXLRemote).
        if (parts is ["geuttun-xl", "summon"]) return target;
        if (parts is ["geuttun-xl", "page", var page] && (page is "next" or "previous" ||
            int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= GeuttunDeckStore.MaxPages &&
            page == number.ToString(CultureInfo.InvariantCulture))) return target;
        if (parts is ["geuttun-xl", "group", var group] && (group == "back" ||
            int.TryParse(group, NumberStyles.None, CultureInfo.InvariantCulture, out var slot) && slot is >= 1 and <= GeuttunDeckGrid.Maximum &&
            group == slot.ToString(CultureInfo.InvariantCulture))) return target;
        return null;
    }

    internal static bool IsWebAction(string action) => action is "ai-panel";

    internal static bool ValidKey(string version, string slot, out long layout, out int index)
    {
        index = -1;
        return long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out layout) && layout is > 0 and <= 9_007_199_254_740_991
            && int.TryParse(slot, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index is >= 0 and < 32;
    }

    internal sealed class OpenRequests
    {
        // Opening the other window can occupy the UI thread while a second launch
        // has already handed its request to the pipe. A later close takes priority
        // over those queued opens, never over a new launch or a physical key action.
        private int deck, launcher, start;

        internal void Dismiss(DesktopSurface? surface, bool startInManager = false)
        {
            if (surface == DesktopSurface.QuickLauncher) Interlocked.Increment(ref launcher);
            if (!GeuttunDeckRoutes.IsDeck(surface)) return;
            Interlocked.Increment(ref deck);
            if (!startInManager) Interlocked.Increment(ref start);
        }

        private int Version(string id)
        {
            if (id == StartScreen) return Volatile.Read(ref start);
            if (id == WidgetEntry.QuickLauncher.Id) return Volatile.Read(ref launcher);
            return GeuttunDeckRoutes.CurrentId(id) == "geuttun-xl" ? Volatile.Read(ref deck) : 0;
        }

        internal void Post(Dispatcher dispatcher, Action<string> open, string id, CancellationToken cancel = default)
        {
            if (dispatcher.HasShutdownStarted || cancel.IsCancellationRequested) return;
            int received = Version(id);
            _ = dispatcher.InvokeAsync(() =>
            {
                if (received == Version(id)) open(id);
            }, DispatcherPriority.Normal, cancel);
        }
    }

    // A second Store activation forwards a bounded, validated request to the same Windows user.
    internal sealed class Activation : IDisposable
    {
        private readonly Mutex instance;
        private readonly string pipeName;
        private readonly CancellationTokenSource stop = new();
        private readonly List<string> earlyWindows = [];
        private Action<string>? post;
        internal readonly bool Primary;

        internal Activation(string? applicationId)
        {
            var user = WindowsIdentity.GetCurrent().User!.Value;
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            pipeName = $"ProPig.Habits.PcWidget.{user}.{process.SessionId}.{applicationId ?? "unpackaged"}";
            instance = new Mutex(false, @"Local\" + pipeName, out Primary);
            // Accept the other entry point before theme, profile and window creation.
            // The sender must not have to predict how long a cold start will take.
            if (Primary) _ = ListenAsync(stop.Token);
        }

        internal void Forward(string? panel)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".",pipeName,PipeDirection.Out,PipeOptions.CurrentUserOnly);
                pipe.Connect(3500);
                // An interactive second launch may hand its normal foreground permission to the verified
                // same-user pipe server. Windows still decides whether activation is permitted.
                if ((panel == StartScreen || panel == WidgetEntry.QuickLauncher.Id || panel?.StartsWith("geuttun-xl/", StringComparison.Ordinal) == true) &&
                    GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) && server != 0)
                    AllowSetForegroundWindow(server);
                var bytes = Encoding.ASCII.GetBytes(panel ?? "main");
                pipe.WriteByte((byte)bytes.Length);
                pipe.Write(bytes);
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
        }
        [DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);

        internal void Listen(Dispatcher dispatcher, Action<string> open, OpenRequests requests)
        {
            lock (earlyWindows)
            {
                if (!Primary || post != null) throw new InvalidOperationException("The primary window listener is already assigned.");
                var cancel = stop.Token;
                post = id => requests.Post(dispatcher, open, id, cancel);
                foreach (var id in earlyWindows) post(id);
                earlyWindows.Clear();
            }
        }

        private void Receive(string id)
        {
            lock (earlyWindows)
            {
                if (post != null) { post(id); return; }
                // At startup only keep validated window targets. Never defer a device
                // press until another page or account might have become active.
                if (id.StartsWith("geuttun-xl/", StringComparison.Ordinal) || id.StartsWith("dock/", StringComparison.Ordinal)) return;
                earlyWindows.Remove(id);
                earlyWindows.Add(id);
            }
        }

        private async Task ListenAsync(CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(cancel).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    var header = new byte[1];
                    await pipe.ReadExactlyAsync(header,timeout.Token).ConfigureAwait(false);
                    if (header[0] is 0 or > 130) continue;
                    var bytes = new byte[header[0]];
                    await pipe.ReadExactlyAsync(bytes,timeout.Token).ConfigureAwait(false);
                    var id = Encoding.ASCII.GetString(bytes);
                    if (!cancel.IsCancellationRequested && (id == "main" || FromCommandLine(["propig-widgets:" + id]) == id))
                        Receive(id);
                }
                catch (OperationCanceledException) { }
                catch (IOException) { await Task.Delay(100).ConfigureAwait(false); }
            }
        }
        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
            instance.Dispose();
        }
    }
}
