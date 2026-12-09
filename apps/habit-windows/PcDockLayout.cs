using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace ProPig.Habits;

internal sealed record PcDockCustom(string Id, string Label, string Kind, string Target);
internal sealed record PcDockItem(string Id, string Label, string Part, string Kind, bool Offline);
internal sealed record PcDockEdit(string[] Order, string[] Hidden, PcDockCustom[] Custom);
internal sealed record PcDockRow(PcDockItem Item, bool Visible, PcDockCustom? Custom = null);

internal static class PcDockLayout
{
    internal const int CustomLimit = 32;
    internal const int LabelLimit = 48;

    private static readonly PcDockRow[] Defaults = [
        BuiltIn("chatgpt", "web-shortcuts", "web"), BuiltIn("gemini", "web-shortcuts", "web"),
        .. PcWidgetActions.LocalApps.Select(id => BuiltIn(id, "app-shortcuts", "app")),
        BuiltIn("drive", "tool-shortcuts", "web"),
        .. PcWidgetActions.LocalTools.Take(3).Select(id => BuiltIn(id, "tool-shortcuts", "tool")),
        BuiltIn("ai-panel", "tool-shortcuts", "tool"),
        .. PcWidgetActions.LocalTools.Skip(3).Select(id => BuiltIn(id, "tool-shortcuts", "tool")),
    ];

    private static PcDockRow BuiltIn(string id, string part, string kind) =>
        new(new(id, PcWidgetActions.DockName(id), part, kind, PcWidgetActions.IsLocalDockAction(id)), true);

    internal static PcDockRow[] Read(PcDeviceLink? link)
    {
        var hidden = (link?.HiddenDock ?? []).ToHashSet(StringComparer.Ordinal);
        var rows = new Dictionary<string, PcDockRow>(StringComparer.Ordinal);
        foreach (var row in Defaults) rows.Add(row.Item.Id, row);
        foreach (var entry in (link?.CustomDock ?? []).Take(CustomLimit))
        {
            if (entry == null || !Guid.TryParseExact(entry.Id, "N", out _) || !ValidLabel(entry.Label) ||
                !ValidTargetShape(entry.Kind, entry.Target)) continue;
            rows.TryAdd(entry.Id, CustomRow(entry));
        }

        return (link?.DockOrder ?? []).Take(Defaults.Length + CustomLimit).Concat(rows.Keys)
            .Distinct(StringComparer.Ordinal).Where(id => id != null && rows.ContainsKey(id))
            .Select(id => rows[id] with { Visible = !hidden.Contains(id) }).ToArray();
    }

    internal static PcDockRow CustomRow(PcDockCustom entry) => new(new(entry.Id, entry.Label, entry.Kind switch
    {
        "web" => "web-shortcuts",
        "app" => "app-shortcuts",
        _ => "tool-shortcuts"
    }, entry.Kind, entry.Kind != "web"), true, entry);

    internal static bool ValidLabel(string? label) => label is { Length: > 0 and <= LabelLimit } && !string.IsNullOrWhiteSpace(label) &&
        !label.Any(ch => char.IsControl(ch) || char.GetUnicodeCategory(ch) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    private static Uri? WebTarget(string target) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;

    private static bool ValidTargetShape(string kind, string target) => target is { Length: > 0 and <= 2048 } && !target.Any(char.IsControl) &&
        (kind == "web" ? WebTarget(target) != null : kind is "app" or "folder" && Path.IsPathFullyQualified(target));

    internal static bool CanAdd(string kind, string target) => ValidTargetShape(kind, target) &&
        (kind == "web" || WindowsLaunchTarget.Resolve(target) is { } resolved && (kind == "folder") == (resolved.Folder != null));

    internal static string Launch(PcDockCustom entry, Func<bool> current)
    {
        try
        {
            if (!current()) return "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
            if (entry.Kind == "web" && WebTarget(entry.Target) is { } url)
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            else if (WindowsLaunchTarget.Resolve(entry.Target) is { } target && (entry.Kind == "folder") == (target.Folder != null))
            {
                if (!current()) return "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
                if (target is { Packaged: true, AppId: { } appId }) WindowsLaunchTarget.ActivatePackage(appId);
                else Process.Start(target.StartInfo())?.Dispose();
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
