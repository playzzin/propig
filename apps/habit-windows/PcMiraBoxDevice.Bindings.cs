using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace ProPig.Habits;

internal static partial class PcMiraBoxDevice
{
    private static Key Binding(int index, JsonElement action, bool local, bool ownedLocal)
    {
        var uuid = Str(action, "UUID") ?? "";
        var id = Str(action, "ActionID") ?? "";
        var settings = Field(action, "Settings");
        Command? command = null;
        PcMiraBoxHotkey? hotkey = null;
        string? reason = null, webHost = null;
        string label;
        var valid = Str(action, "Controller") is null or "" or "Keypad" && id.Length <= 128 && uuid.Length <= 200;
        if (uuid == "com.hotspot.streamdock.system.website")
        {
            label = "웹";
            var path = Str(settings, "path");
            if (path is { Length: > 0 and <= 8192 } && !path.Any(char.IsControl) && path.IndexOfAny(['"', '\\']) < 0
                && Uri.TryCreate(path, UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
                && url.Host.Length > 0 && url.UserInfo.Length == 0)
            {
                if (local) webHost = url.Host;
                if (Field(settings, "openInBrowser").ValueKind == JsonValueKind.True && string.IsNullOrEmpty(Str(settings, "browser")))
                    command = new(url.AbsoluteUri, Shell: true);
            }
        }
        else if (uuid == "com.hotspot.streamdock.system.open")
        {
            label = "앱";
            if (ownedLocal && valid)
            {
                if (WindowsLaunchTarget.Resolve(Str(settings, "path")) is { } target)
                {
                    if (target.Folder != null) label = "폴더";
                    command = new(target.Executable, LocalTarget: target);
                }
                else reason = "local-target-unavailable";
            }
            else if (valid)
            {
                try
                {
                    var path = LocalPath(Str(settings, "path"));
                    if (path != null && Directory.Exists(path))
                    {
                        label = "폴더";
                        command = new(Path.Combine(Windows, "explorer.exe"), path);
                    }
                    else if (path != null && File.Exists(path)) command = SharedApp(path);
                }
                catch (Exception e) when (Unavailable(e)) { }
                if (local && command == null) reason = "local-target-unavailable";
            }
        }
        else if (uuid.StartsWith(PcMiraBoxSpecial.GitHubPrefix, StringComparison.Ordinal)) label = "GitHub";
        else if (uuid.StartsWith(PcMiraBoxSpecial.CodexPrefix, StringComparison.Ordinal)) label = "Codex";
        else if (uuid == "com.hotspot.streamdock.system.hotkey")
        {
            label = "단축키";
            if (ownedLocal && valid && id.Length > 0) hotkey = PcMiraBoxHotkey.Read(settings);
        }
        else label = "동작";
        if (!valid) command = null;
        return new(index, label, id, uuid, command) { WebHost = webHost, Hotkey = hotkey,
            Special = ownedLocal && valid && id.Length > 0 ? PcMiraBoxSpecial.Recognize(uuid) : null,
            UnavailableReason = local && command == null && hotkey == null ? reason ?? "physical-only" : null };
    }

    private static Key KnobBinding(int index, JsonElement action, bool ownedLocal)
    {
        var uuid = Str(action, "UUID") ?? "";
        var id = Str(action, "ActionID") ?? "";
        var settings = Field(action, "Settings");
        var knob = MiraBoxKnob.None;
        if (ownedLocal && id.Length is > 0 and <= 128 && Str(action, "Controller") == "Knob")
        {
            knob = uuid switch
            {
                "com.hotspot.streamdock.profile.rotate" when
                    Str(settings, "DeviceUUID") == "" && Str(settings, "ProfileUUID") == "" => MiraBoxKnob.Scene,
                "com.hotspot.streamdock.system.volume" when
                    Field(settings, "actionIdx") is { ValueKind: JsonValueKind.Number } value &&
                    value.TryGetInt32(out var actionIndex) && actionIndex == 0 => MiraBoxKnob.Volume,
                _ => MiraBoxKnob.None
            };
        }
        return new(index, "노브", id, uuid, null) { Knob = knob,
            UnavailableReason = knob == MiraBoxKnob.None ? "physical-only" : null };
    }

    private static string? LocalPath(string? text)
    {
        if (text is not { Length: >= 3 and <= 2048 } || !char.IsAsciiLetter(text[0]) || text[1] != ':'
            || text[2] is not ('\\' or '/') || text.AsSpan(2).Contains(':') || text.Contains('"') || text.Any(char.IsControl)) return null;
        return Path.GetFullPath(text);
    }

    private static readonly Lazy<HashSet<string>> AllowedApps = new(BuildAppPaths);
    private static HashSet<string> BuildAppPaths()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string local = Folder(Environment.SpecialFolder.LocalApplicationData), roaming = Folder(Environment.SpecialFolder.ApplicationData);
        foreach (var prefix in ProgramRoots)
            foreach (var relative in new[] { @"Google\Chrome\Application\chrome.exe", @"Microsoft\Edge\Application\msedge.exe",
                @"Mozilla Firefox\firefox.exe", @"Kakao\KakaoTalk\KakaoTalk.exe", @"Aside\Application\Aside.exe", @"Proton\VPN\ProtonVPN.Launcher.exe" })
                allowed.Add(Path.Combine(prefix, relative));
        foreach (var relative in new[] { @"GitHubDesktop\GitHubDesktop.exe", @"Google\Chrome\Application\chrome.exe", @"Aside\Application\Aside.exe",
            @"Slack\slack.exe", @"Programs\Microsoft VS Code\Code.exe", @"Programs\Antigravity\Antigravity.exe" })
            allowed.Add(Path.Combine(local, relative));
        allowed.Add(Path.Combine(roaming, @"Telegram Desktop\Telegram.exe"));
        foreach (var name in new[] { "Slack.exe", "Codex.exe", "Claude.exe" }) allowed.Add(Path.Combine(local, "Microsoft", "WindowsApps", name));
        allowed.UnionWith(VendorApps);
        allowed.Add(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        allowed.Add(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"));
        return allowed;
    }

    // The shared command authority keeps its existing executable and argument restrictions.
    private static Command? SharedApp(string path)
    {
        string? argument = null;
        string? shortcut = null;
        if (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            shortcut = path;
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic? shell = null, link = null;
            try
            {
                shell = Activator.CreateInstance(type);
                if (shell == null) return null;
                link = shell.CreateShortcut(path);
                if (LocalPath((string?)link.TargetPath) is not string target || !File.Exists(target)) return null;
                path = target;
                string args = (string?)link.Arguments ?? "";
                if (args != "")
                {
                    if (!Path.GetFileName(path).Equals("Aside.exe", StringComparison.OrdinalIgnoreCase)
                        || args is not ("--source-shortcut-location=start-menu" or "--source-shortcut-location=desktop" or "--source-shortcut-location=taskbar")) return null;
                    argument = args;
                }
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject((object)link);
                if (shell != null) Marshal.FinalReleaseComObject((object)shell);
            }
        }
        return AllowedApps.Value.Contains(path) ? new(path, argument, Shortcut: shortcut) : null;
    }
}
