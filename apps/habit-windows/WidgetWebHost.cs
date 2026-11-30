using System.IO;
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
    private readonly Grid renderers = new();
    private LocalPcWidgetView? local;
    private bool remoteReady;
    private bool disposed;
    internal WebView2 View { get; } = new();
    internal bool ShowingLocal => local?.Visibility == Visibility.Visible;
    internal int? RemoteMiraFocus { private get; set; }
    private int? localMiraFocus;
    internal event Action? ContentShown;

    internal WidgetWebHost(string loading, Thickness padding, Func<Task> recover)
    {
        status.Text = loading;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        retry.Style = (Style)Application.Current.FindResource("HabitButton");
        retry.Click += async (_, _) => await recover();
        notice = new StackPanel { Margin = padding, Children = { status, retry } };
        SetDock(notice, Dock.Top);
        Children.Add(notice);
        renderers.Children.Add(View);
        Children.Add(renderers);
    }

    internal void UseLocalRenderer(LocalPcWidgetView fallback)
    {
        local = fallback;
        fallback.ActionFinished += ShowReadyContent;
        renderers.Children.Add(fallback);
        ShowLoading();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement value) => local?.ApplyPresentation(value);
    internal void OpenLocalSettings() => local?.OpenSettings();

    internal int? TakeLocalMiraFocus()
    {
        var index = localMiraFocus;
        localMiraFocus = null;
        return index;
    }

    private void ShowLocal()
    {
        if (local == null) return;
        var wasFocused = View.IsKeyboardFocusWithin;
        View.Visibility = Visibility.Collapsed;
        local.Visibility = Visibility.Visible;
        if (RemoteMiraFocus is int index) local.RestoreMiraFocus(index, wasFocused);
        RemoteMiraFocus = null;
    }

    internal async Task<CoreWebView2?> InitializeAsync(string dataDirectory, string folder, string? profile,
        bool webMessages, CancellationToken cancel = default)
    {
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(dataDirectory, folder));
        if (disposed || cancel.IsCancellationRequested) return null;
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = profile == null;
        if (profile != null) options.ProfileName = profile;
        ProPigWindow.PrepareWebWidgetSurface(View);
        await View.EnsureCoreWebView2Async(environment, options);
        if (disposed || cancel.IsCancellationRequested) return null;
        await ProPigWindow.ApplyWebWidgetSurface(View);
        if (disposed || cancel.IsCancellationRequested) return null;

        var core = View.CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsWebMessageEnabled = webMessages;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        ProPigWindow.ConfigureWebWidgetMenu(View, core);
        return core;
    }

    // A reload can only return to the configured renderer. The query selects the panel, note or menu.
    internal static bool IsEntry(Uri entry, string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0
        && uri.GetLeftPart(UriPartial.Authority) == entry.GetLeftPart(UriPartial.Authority)
        && uri.AbsolutePath.TrimEnd('/') == entry.AbsolutePath && uri.Query == entry.Query;

    internal void ShowLoading()
    {
        remoteReady = false;
        if (local == null) { notice.Visibility = Visibility.Visible; return; }
        notice.Visibility = Visibility.Collapsed;
        local.SetConnectionStatus("온라인 화면을 확인하는 중입니다.");
        ShowLocal();
    }

    internal void ShowContent()
    {
        remoteReady = true;
        ShowReadyContent();
    }

    private void ShowReadyContent()
    {
        if (!remoteReady || disposed || local?.IsRunning == true) return;
        notice.Visibility = Visibility.Collapsed;
        if (local != null)
        {
            if (ShowingLocal) localMiraFocus = local.FocusedMiraKey;
            local.Visibility = Visibility.Collapsed;
        }
        View.Visibility = Visibility.Visible;
        ContentShown?.Invoke();
    }

    internal void ShowFailure(string message, string action, Func<Task>? recoverLocal = null, bool renewConnection = false)
    {
        if (disposed) return;
        remoteReady = false;
        if (local != null)
        {
            local.SetConnectionStatus(message + " 이 PC의 화면을 표시합니다.", recoverLocal, checkedOnline: true,
                retryLabel: renewConnection ? action : "온라인 화면 다시 확인");
            ShowLocal();
            return;
        }
        View.Visibility = Visibility.Collapsed;
        status.Text = "⚠ " + message;
        AutomationProperties.SetName(status, message);
        retry.Content = action;
        retry.Visibility = notice.Visibility = Visibility.Visible;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (local != null)
        {
            local.ActionFinished -= ShowReadyContent;
            local.Dispose();
        }
        View.Dispose();
    }
}
