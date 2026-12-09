using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace ProPig.Habits;

// Label, target and launch rules for local deck keys. The retired shortcut dock used the same rules.
internal static class GeuttunDeckTargets
{
    internal const int LabelLimit = 48;

    internal static bool ValidLabel(string? label) => label is { Length: > 0 and <= LabelLimit } && !string.IsNullOrWhiteSpace(label) &&
        !label.Any(ch => char.IsControl(ch) || char.GetUnicodeCategory(ch) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    private static Uri? WebTarget(string target) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;

    private static bool ValidTargetShape(string kind, string target) => target is { Length: > 0 and <= 2048 } && !target.Any(char.IsControl) &&
        (kind == "web" ? WebTarget(target) != null : kind is "app" or "folder" && Path.IsPathFullyQualified(target));

    internal static bool CanAdd(string kind, string target) => ValidTargetShape(kind, target) &&
        (kind == "web" || WindowsLaunchTarget.Resolve(target) is { } resolved && (kind == "folder") == (resolved.Folder != null));

    internal static string Launch(string kind, string target, Func<bool> current)
    {
        try
        {
            if (!current()) return "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
            if (kind == "web" && WebTarget(target) is { } url)
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            else if (WindowsLaunchTarget.Resolve(target) is { } resolved && (kind == "folder") == (resolved.Folder != null))
            {
                if (!current()) return "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
                if (resolved is { Packaged: true, AppId: { } appId }) WindowsLaunchTarget.ActivatePackage(appId);
                else Process.Start(resolved.StartInfo())?.Dispose();
            }
            else return "저장한 바로가기 대상을 찾을 수 없습니다.";
            return "Windows에 요청했습니다.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or ArgumentException or COMException)
        {
            return "이 PC에서 저장한 바로가기를 열지 못했습니다.";
        }
    }
}
