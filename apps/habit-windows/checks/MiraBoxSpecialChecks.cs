using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

internal static class MiraBoxSpecialChecks
{
    private static readonly string[] Codex = "workspace model effort new compose attention palette projects previous next find sidebar files tree recent1 recent2 bug feature analysis refactor typecheck test build verify skills skill creator prompt1 prompt2 prompt3 review effortdown".Split(' ');
    private static readonly string[] GitHub = "repo-a repo-b repo code branches commits search web my-pr review pick-pr new-pr compare files checks copy-pr my-issue issues new-issue notifications mentions projects readme codex actions running failures artifacts preview deployments releases refresh".Split(' ');
    private const string Private = "private-fixture-value";
    internal static readonly string Compose = PcMiraBoxSpecial.CodexPrefix + "compose", Notifications = PcMiraBoxSpecial.GitHubPrefix + "notifications";

    internal sealed class Fixture
    {
        private readonly string codex, github, codexData, githubData;
        internal readonly PcMiraBoxSpecial Special;
        internal readonly string Config, Profile;
        internal readonly List<ProcessStartInfo> Launches = [];
        internal bool TrustPipe = true;
        internal Func<CancellationToken, Task<int>> GitHubReply = _ => Task.FromResult(0);
        private string token = "";

        internal Fixture(string root, TimeSpan? limit = null)
        {
            codex = Path.Combine(root, "plugins", "com.local.mirabox.codex.sdPlugin");
            github = Path.Combine(root, "plugins", "com.local.mirabox.github.sdPlugin");
            codexData = Directory.CreateDirectory(Path.Combine(root, "MiraboxCodexControl")).FullName;
            githubData = Directory.CreateDirectory(Path.Combine(root, "MiraBoxGitHub")).FullName;
            Config = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "config")).FullName, "StreamDockConfig.ini");
            Profile = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "profiles", "fixture.sdProfile")).FullName, "manifest.json");
            Directory.CreateDirectory(Path.Combine(codex, "plugin"));
            Directory.CreateDirectory(Path.Combine(codex, "desktop"));
            Directory.CreateDirectory(github);
            WriteManifest("0.2.1", "1.0.0");
            var mirror = Path.Combine(root, "Programs", "Rainmeter", "Skins", "Neon Glass", "@Resources", "MiraBox", "MiraBox.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(mirror)!);
            Write(Path.Combine(github, "config.json"), new { mirrorExe = mirror, webProfile = "fixture.sdprofile", repository = Private });
            Write(Path.Combine(githubData, "view.json"), new
            {
                summary = "테스트 저장소 · PR #12", footer = "리뷰 요청 2 · 최근 실패 1",
                attempt = DateTimeOffset.UtcNow, repository = Private,
                labels = new { notifications = "알림 3" }
            });
            var trust = new PcMiraBoxSpecial.Trust(
                Stub(Path.Combine(codex, "plugin", "index.js"), "codex script"),
                Stub(Path.Combine(codex, "desktop", "DesktopAction.exe"), "codex helper"),
                Stub(Path.Combine(github, "GitHub.exe"), "github helper"),
                Stub(Path.Combine(github, "keys.json"), "github keys"), Stub(mirror, "mirror helper"), (_, _) => TrustPipe);
            Special = new(root, root, root, trust, (start, cancel) =>
            {
                Launches.Add(start);
                return GitHubReply(cancel);
            }, limit);
        }

        internal void SetDevice(string model = "XL") => File.WriteAllText(Config,
            $"[StreamDockCurrentDevice]\nDevice={model}\nXL\\SerialNumber=FIXTURE\n[XLFIXTUREDeviceConfig]\nsdProfileName=fixture\n");

        internal void SetKeys(string githubKey = "notifications") => Write(Profile, new
        {
            DeviceUUID = "XL", DeviceSerialNumber = "FIXTURE", Name = "Fixture",
            Actions = new Dictionary<string, object>
            {
                ["0,0"] = Key(Compose), ["1,0"] = Key(PcMiraBoxSpecial.GitHubPrefix + githubKey),
                ["2,0"] = Key(PcMiraBoxSpecial.CodexPrefix + "compose-more"), ["3,0"] = Key(PcMiraBoxSpecial.GitHubPrefix + "web")
            }
        });

        internal static object Key(string uuid) => new { UUID = uuid, ActionID = "fixture", Controller = "Keypad",
            States = new[] { new { Title = Private, Image = "private.png" } }, Settings = new { path = Private, command = Private, token = Private } };

        internal void WriteManifest(string codexVersion, string githubVersion)
        {
            Write(Path.Combine(codex, "manifest.json"), Manifest(codexVersion, PcMiraBoxSpecial.CodexPrefix, Codex));
            Write(Path.Combine(github, "manifest.json"), Manifest(githubVersion, PcMiraBoxSpecial.GitHubPrefix, GitHub));
        }

        internal void ChangeAccount() => Write(Path.Combine(githubData, "account.json"), new { login = Private, repository = Private });
        internal void ReplaceGitHubHelper() => File.WriteAllText(Path.Combine(github, "GitHub.exe"), "replacement helper");
        internal void PublishCodex(string status, string? completion, bool ok = true) => Write(Path.Combine(codexData, "desktop-status.json"), new
        {
            observedAt = DateTimeOffset.UtcNow, project = Private, folder = Private,
            recent = new[] { new { key = "compose", at = DateTimeOffset.UtcNow, result = new { status, ok, completion, info = Private } } }
        });

        internal NamedPipeServerStream Bridge()
        {
            var name = "mirabox-codex-widget-" + Guid.NewGuid().ToString("N");
            token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            Write(Path.Combine(codexData, "widget-bridge.json"), new { name, token });
            return pipe;
        }

        internal async Task Respond(NamedPipeServerStream pipe, string display, string? reply)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await pipe.WaitForConnectionAsync(timeout.Token);
            var request = await new StreamReader(pipe, leaveOpen: true).ReadLineAsync(timeout.Token);
            using var json = JsonDocument.Parse(request!);
            var payload = json.RootElement;
            Check(payload.EnumerateObject().Count() == 3 && payload.GetProperty("token").GetString() == token &&
                payload.GetProperty("action").GetString() == "compose" && payload.GetProperty("display").GetString() == display,
                "Only the local descriptor, exact catalog ID and resolved monitor reach the pipe.");
            if (reply != null) await pipe.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), timeout.Token);
        }

        private static object Manifest(string version, string prefix, string[] keys) => new { Version = version, CodePathWin = "plugin/index.js",
            Actions = keys.Select(key => new { UUID = prefix + key, Controllers = new[] { "Keypad" } }) };
        private static void Write(string path, object value) => File.WriteAllText(path, JsonSerializer.Serialize(value));
        private static string Stub(string path, string content)
        {
            File.WriteAllText(path, content);
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        }
    }

    internal static async Task Run(string root)
    {
        var fixture = new Fixture(root, TimeSpan.FromMilliseconds(800));
        foreach (var (prefix, catalog) in new[] { (PcMiraBoxSpecial.CodexPrefix, Codex), (PcMiraBoxSpecial.GitHubPrefix, GitHub) })
            Check(catalog.Length == 32 && catalog.All(name => PcMiraBoxSpecial.Recognize(prefix + name)?.Action == name) &&
                PcMiraBoxSpecial.Recognize(prefix + "../unknown") == null && PcMiraBoxSpecial.Recognize(prefix + catalog[0].ToUpperInvariant()) == null,
                "The catalogs use exact, case-sensitive physical action IDs.");
        fixture.SetKeys();
        fixture.SetDevice();
        using var firstPipe = fixture.Bridge();
        var reader = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException("Unexpected regular dispatch."),
            local: true, presence: () => true, special: fixture.Special);
        PcLocalMiraBox Deck() => reader.ReadLocal(includeArt: false);
        PcLocalMiraKey Slot(int index) => Deck().Slots.Single(key => key.Index == index);
        var deck = Deck();
        var layout = deck.LayoutId!.Value;
        var displays = new PcMiraBoxMonitor.Display[] { new("primary", @"\\.\DISPLAY1", "Primary", Primary: true), new("secondary", @"\\.\DISPLAY9", "Secondary", 9) };
        var monitor = new PcMiraBoxMonitor(() => displays);
        Task<string> Press(int index, Func<string, bool>? approval = null, Func<bool>? connected = null, bool offline = false,
            string? displayId = null) =>
            reader.PressLocalOnMonitor(layout, index, connected ?? (() => true), approval ?? (_ => true), monitor, displayId, offline, 9);
        Check(Slot(0) is { Title: "작성창", Group: "채팅 및 탐색", Accent: "#6AE9F5", Mode: "confirm" } && Slot(1) is { Title: "알림 3", Mode: "confirm" } &&
            Slot(2) is { Mode: "hardware", Title: null } && Slot(3) is { Mode: "confirm" } &&
            !JsonSerializer.Serialize(deck).Contains(Private), "Local catalog labels replace private profile and plugin data.");
        Check(deck.Status is { GitHub: "테스트 저장소 · PR #12", GitHubFooter: "리뷰 요청 2 · 최근 실패 1" } &&
            Slot(1).Detail == null && new PcMiraBoxDevice.Reader(root, _ => { }, local: true,
                presence: () => true, special: fixture.Special).ReadLocal(includeArt: false, allowSpecial: false).Status == null,
            "Only the authenticated widget gets GitHub presentation fields from the local cache.");
        var drawings = reader.ReadLocal(includeArt: true);
        Check(drawings.Slots.Single(key => key.Index == 0).Art is { } codexPng &&
            LocalPcWidgetView.ReadKeyPng(codexPng) is { PixelWidth: 80, PixelHeight: 80 } &&
            Slot(0).Art == null, "The native renderer decodes the transported PNG and list-only reads omit the bitmap.");
        var guest = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException(), local: true, presence: () => true);
        var shared = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException(), presence: () => true);
        var summary = shared.Read()!;
        Check(guest.ReadLocal().Slots.All(key => key is { Mode: "hardware", Title: null, State: null }) &&
            summary.Slots.All(key => !key.Runnable) && !JsonSerializer.Serialize(summary).Contains(Private) &&
            shared.PressConfirmed(summary.LayoutId!.Value, 1, () => true, _ => throw new InvalidOperationException()).Contains("Stream Dock"),
            "Guest and shared views cannot approve or execute special keys.");
        await Press(1, _ => false);
        var connected = true;
        await Press(1, _ => { connected = false; return true; }, () => connected);
        await Press(1, _ => { fixture.ChangeAccount(); return true; });
        await Press(1, _ => { fixture.SetKeys("review"); return true; });
        Check(fixture.Launches.Count == 0, "Denial, session change, plugin account change and rebinding block dispatch.");
        fixture.SetKeys();
        layout = Deck().LayoutId!.Value;

        var confirmation = "";
        var child = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.GitHubReply = cancel => child.Task.WaitAsync(cancel);
        var git = Press(1, label => { confirmation = label; return true; }, offline: true);
        Check(Slot(1).State == PcMiraBoxSpecial.Running && Slot(0).State == null && confirmation == "GitHub · 알림",
            "The approved key alone shows running, and the prompt names the exact fixed action.");
        await Press(3, _ => throw new InvalidOperationException("Duplicate approval."));
        child.SetResult(0);
        var launched = fixture.Launches.Single();
        Check((await git).Contains("열린 화면") && !launched.UseShellExecute && launched.ArgumentList.SequenceEqual(["press", "notifications"]) &&
            launched.Environment["MIRABOX_TARGET_DISPLAY"] == "DISPLAY9" && Slot(1).State == null,
            "GitHub sends a guarded launcher request with monitor metadata and uses only the helper's observable outcome.");
        Check(await Press(1, displayId: "missing") == PcMiraBoxMonitor.Disconnected && fixture.Launches.Count == 1,
            "A disconnected explicit selection does not give GitHub the widget-host monitor.");

        var reply = fixture.Respond(firstPipe, "DISPLAY1", "trust");
        var trust = await Press(0, _ => { displays = [displays[0]]; return true; });
        await reply;
        Check(trust.Contains("신뢰") && Slot(0).State == PcMiraBoxSpecial.Confirmation, "The Codex trust gate and automatic re-resolution after disconnect are preserved.");
        reader.ResetLocalView();
        using var receiptPipe = fixture.Bridge();
        fixture.PublishCodex("submitted", null);
        Check(Slot(0).State == PcMiraBoxSpecial.Running, "A fresh submitted receipt reports running.");
        fixture.PublishCodex("submitted", "completed");
        Check(Slot(0).State == PcMiraBoxSpecial.Completed, "A completed receipt reports completion.");
        fixture.PublishCodex("submitted", "failed");
        Check(Slot(0).State == PcMiraBoxSpecial.Failed, "A failed receipt reports failure.");

        layout = Deck().LayoutId!.Value;
        fixture.TrustPipe = false;
        using (var listen = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
        {
            var connection = receiptPipe.WaitForConnectionAsync(listen.Token);
            await Press(0);
            await connection;
            Check(receiptPipe.ReadByte() == -1, "An untrusted pipe server receives no credential or action.");
        }
        fixture.TrustPipe = true;
        using var slow = fixture.Bridge();
        layout = Deck().LayoutId!.Value;
        var slowReply = fixture.Respond(slow, "DISPLAY1", null);
        Check((await Press(0)).Contains("응답") && Slot(0) is { State: PcMiraBoxSpecial.Failed }, "A single slow request returns a bounded unconfirmed outcome.");
        await slowReply;
        fixture.WriteManifest("0.2.1", "999.0.0");
        Check(Slot(1) is { Mode: "hardware", UnavailableReason: PcMiraBoxSpecial.Invalid }, "An unsupported version stays on the physical device.");
        fixture.WriteManifest("0.2.1", "1.0.0");
        layout = Deck().LayoutId!.Value;
        await Press(1, _ => { fixture.ReplaceGitHubHelper(); return true; });
        Check(fixture.Launches.Count == 1 && Slot(1) is { Mode: "hardware", UnavailableReason: PcMiraBoxSpecial.Invalid }, "A replaced helper is rejected after confirmation.");
        File.Delete(Path.Combine(root, "plugins", "com.local.mirabox.github.sdPlugin", "manifest.json"));
        Check(Slot(1).UnavailableReason == PcMiraBoxSpecial.Missing &&
            reader.ReadLocal(false, allowSpecial: false).Slots.All(key => key is { Mode: "hardware", State: null, Title: null }),
            "Missing integrations have a local reason and a withdrawn account gets no catalog or status.");
        Console.WriteLine("PASS MiraBox Codex and GitHub catalogs, safe per-key states, isolated pipe and launcher, and dispatch boundaries.");
    }

    internal static async Task CheckInstalled()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var special = new PcMiraBoxSpecial(Path.Combine(roaming, "HotSpot", "StreamDock"), local, roaming);
        var bindings = Codex.Select(name => PcMiraBoxSpecial.Recognize(PcMiraBoxSpecial.CodexPrefix + name)!)
            .Concat(GitHub.Select(name => PcMiraBoxSpecial.Recognize(PcMiraBoxSpecial.GitHubPrefix + name)!));
        var available = special.Offers(bindings).Where(item => item.Value.Problem == null).Select(item => item.Key).ToArray();
        var codexCount = available.Count(uuid => uuid.StartsWith(PcMiraBoxSpecial.CodexPrefix, StringComparison.Ordinal));
        var gitHubCount = available.Length - codexCount;
        var trusted = await special.CheckCodexEndpoint();
        Console.WriteLine($"Read-only MiraBox: XL connected={PcMiraBoxDevice.Read()?.Online == true}; Codex catalog={codexCount}/32; trusted pipe={trusted}; GitHub catalog={gitHubCount}/32.");
        Check(codexCount == 32 && trusted && gitHubCount == 32, "The supported installed local contracts are unavailable for read-only verification.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
