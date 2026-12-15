using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ProPig.Habits;

internal sealed class WidgetWebHost : DockPanel, IDisposable
{
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button retry = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel notice;
    private bool disposed;
    internal bool CanceledByDisposal(Exception? error) =>
        disposed && error is COMException { HResult: unchecked((int)0x80004004) }; // E_ABORT
    private WidgetBrowserEnvironment? browser;
    private ProPigWindow? owner;
    private void OnWindowStateChanged(object? sender, EventArgs args) => UpdateMemoryTarget();
    private void UpdateMemoryTarget()
    {
        if (disposed || View.CoreWebView2 is not { } core) return;
        var background = !IsVisible || owner is { IsWidgetCollapsed: true } or { WindowState: WindowState.Minimized };
        try { core.MemoryUsageTargetLevel = background ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
        catch (Exception e) when (e is COMException or NotImplementedException or InvalidOperationException) { }
    }
    internal WebView2 View { get; } = new();
    internal WidgetWebHost(string loading, Thickness padding, Func<Task> recover)
    {
        status.Text = loading;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        retry.Style = (Style)Application.Current.FindResource("HabitButton");
        retry.Click += async (_, _) => await recover();
        notice = new StackPanel { Margin = padding, Children = { status, retry } };
        SetDock(notice, Dock.Top);
        Children.Add(notice);
        Children.Add(View);
    }

    internal async Task<CoreWebView2?> InitializeAsync(string dataDirectory, string folder, string? profile,
        bool webMessages, CancellationToken cancel = default, bool appOwnedPage = true)
    {
        browser = WidgetBrowserEnvironment.Acquire(dataDirectory, folder, profile, out var browserProfile);
        var environment = await browser.Environment;
        if (disposed || cancel.IsCancellationRequested) return null;
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = profile == null;
        if (browserProfile != null) options.ProfileName = browserProfile;
        ProPigWindow.PrepareWebWidgetSurface(View);
        try { await View.EnsureCoreWebView2Async(environment, options); }
        catch (COMException e) when (CanceledByDisposal(e)) { return null; }
        if (disposed || cancel.IsCancellationRequested) return null;
        if (appOwnedPage) await ProPigWindow.ApplyWebWidgetSurface(View);
        if (disposed || cancel.IsCancellationRequested) return null;

        var core = View.CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsWebMessageEnabled = webMessages;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        if (appOwnedPage) ProPigWindow.ConfigureWebWidgetMenu(View, core);
        else
        {
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
        }
        owner = Window.GetWindow(this) as ProPigWindow;
        if (owner != null)
        {
            owner.WidgetCollapseChanged += UpdateMemoryTarget;
            owner.StateChanged += OnWindowStateChanged;
        }
        IsVisibleChanged += (_, _) => UpdateMemoryTarget();
        UpdateMemoryTarget();
        return core;
    }

    // A reload can only return to the configured renderer. The query selects the panel, note or menu.
    internal static bool IsEntry(Uri entry, string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0
        && uri.GetLeftPart(UriPartial.Authority) == entry.GetLeftPart(UriPartial.Authority)
        && uri.AbsolutePath.TrimEnd('/') == entry.AbsolutePath && uri.Query == entry.Query;

    internal void ShowLoading()
    {
        notice.Visibility = Visibility.Visible;
    }

    internal void ShowContent()
    {
        notice.Visibility = Visibility.Collapsed;
        View.Visibility = Visibility.Visible;
    }

    internal void ShowFailure(string message, string action)
    {
        if (disposed) return;
        View.Visibility = Visibility.Collapsed;
        status.Text = "⚠ " + message;
        AutomationProperties.SetName(status, message);
        retry.Content = action;
        AutomationProperties.SetName(retry, action);
        retry.Visibility = notice.Visibility = Visibility.Visible;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (owner != null)
        {
            owner.WidgetCollapseChanged -= UpdateMemoryTarget;
            owner.StateChanged -= OnWindowStateChanged;
        }
        View.Dispose();
        browser?.Dispose();
    }
}
