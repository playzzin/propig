using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace ProPig.Habits;

internal sealed class PcMiraBoxSpecial(string dock, string localData, string roamingData,
    PcMiraBoxSpecial.Trust? trust = null, Func<ProcessStartInfo, CancellationToken, Task<int>>? launch = null,
    TimeSpan? responseLimit = null)
{
    internal const string CodexPrefix = "com.local.mirabox.codex.desktop.", GitHubPrefix = "com.local.mirabox.github.";
    internal const string Missing = "plugin-unavailable", Invalid = "plugin-unsupported", Unresponsive = "plugin-unresponsive";
    internal const string Running = "running", Completed = "completed", Failed = "failed", Confirmation = "confirmation-needed";
    internal const string Changed = "플러그인 연결이 변경되었습니다. 새로고침한 뒤 키를 다시 확인해 주세요.";
    private const string Unconfirmed = "플러그인의 실행 결과를 확인하지 못했습니다. 열린 앱에서 결과를 확인해 주세요.";
    private const string DisplayVariable = "MIRABOX_TARGET_DISPLAY";

    internal sealed record Binding(string Uuid, string Kind, string Action, string Title);
    internal sealed record TileDesign(string Caption, string Group, string Accent, string Art);
    internal sealed record Offer(string? Problem, string? Revision);
    internal sealed record Result(string Message, string? State = null, string? Problem = null);
    internal sealed record Presentation(PcLocalMiraStatus? Status, Dictionary<string, string> Labels,
        Dictionary<string, string> States);
    internal sealed record Trust(string CodexScript, string CodexHelper, string GitHubExe, string GitHubKeys, string MirrorExe,
        Func<NamedPipeClientStream, string, bool> PipeServer);
    private sealed record Bridge(string Name, string Token);
    private sealed record Fingerprint(long Created, long Modified, long Length);

    private static readonly Trust InstalledTrust = new(
        "A22AF6163AA223497F7F9479282CE430F7ED96ABBE8B81C5A1E8F4DAB77F2A5C",
        "1E7B4B50C412DB86CA410C2F6DEDCBB91365E1CB30183DCBDFB53840FFFF909E",
        "47A96FEBBAFD9C0B4BF7BCEE1A7F2FDA34F9A80A435F07645B6D1AE921589751",
        "AE7326F99929E1F6EB6636279F2C6C55AFF34FE7DE17760E5EA070724CCB858E",
        "3D77840283E826892025582C3655C023277382BC33E3C7BCB906BE02E6208FB8", TrustedPipeServer);
    private readonly Trust identities = trust ?? InstalledTrust;
    private readonly Dictionary<string, (Fingerprint Stamp, string Hash)> hashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan deadline = responseLimit ?? TimeSpan.FromSeconds(10);
    private Process? githubProcess;
    private Task? githubRefresh;
    private DateTimeOffset nextGitHubRefresh;

    private string Plugin(string kind) => Path.Combine(dock, "plugins", $"com.local.mirabox.{kind.ToLowerInvariant()}.sdPlugin");
    private string CodexData(string name) => Path.Combine(localData, "MiraboxCodexControl", name);
    private string GitHubData(string name) => Path.Combine(localData, "MiraBoxGitHub", name);
    private string Mirror => Path.Combine(localData, "Programs", "Rainmeter", "Skins", "Neon Glass", "@Resources", "MiraBox", "MiraBox.exe");

    private static readonly Dictionary<string, Binding> Catalog = new[]
    {
        ("Codex", CodexPrefix, new[] {
            ("workspace", "프로젝트 전환"), ("model", "모델 변경"), ("effort", "추론 높게"), ("new", "새 채팅"),
            ("compose", "작성창 포커스"), ("attention", "주의가 필요한 채팅"), ("palette", "명령 메뉴"), ("projects", "프로젝트 목록"),
            ("previous", "이전 채팅"), ("next", "다음 채팅"), ("find", "채팅 내 찾기"), ("sidebar", "사이드바 전환"),
            ("files", "파일 찾기"), ("tree", "파일 트리"), ("recent1", "최근 채팅 1"), ("recent2", "최근 채팅 2"),
            ("bug", "버그 수정"), ("feature", "기능 개발"), ("analysis", "코드 분석"), ("refactor", "리팩터링"),
            ("typecheck", "타입 검사"), ("test", "테스트 실행"), ("build", "빌드 실행"), ("verify", "전체 검증"),
            ("skills", "스킬 목록"), ("skill", "스킬 사용"), ("creator", "스킬 만들기"), ("prompt1", "사용자 프롬프트 1"),
            ("prompt2", "사용자 프롬프트 2"), ("prompt3", "사용자 프롬프트 3"), ("review", "Git 변경 검토"), ("effortdown", "추론 낮게") }),
        ("GitHub", GitHubPrefix, new[] {
            ("repo-a", "즐겨찾기 A"), ("repo-b", "즐겨찾기 B"), ("repo", "저장소 선택"), ("code", "코드"),
            ("branches", "브랜치"), ("commits", "커밋"), ("search", "코드 검색"), ("web", "웹앱 복귀"),
            ("my-pr", "내 PR"), ("review", "리뷰 요청"), ("pick-pr", "PR 선택"), ("new-pr", "새 PR"),
            ("compare", "브랜치 비교"), ("files", "변경 파일"), ("checks", "PR 체크"), ("copy-pr", "PR 링크 복사"),
            ("my-issue", "내 이슈"), ("issues", "열린 이슈"), ("new-issue", "새 이슈"), ("notifications", "알림"),
            ("mentions", "내 멘션"), ("projects", "프로젝트"), ("readme", "README"), ("codex", "Codex 열기"),
            ("actions", "Actions"), ("running", "실행 중"), ("failures", "최근 실패 로그"), ("artifacts", "빌드 산출물"),
            ("preview", "프리뷰 열기"), ("deployments", "운영 배포 기록"), ("releases", "릴리스"), ("refresh", "새로고침") })
    }.SelectMany(group => group.Item3.Select(key => new Binding(group.Item2 + key.Item1, group.Item1, key.Item1, key.Item2)))
        .ToDictionary(key => key.Uuid, StringComparer.Ordinal);

    internal static Binding? Recognize(string uuid) => Catalog.GetValueOrDefault(uuid);

    // The skin's 32 desktop designs differ from the pictures on the physical keys.
    private static readonly Lazy<Dictionary<string, TileDesign>> DesktopArt = new(() =>
    {
        var assembly = typeof(PcMiraBoxSpecial).Assembly;
        using var metadata = assembly.GetManifestResourceStream("MiraBox.Codex.desktop-design.json")!;
        using var document = JsonDocument.Parse(metadata);
        var designs = new Dictionary<string, TileDesign>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            using var png = assembly.GetManifestResourceStream($"MiraBox.Codex.{entry.Name}.png")!;
            using var bytes = new MemoryStream();
            png.CopyTo(bytes);
            designs[entry.Name] = new(entry.Value.GetProperty("caption").GetString()!, entry.Value.GetProperty("label").GetString()!,
                entry.Value.GetProperty("accent").GetString()!, Convert.ToBase64String(bytes.ToArray()));
        }
        return designs;
    });

    internal static TileDesign? CodexDesign(string action) => DesktopArt.Value.GetValueOrDefault(action);
    internal string? ReadGitHubIcon(string action) =>
        PcMiraBoxDevice.ReadArt(Path.Combine(Plugin("GitHub"), "icons"), action + ".png");

    internal Dictionary<string, Offer> Offers(IEnumerable<Binding> bindings)
    {
        var offers = new Dictionary<string, Offer>(StringComparer.Ordinal);
        foreach (var group in bindings.Distinct().GroupBy(key => key.Kind))
        {
            using var files = new OpenFiles();
            foreach (var key in group)
                offers[key.Uuid] = Inspect(key, files).Offer;
        }
        return offers;
    }

    private (Offer Offer, Bridge? Bridge) Inspect(Binding key, OpenFiles files)
    {
        try
        {
            var codex = key.Kind == "Codex";
            var directory = Plugin(key.Kind);
            var manifestPath = Path.Combine(directory, "manifest.json");
            if (!File.Exists(manifestPath)) return (new(Missing, null), null);
            using var manifest = files.Json(manifestPath, 64 * 1024);
            var info = manifest.RootElement;
            if (String(info, "Version") != (codex ? "0.2.1" : "1.0.0") || String(info, "CodePathWin") != "plugin/index.js" ||
                Field(info, "Actions") is not { ValueKind: JsonValueKind.Array } actions ||
                !actions.EnumerateArray().Any(action => String(action, "UUID") == key.Uuid &&
                    Field(action, "Controllers") is { ValueKind: JsonValueKind.Array } controllers &&
                    controllers.EnumerateArray().Any(controller => controller.ValueKind == JsonValueKind.String && controller.GetString() == "Keypad")))
                return (new(Invalid, null), null);

            if (codex)
            {
                if (!Match(files, Path.Combine(directory, "plugin", "index.js"), identities.CodexScript) ||
                    !Match(files, Path.Combine(directory, "desktop", "DesktopAction.exe"), identities.CodexHelper))
                    return (new(Invalid, null), null);
                var descriptorPath = CodexData("widget-bridge.json");
                if (!File.Exists(descriptorPath)) return (new(Unresponsive, null), null);
                using var descriptor = ReadState(descriptorPath, 1024);
                var name = String(descriptor.RootElement, "name");
                var token = String(descriptor.RootElement, "token");
                if (name == null || token == null || !Regex.IsMatch(name, @"\Amirabox-codex-widget-[a-f0-9]{32}\z") ||
                    !Regex.IsMatch(token, @"\A[a-f0-9]{64}\z")) return (new(Invalid, null), null);
                if (!WaitNamedPipe(@"\\.\pipe\" + name, 1) && Marshal.GetLastWin32Error() != 121) // ERROR_SEM_TIMEOUT: a live pipe is busy
                    return (new(Unresponsive, null), null);
                return (new(null, Revision(name + token, CodexData("settings.json"), CodexData("desktop-projects.json"))), new(name, token));
            }

            if (!Match(files, Path.Combine(directory, "GitHub.exe"), identities.GitHubExe) ||
                !Match(files, Path.Combine(directory, "keys.json"), identities.GitHubKeys)) return (new(Invalid, null), null);
            var configPath = Path.Combine(directory, "config.json");
            using var config = files.Json(configPath, 64 * 1024);
            if (key.Action == "web" && (!string.Equals(String(config.RootElement, "mirrorExe"), Mirror, StringComparison.OrdinalIgnoreCase) ||
                String(config.RootElement, "webProfile") is not { } scene || !Regex.IsMatch(scene, @"\A[a-z0-9-]{1,64}\.sdprofile\z") ||
                !Match(files, Mirror, identities.MirrorExe))) return (new(Invalid, null), null);
            var cliConfig = Environment.GetEnvironmentVariable("GH_CONFIG_DIR");
            var cliHosts = Path.Combine(string.IsNullOrEmpty(cliConfig) ? Path.Combine(roamingData, "GitHub CLI") : cliConfig, "hosts.yml");
            return (new(null, Revision(key.Uuid, configPath, GitHubData("selection.json"), GitHubData("account.json"), cliHosts)), null);
        }
        catch (Exception error) when (LocalError(error)) { return (new(Invalid, null), null); }
    }

    internal async Task<Result> Press(Binding key, Offer offered, Func<PcMiraBoxMonitor.Display?> display, Func<string?> validate)
    {
        if (Recognize(key.Uuid) != key) return new(Unconfirmed, Failed, Invalid);
        // Keep the checked files open through dispatch so writes and replacements cannot race the launch.
        using var files = new OpenFiles(fresh: true);
        var current = Inspect(key, files);
        if (current.Offer.Problem is { } problem) return new(Explain(problem), Failed, problem);
        if (current.Offer != offered) return new(Changed, Failed);
        using var timeout = new CancellationTokenSource(deadline);
        try
        {
            if (current.Bridge is { } bridge)
            {
                using var pipe = new NamedPipeClientStream(".", bridge.Name, PipeDirection.InOut, PipeOptions.Asynchronous,
                    TokenImpersonationLevel.Identification);
                using (var connect = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                {
                    connect.CancelAfter(TimeSpan.FromMilliseconds(950));
                    await pipe.ConnectAsync(connect.Token);
                }
                if (!identities.PipeServer(pipe, Path.Combine(Plugin(key.Kind), "plugin", "index.js")))
                    return new(Explain(Invalid), Failed, Invalid);
                if (validate() is { } error) return new(error, Failed);
                if (Inspect(key, files).Offer != offered) return new(Changed, Failed);
                if (Target(display()) is not { } target) return new("사용할 실행 모니터를 확인하지 못했습니다.", Failed);
                var request = JsonSerializer.SerializeToUtf8Bytes(new { token = bridge.Token, action = key.Action, display = target });
                await pipe.WriteAsync(request, timeout.Token);
                await pipe.WriteAsync("\n"u8.ToArray(), timeout.Token);
                files.Dispose();
                return await ReadReply(pipe, timeout.Token) switch
                {
                    "ok" => new("Codex가 실행 모니터와 요청을 받았습니다. 결과는 Codex에서 확인해 주세요."),
                    "queued" => new("Codex 대기열에서 요청을 받았습니다. 결과는 Codex에서 확인해 주세요.", Running),
                    "trust" => new("Codex 창에서 프로젝트 폴더 신뢰 요청을 확인해 주세요.", Confirmation),
                    "monitor" => new("Codex에서 실행 모니터를 확인하지 못했습니다.", Failed),
                    "placement" => new("Codex가 창 위치를 확인하지 못했습니다. 열린 앱에서 결과를 확인해 주세요.", Failed),
                    "unavailable" => new(Explain(Unresponsive), Failed, Unresponsive),
                    _ => new(Unconfirmed, Failed)
                };
            }

            if (githubProcess is { HasExited: false }) return new("이전 GitHub 요청을 처리하는 중입니다. 열린 앱을 확인해 주세요.", Running);
            if (validate() is { } invalid) return new(invalid, Failed);
            if (Inspect(key, files).Offer != offered) return new(Changed, Failed);
            if (Target(display()) is not { } screen) return new("사용할 실행 모니터를 확인하지 못했습니다.", Failed);
            var folder = Plugin(key.Kind);
            var start = GitHubStart(folder);
            start.ArgumentList.Add("press");
            start.ArgumentList.Add(key.Action);
            start.Environment[DisplayVariable] = screen;
            var response = (launch ?? LaunchGitHub)(start, timeout.Token);
            files.Dispose(); // Native dialogs may stay open after the widget stops waiting.
            return await response == 0
                ? new("GitHub 플러그인에 실행 모니터를 전달했습니다. 동작 결과와 창 위치는 열린 화면에서 확인해 주세요.")
                : new(Unconfirmed, Failed);
        }
        catch (OperationCanceledException) { return new(Explain(Unresponsive), Failed, Unresponsive); }
        catch (Exception error) when (LocalError(error)) { return new(Unconfirmed, Failed); }
    }

    internal async Task<bool> CheckCodexEndpoint()
    {
        using var files = new OpenFiles(fresh: true);
        var key = Catalog[CodexPrefix + "compose"];
        if (Inspect(key, files).Bridge is not { } bridge) return false;
        try
        {
            using var pipe = new NamedPipeClientStream(".", bridge.Name, PipeDirection.InOut, PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(950));
            await pipe.ConnectAsync(timeout.Token);
            return identities.PipeServer(pipe, Path.Combine(Plugin(key.Kind), "plugin", "index.js"));
        }
        catch (Exception error) when (LocalError(error) || error is OperationCanceledException) { return false; }
    }

    internal Presentation ReadPresentation(IEnumerable<Binding> bindings, bool live, bool refreshGitHub)
    {
        var available = bindings.ToArray();
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        var codex = available.Any(key => key.Kind == "Codex") ? ReadCodex() : null;
        var (github, footer) = available.Any(key => key.Kind == "GitHub") ? ReadGitHub() : (null, null);
        return new(codex == null && github == null && footer == null ? null : new(codex, github, footer), labels, states);

        string? ReadCodex()
        {
            try
            {
                using var document = ReadState(CodexData("desktop-status.json"), 256 * 1024);
                var root = document.RootElement;
                var now = DateTimeOffset.UtcNow;
                ReadCodexStates(root, now, states);
                var fresh = live && Age(root, "observedAt", now, 30);
                if (!fresh)
                    foreach (var key in states.Where(state => state.Value == Running).Select(state => state.Key).ToArray())
                        states.Remove(key);
                var connection = String(root, "connection");
                if (connection == "READY")
                {
                    foreach (var (action, field) in new[] { ("workspace", "project"), ("model", "model"),
                                 ("effort", "effort"), ("effortdown", "effort") })
                        if (StatusText(String(root, field), 72) is { } value) labels[CodexPrefix + action] = value;
                    return fresh ? "Codex 상태 연결됨" : "Codex 최근 확인값";
                }
                return fresh && connection == "DISCONNECTED" ? "Codex 연결 끊김" : "Codex 상태 확인 대기";
            }
            catch (Exception error) when (LocalError(error)) { return "Codex 상태 확인 대기"; }
        }

        (string?, string?) ReadGitHub()
        {
            try
            {
                using var document = ReadState(GitHubData("view.json"), 512 * 1024);
                var root = document.RootElement;
                var viewLabels = Field(root, "labels");
                foreach (var binding in available.Where(key => key.Kind == "GitHub"))
                    if (StatusText(String(viewLabels, binding.Action), 72) is { } value) labels[binding.Uuid] = value;
                var summary = StatusText(String(root, "summary"), 180) ?? "GitHub";
                var footer = StatusText(String(root, "footer"), 110);
                if (!Age(root, "attempt", DateTimeOffset.UtcNow, 360))
                {
                    if (refreshGitHub) RefreshGitHub();
                    footer = footer == null ? "GitHub 최근 확인값" : $"최근 확인값 · {footer}";
                }
                return (summary, footer);
            }
            catch (Exception error) when (LocalError(error))
            {
                if (refreshGitHub) RefreshGitHub();
                return ("GitHub 상태 확인 대기", null);
            }
        }
    }

    private static ProcessStartInfo GitHubStart(string folder) => new(Path.Combine(folder, "GitHub.exe"))
    {
        UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
        RedirectStandardOutput = true, RedirectStandardError = true
    };

    private void RefreshGitHub()
    {
        var now = DateTimeOffset.UtcNow;
        if (launch != null || now < nextGitHubRefresh || githubRefresh is { IsCompleted: false } ||
            githubProcess is { HasExited: false }) return;
        nextGitHubRefresh = now.AddMinutes(6);
        using var files = new OpenFiles(fresh: true);
        var key = Catalog[GitHubPrefix + "refresh"];
        if (Inspect(key, files).Offer.Problem != null) return;
        var start = GitHubStart(Plugin("GitHub"));
        start.ArgumentList.Add("refresh");
        githubRefresh = RunGitHubRefresh(start);
    }

    private static async Task RunGitHubRefresh(ProcessStartInfo start)
    {
        try
        {
            using var process = Process.Start(start);
            if (process == null) return;
            await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
                process.StandardError.BaseStream.CopyToAsync(Stream.Null), process.WaitForExitAsync());
        }
        catch (Exception error) when (LocalError(error)) { }
    }

    private static string? StatusText(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = Regex.Replace(value, @"[\s\p{Cc}\p{Cf}]+", " ").Trim();
        if (text.Length == 0 || text.Contains("://", StringComparison.Ordinal) ||
            text.Contains('\\') || Regex.IsMatch(text, @"(?:gh[pousr]_|github_pat_)[A-Za-z0-9_]{8,}")) return null;
        return text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    private static void ReadCodexStates(JsonElement root, DateTimeOffset now, Dictionary<string, string> states)
    {
            if (Field(root, "recent") is not { ValueKind: JsonValueKind.Array } recent) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in recent.EnumerateArray().Reverse().Take(80))
            {
                var uuid = CodexPrefix + String(item, "key");
                if (Recognize(uuid) == null || !seen.Add(uuid) || !Age(item, "at", now, 120)) continue;
                var result = Field(item, "result");
                var status = String(result, "status");
                var state = Field(result, "ok").ValueKind switch
                {
                    JsonValueKind.False when status == "trust" => Confirmation,
                    JsonValueKind.False => Failed,
                    JsonValueKind.True when status == "submitted" => String(result, "completion") switch
                    {
                        "completed" => Completed,
                        "failed" or "empty" or "interrupted" or "unconfirmed" => Failed,
                        null when Age(root, "observedAt", now, 30) => Running,
                        _ => null
                    },
                    JsonValueKind.True => Completed,
                    _ => null
                };
                if (state != null) states[uuid] = state;
            }
    }

    internal static string Explain(string problem) => (problem switch
    {
        Missing => "이 PC에서 필요한 플러그인을 찾지 못했습니다.",
        Invalid => "플러그인 버전이나 실행 연결을 확인하지 못했습니다.",
        _ => "플러그인 응답을 확인하지 못했습니다. 열린 앱에서 결과를 확인해 주세요."
    }) + " 이 키는 Stream Dock 기기에서도 사용할 수 있습니다.";

    internal static string? StateLabel(string? state) => state switch
    {
        Running => "실행 중", Completed => "완료", Failed => "실행 확인 실패", Confirmation => "확인 필요", _ => null
    };

    private async Task<int> LaunchGitHub(ProcessStartInfo start, CancellationToken cancel)
    {
        githubProcess?.Dispose();
        var process = Process.Start(start) ?? throw new InvalidOperationException();
        githubProcess = process;
        _ = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await process.WaitForExitAsync(cancel);
        return process.ExitCode;
    }

    private static async Task<string?> ReadReply(Stream pipe, CancellationToken cancel)
    {
        var buffer = new byte[32];
        for (var length = 0; length < buffer.Length; length++)
        {
            if (await pipe.ReadAsync(buffer.AsMemory(length, 1), cancel) == 0) return null;
            if (buffer[length] == '\n') return System.Text.Encoding.ASCII.GetString(buffer, 0, length).TrimEnd('\r');
        }
        return null;
    }

    private static string? Target(PcMiraBoxMonitor.Display? display)
    {
        var name = display?.DeviceName;
        if (name?.StartsWith(@"\\.\", StringComparison.Ordinal) == true) name = name[4..];
        return name != null && Regex.IsMatch(name, @"\ADISPLAY[0-9]{1,6}\z") ? name : null;
    }

    private bool Match(OpenFiles files, string path, string expected)
    {
        if (files.Hashes.TryGetValue(path, out var checkedHash)) return checkedHash == expected;
        var stream = files.Open(path, 64 * 1024 * 1024);
        var stamp = Stamp(path)!;
        if (!files.Fresh && hashes.TryGetValue(path, out var match) && match.Stamp == stamp) return match.Hash == expected;
        stream.Position = 0;
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        hashes[path] = (stamp, hash);
        files.Hashes[path] = hash;
        return hash == expected;
    }

    private static void RejectLinks(string path)
    {
        for (string? part = path; part != null; part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) throw new IOException();
    }

    private static JsonDocument ReadState(string path, int limit)
    {
        RejectLinks(path);
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[limit + 1];
        var bytes = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (bytes > limit) throw new IOException();
        return JsonDocument.Parse(buffer.AsMemory(0, bytes));
    }

    private static Fingerprint? Stamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.CreationTimeUtc.Ticks, file.LastWriteTimeUtc.Ticks, file.Length) : null;
    }

    private static string Revision(string discriminator, params string[] paths) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { discriminator, stamps = paths.Select(Stamp).ToArray() })));

    private static bool Age(JsonElement row, string field, DateTimeOffset now, int seconds) =>
        DateTimeOffset.TryParse(String(row, field), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) &&
        at <= now && now - at <= TimeSpan.FromSeconds(seconds);

    private static JsonElement Field(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var field) ? field : default;
    private static string? String(JsonElement value, string key) => Field(value, key) is { ValueKind: JsonValueKind.String } field ? field.GetString() : null;
    private static bool LocalError(Exception error) => error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or Win32Exception;

    private sealed class OpenFiles(bool fresh = false) : IDisposable
    {
        private readonly Dictionary<string, FileStream> opened = new(StringComparer.OrdinalIgnoreCase);
        internal bool Fresh => fresh;
        internal Dictionary<string, string> Hashes { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal FileStream Open(string path, int limit)
        {
            if (opened.TryGetValue(path, out var existing)) return existing;
            RejectLinks(path);
            var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= limit) { opened[path] = stream; return stream; }
            stream.Dispose();
            throw new IOException();
        }
        internal JsonDocument Json(string path, int limit)
        {
            var stream = Open(path, limit);
            stream.Position = 0;
            return JsonDocument.Parse(stream);
        }
        public void Dispose()
        {
            foreach (var stream in opened.Values) stream.Dispose();
            opened.Clear();
        }
    }

    private static bool TrustedPipeServer(NamedPipeClientStream pipe, string script)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid > int.MaxValue) return false;
        using var process = Process.GetProcessById((int)pid);
        var image = process.MainModule?.FileName;
        var knownRuntime = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(root => Path.Combine(Environment.GetFolderPath(root), "StreamDock", "node", "node20.exe"))
            .Any(path => Path.IsPathFullyQualified(path) && string.Equals(path, image, StringComparison.OrdinalIgnoreCase));
        if (!knownRuntime || image == null || process.StartTime.ToUniversalTime() < File.GetLastWriteTimeUtc(script)) return false;
        using var files = new OpenFiles();
        if (Convert.ToHexString(SHA256.HashData(files.Open(image, 128 * 1024 * 1024))) !=
            "CCC62758D85434502141611B18AF5FDBBC5C9087FACAF4A7900D454F3D2FDD48") return false;

        // Query the connected server's command line through its process handle, without running a shell or exposing its arguments.
        using var handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle.IsInvalid) return false;
        const int commandLineInformation = 60;
        NtQueryInformationProcess(handle, commandLineInformation, 0, 0, out var size);
        if (size is < 16 or > 65_536) return false;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryInformationProcess(handle, commandLineInformation, buffer, size, out _) != 0) return false;
            var commandLine = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            var argv = CommandLineToArgvW(commandLine, out var count);
            if (argv == 0) return false;
            try
            {
                return count >= 2 && string.Equals(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)), script, StringComparison.OrdinalIgnoreCase);
            }
            finally { LocalFree(argv); }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WaitNamedPipe(string name, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeProcessHandle process, int information, nint buffer, int size, out int needed);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CommandLineToArgvW(nint commandLine, out int count);
    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);
}
