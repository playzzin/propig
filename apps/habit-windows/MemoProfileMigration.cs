using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal static class MemoProfileMigration
{
    internal static async Task ImportAsync(string directory, LocalMemoStore store, ProPigWindow parent,
        CancellationToken cancel, Action? checkAccount = null)
    {
        if (store.Exists) return;
        await store.MigrationGate.WaitAsync(cancel);
        try
        {
            if (!store.Exists)
            {
                var account = store as AccountMemoStore;
                string[] prefixes = account == null ? [GuestMemoStore.LegacyKeyPrefix] : [account.JournalPrefix, account.DraftPrefix];
                var rows = account?.AppliedGeneration != null ? new Dictionary<string, string?>() :
                    await ReadProfileAsync(directory, account?.Uid, parent, prefixes, cancel);
                cancel.ThrowIfCancellationRequested();
                if (account != null) account.Initialize(rows, checkAccount ?? throw new InvalidOperationException("Account required."));
                else ((GuestMemoStore)store).Initialize(rows);
            }
        }
        finally { store.MigrationGate.Release(); }
    }

    private static async Task<Dictionary<string, string?>> ReadProfileAsync(string directory, string? uid,
        ProPigWindow parent, string[] prefixes, CancellationToken cancel)
    {
        return await LegacyWidgetProfile.ReadAsync(directory, DesktopSurface.Memo, uid, parent, [], async (core, address, marker) =>
        {
            var serializedPrefixes = JsonSerializer.Serialize(prefixes);
            var script = $$"""
                (() => {
                  if (location.href !== '{{address}}' || document.title !== '{{marker}}') return null;
                  const result = Object.create(null);
                  for (let i = 0; i < localStorage.length; i++) {
                    const key = localStorage.key(i);
                    const prefix = {{serializedPrefixes}}.find(item => key?.startsWith(item));
                    if (!prefix || !/^[A-Za-z0-9_-]{1,128}$/.test(key.slice(prefix.length))) continue;
                    const value = localStorage.getItem(key);
                    if (value === null) continue;
                    // Transfer the exact UTF-16 code units, including unpaired surrogates in damaged rows.
                    let bytes = '';
                    for (let j = 0; j < value.length; j++) {
                      const unit = value.charCodeAt(j);
                      bytes += String.fromCharCode(unit & 255, unit >>> 8);
                    }
                    result[key] = btoa(bytes);
                  }
                  return result;
                })()
                """;
            var exported = await core.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(6), cancel);
            return JsonSerializer.Deserialize<Dictionary<string, string?>>(exported)
                ?? throw new InvalidDataException("이전 메모를 읽지 못했어요.");
        }, cancel);
    }
}

internal static class LegacyWidgetProfile
{
    internal static async Task<T> ReadAsync<T>(string directory, DesktopSurface surface, string? uid, ProPigWindow parent, T missing,
        Func<CoreWebView2, string, string, Task<T>> read, CancellationToken cancel)
    {
        var (folder, profile) = DesktopWorkspace.StorageFor(surface, uid);
        var (root, name, profileExists) = WidgetBrowserEnvironment.StoragePath(directory, folder, profile, checkAccess: true);
        var profilePath = Path.Combine(root, "EBWebView", "WV2Profile_" + name);
        if (!profileExists) return missing;

        // Read the exact prior profile at its original origin. The controller renders no window
        // content and loads a local response with no app scripts, network resources or host objects.
        var handle = new WindowInteropHelper(parent).Handle;
        using var browser = WidgetBrowserEnvironment.Acquire(directory, folder, profile, out var selected);
        var environment = await browser.Environment;
        cancel.ThrowIfCancellationRequested();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = selected;
        var controller = await environment.CreateCoreWebView2ControllerAsync(handle, options);
        try
        {
            cancel.ThrowIfCancellationRequested();
            controller.IsVisible = false;
            var core = controller.CoreWebView2;
            if (core.Profile.IsInPrivateModeEnabled ||
                !Path.TrimEndingDirectorySeparator(Path.GetFullPath(core.Profile.ProfilePath))
                    .Equals(profilePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("이전 위젯 프로필을 확인하지 못했어요.");

            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            var marker = Guid.NewGuid().ToString("N");
            var path = surface == DesktopSurface.Memo ? "/propig/desktop/memo" : DesktopWorkspace.EntryPath(surface);
            var address = FirebaseHabits.WebOrigin + path + "?desktop-import=" + marker;
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, args) =>
            {
                args.Response = args.Request.Uri == address && args.Request.Method == "GET" &&
                    args.ResourceContext == CoreWebView2WebResourceContext.Document
                    ? environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(
                        $"<!doctype html><meta charset=utf-8><title>{marker}</title>")), 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'")
                    : environment.CreateWebResourceResponse(null, 403, "Denied", "");
            };
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != address;
            core.NavigationCompleted += (_, args) => loaded.TrySetResult(args.IsSuccess && core.Source == address);
            core.Navigate(address);
            if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(12), cancel))
                throw new InvalidDataException("이전 위젯 저장소를 열지 못했어요.");
            return await read(core, address, marker);
        }
        finally { controller.Close(); }
    }
}
