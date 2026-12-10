using System.IO;
using System.Windows.Automation;

namespace ProPig.Habits;

internal static partial class QuickLauncherOpenWindows
{
    private static readonly string[] SecretFields = ["access_token", "id_token", "refresh_token", "token", "authorization",
        "code", "password", "passwd", "passphrase", "pwd", "api_key", "apikey", "client_secret", "secret", "session", "sessionid",
        "auth", "credential", "signature", "sig", "ticket", "samlresponse", "samlrequest", "assertion", "jwt",
        "x-amz-signature", "x-goog-signature", "x-amz-credential", "x-goog-credential"];
    private static readonly string[] LoginPaths = ["login", "log-in", "signin", "sign-in", "password", "passwords",
        "oauth", "oauth2", "authorize", "authorization", "recover", "reset-password", "password-reset", "resetpassword"];
    private static readonly string[] NormalProfiles = ["your profile", "your chrome profile", "google account", "chrome profile",
        "profile", "personal profile", "personal", "microsoft account", "사용자 프로필", "내 프로필", "프로필", "개인 프로필",
        "Google 계정", "Microsoft 계정", "사용자 계정"];
    private static bool Contains(string a, string b) => a.Contains(b, StringComparison.OrdinalIgnoreCase);

    // Only the address bar and, for an elided scheme, the top-level document's URL metadata are
    // compared. Never infer https, read omnibox drafts, or retain navigation/authentication secrets.
    internal static string? BrowserAddress(string? address, string? document, bool normalProfile, bool password, bool editing)
    {
        if (!normalProfile || password || editing || string.IsNullOrWhiteSpace(address) || address.Length > 2048 ||
            address.Any(char.IsWhiteSpace) || address.Any(char.IsControl) || address.Contains('\\')) return null;
        var bar = GeuttunDeckDropTargets.Web(address);
        Uri? page = null;
        if (!string.IsNullOrEmpty(document))
        {
            page = GeuttunDeckDropTargets.Web(document);
            if (page == null || !WindowsLaunchMonitor.MatchesBrowserAddress(page, address, allowElision: bar == null)) return null;
        }
        var url = page ?? bar;
        if (url == null || url.IdnHost is "accounts.google.com" or "passwords.google.com" or "login.microsoftonline.com" or "login.live.com")
            return null;
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        if (path.Split('/').Any(segment => LoginPaths.Contains(segment, StringComparer.OrdinalIgnoreCase))) return null;
        // Auth parameters can occur in a query, fragment or redirect URI. Check decoded parameter
        // names only; no network lookup, cookie, browser profile or password field is touched.
        var fields = Uri.UnescapeDataString(url.Query + "&" + url.Fragment);
        foreach (var part in fields.Split(['?', '#', '&', ';']))
        {
            int equals = part.IndexOf('=');
            if (equals < 0) continue;
            var key = part[..equals].Trim();
            if (SecretFields.Contains(key, StringComparer.OrdinalIgnoreCase) ||
                key.EndsWith("_token", StringComparison.OrdinalIgnoreCase)) return null;
        }
        return url.AbsoluteUri;
    }

    private static string? ChromeAddress(WindowsLaunchMonitor.QuickWindow w, CancellationToken token)
    {
        if (token.IsCancellationRequested) return null;
        var root = AutomationElement.FromHandle(w.Handle);
        if (root.Current.ProcessId != w.Pid) return null;
        if (WindowsLaunchMonitor.QuickForeground(w.Handle) && AutomationElement.FocusedElement?.Current.IsPassword == true) return null;
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.ProcessIdProperty);
        var walker = TreeWalker.RawViewWalker;
        var queue = new Queue<(AutomationElement Parent, bool Toolbar, int Depth)>();
        queue.Enqueue((root, false, 0));
        AutomationElement? address = null, doc = null;
        bool normal = false;
        int visits = 0;
        while (queue.TryDequeue(out var entry))
        {
            if (token.IsCancellationRequested) return null;
            for (var node = walker.GetFirstChild(entry.Parent, cache); node != null; node = walker.GetNextSibling(node, cache))
            {
                if (++visits > 220 || token.IsCancellationRequested) return null;
                var props = node.Cached;
                var type = props.ControlType;
                if (props.IsOffscreen) continue;
                if (type == ControlType.Document)
                {
                    // Chromium also exposes extension/sidebar/new-tab placeholder documents as visible.
                    // Only the native renderer root supplies the page URL. Ignore other documents entirely.
                    if (props.AutomationId != "RootWebArea") continue;
                    if (doc != null) return null;
                    doc = node;
                    continue;
                }
                if (props.ProcessId != w.Pid) continue;
                var tag = props.ClassName + " " + props.AutomationId;
                if (type == ControlType.Tab || type == ControlType.TabItem || Contains(tag, "TabStrip") ||
                    type == ControlType.Menu || type == ControlType.MenuItem || type == ControlType.List ||
                    type == ControlType.ListItem || type == ControlType.DataGrid || type == ControlType.Tree ||
                    type == ControlType.Text || type == ControlType.Image) continue;
                var toolbar = entry.Toolbar || type == ControlType.ToolBar || Contains(tag, "toolbar");
                if (SensitiveCaption(tag) || Contains(tag, "GuestToolbar")) return null;
                if (type == ControlType.Button || type == ControlType.SplitButton)
                {
                    bool avatar = Contains(tag, "avatar") || Contains(tag, "profile") || Contains(tag, "account");
                    if (!toolbar && !avatar) continue;
                    var label = node.Current.Name ?? "";
                    if (SensitiveCaption(label)) return null;
                    if (avatar && (NormalProfiles.Any(word => Contains(label, word)) ||
                        label.Equals("You", StringComparison.OrdinalIgnoreCase) || label == "나")) normal = true;
                    continue;
                }
                if (type == ControlType.Edit)
                {
                    if (toolbar && (Contains(tag, "OmniboxViewViews") || props.AutomationId == "addressEditBox"))
                    {
                        if (address != null) return null;
                        address = node;
                    }
                    continue;
                }
                // Structural containers in the browser window only. Never enter editors, tab lists,
                // web content exposed as a custom control, tooltips or context menus.
                if (type != ControlType.Pane && type != ControlType.Group && type != ControlType.ToolBar &&
                    type != ControlType.Custom && type != ControlType.Window && type != ControlType.ComboBox) continue;
                if (Contains(tag, "RenderWidgetHost") || Contains(tag, "WebView"))
                {
                    // If a renderer exposes a document directly, allow just its top-level URL metadata.
                    for (var child = walker.GetFirstChild(node, cache); child != null; child = walker.GetNextSibling(child, cache))
                    {
                        if (++visits > 220 || token.IsCancellationRequested) return null;
                        if (!Contains(tag, "RenderWidgetHost") || child.Cached.ControlType != ControlType.Document ||
                            child.Cached.AutomationId != "RootWebArea" || child.Cached.IsOffscreen) continue;
                        if (doc != null) return null;
                        doc = child;
                    }
                    continue;
                }
                if (entry.Depth >= 14) return null;
                queue.Enqueue((node, toolbar, entry.Depth + 1));
            }
        }
        if (token.IsCancellationRequested || !normal || address == null ||
            address.Current.IsPassword || address.Current.HasKeyboardFocus || !address.Current.IsEnabled ||
            !address.TryGetCurrentPattern(ValuePattern.Pattern, out var bar)) return null;
        if (doc?.Current.IsPassword == true) return null;
        var raw = ((ValuePattern)bar).Current.Value;
        var document = doc != null && doc.TryGetCurrentPattern(ValuePattern.Pattern, out var value)
            ? ((ValuePattern)value).Current.Value : null;
        return !token.IsCancellationRequested && raw == ((ValuePattern)bar).Current.Value &&
            WindowsLaunchMonitor.QuickVisible(w.Handle, w.Pid)
            ? BrowserAddress(raw, document, normal, false, address.Current.HasKeyboardFocus) : null;
    }
}

internal partial class WindowsLaunchMonitor
{
    internal static bool QuickForeground(nint handle) => GetAncestor(GetForegroundWindow(), 2) == handle;
}
