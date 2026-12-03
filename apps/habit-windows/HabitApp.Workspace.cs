using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private void PaintMain()
    {
        var uid = firebase.Uid;
        if (desktopWorkspace != null && desktopWorkspace.AccountUid != uid) CloseWorkspace();
        var habitSettings = uid != null && configureWidget;
        var dashboard = uid != null && showDashboard && !habitSettings;
        mainList.Visibility = habitSettings ? Visibility.Visible : Visibility.Collapsed;
        workspacePanel.Visibility = dashboard ? Visibility.Visible : Visibility.Collapsed;
        catalogPanel.Visibility = dashboard || habitSettings ? Visibility.Collapsed : Visibility.Visible;
        if (habitSettings)
        {
            PaintWindow(compact: false);
            return;
        }
        if (!dashboard || uid == null)
        {
            PaintWidgetCatalog(uid);
            return;
        }

        var actions = new WrapPanel { Margin = new Thickness(12, 8, 6, 2) };
        actions.Children.Add(Button("PC 위젯", () => { ShowManager(); return Task.CompletedTask; }, primary: true));
        actions.Children.Add(CreateWidgetsMenu());
        openMenuWidget = Button("바탕화면 위젯으로 열기", () =>
        {
            if (desktopWorkspace?.CurrentMenu is { } entry) OpenMenuWidget(entry);
            return Task.CompletedTask;
        });
        configureMenuWidget = Button("위젯 설정", () =>
        {
            if (desktopWorkspace?.CurrentMenu is { } entry) ShowWidgetSettings(entry.Canonical, main);
            return Task.CompletedTask;
        });
        UpdateMenuWidgetButtons();
        actions.Children.Add(openMenuWidget);
        actions.Children.Add(configureMenuWidget);
        var signOut = Button("로그아웃", SignOut);
        signOut.Margin = new Thickness(0, 8, 12, 6);
        signOut.VerticalAlignment = VerticalAlignment.Top;
        var toolbarRow = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            Children = { actions, signOut }
        };
        Grid.SetColumn(signOut, 1);
        var toolbar = new StackPanel { Children = { toolbarRow } };
        if (shortcutNotice != null) toolbar.Children.Add(ShortcutNotice());
        if (busy && desktopWorkspace == null) toolbar.Children.Add(Text("Windows 앱 연결 확인 중", 12, Muted));
        workspaceToolbar.Content = toolbar;
        if (desktopWorkspace == null && !busy) OpenWorkspace(uid);
    }

    private void PaintWidgetCatalog(string? uid)
    {
        var title = Text("바탕화면 위젯", 24);
        title.FontWeight = FontWeights.SemiBold;
        var actions = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        actions.Children.Add(CreateWidgetsMenu());
        var header = new StackPanel { Margin = new Thickness(16, 12, 16, 0), Children = { title } };
        if (uid == null)
        {
            if (!SessionRestored) header.Children.Add(Text("계정 연결을 확인하는 중입니다.", 13, Muted));
            else
            {
                if (connection == AccountConnection.Waiting)
                    header.Children.Add(ConnectionNotice("브라우저 승인 대기 · 브라우저에서 앱 연결을 승인해 주세요."));
                else if (connection == AccountConnection.Failed)
                    header.Children.Add(ConnectionNotice("로그인 연결에 실패했습니다. 앱에서 다시 시도해 주세요."));
                else
                    header.Children.Add(Text("계정 위젯을 사용하려면 로그인하세요.", 13, Muted));
                if ((PcWidgetWindows.SettingsEntry(pendingPanel ?? "") ?? WidgetEntry.ById(pendingPanel)) is { } requested)
                    header.Children.Add(Text($"연결 후 열기 · {requested.Label}{(pendingPanel?.StartsWith("settings/") == true ? " 설정" : "")}", 12, Muted));
                var login = Button(connection == AccountConnection.Failed ? "로그인 다시 시도" : "ProPig Google 로그인",
                    ConnectAccount, primary: true);
                login.IsEnabled = !busy;
                actions.Children.Add(login);
            }
        }
        else
        {
            if (connection == AccountConnection.Connected) header.Children.Add(ConnectionNotice("연결 완료"));
            actions.Children.Add(Button("대시보드", () => { ShowDashboard(); return Task.CompletedTask; }));
            actions.Children.Add(Button("로그아웃", SignOut));
        }
        header.Children.Add(actions);
        if (SessionRestored) actions.Children.Add(LayoutButton("저장한 배치…", ShowSavedLayouts));
        if (MakeStarterLayout() is { } starter) header.Children.Add(starter);
        if (shortcutNotice != null) header.Children.Add(ShortcutNotice());
        catalogToolbar.Content = header;
        manager.Refresh();
    }

    private TextBlock ConnectionNotice(string message)
    {
        var symbol = connection == AccountConnection.Connected ? "✓ " : connection == AccountConnection.Failed ? "⚠ " : "";
        var notice = Text(symbol + message, 13, connection == AccountConnection.Connected ? Mint : Muted);
        AutomationProperties.SetName(notice, message);
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        return notice;
    }

    private void UpdateMenuWidgetButtons()
    {
        var entry = desktopWorkspace?.CurrentMenu;
        if (openMenuWidget != null)
        {
            openMenuWidget.IsEnabled = entry != null;
            openMenuWidget.ToolTip = entry == null ? null : entry.Label + " 위젯 열기";
        }
        if (configureMenuWidget != null)
        {
            configureMenuWidget.IsEnabled = entry != null;
            configureMenuWidget.ToolTip = entry == null ? null : entry.Label + " 위젯 설정";
            AutomationProperties.SetName(configureMenuWidget, entry == null ? "위젯 설정" : entry.Label + " 위젯 설정");
        }
    }

    private void OpenWorkspace(string uid)
    {
        if (firebase.Uid != uid || lifetime.IsCancellationRequested) return;
        CloseWorkspace();
        desktopWorkspace = new DesktopWorkspace(
            firebase, uid, DesktopSurface.Workspace, () => OpenWorkspace(uid), ReconnectWorkspace,
            recordsChanged: NotifyHabitWrite, openWidget: OpenMenuWidget, openPcPanel: ActivatePanel,
            currentMenuChanged: UpdateMenuWidgetButtons);
        workspaceBody.Content = desktopWorkspace;
    }

    private Task ReconnectWorkspace() => Run(async () =>
    {
        if (!SaveMemoViews()) return;
        ShowMain();
        CloseWorkspace();
        SuspendAccountWidgets();
        PaintMain();
        try { await firebase.ConnectAsync(lifetime.Token); }
        finally { RestoreWidgets(); }
        await Read();
    }, "Windows 앱 연결에 실패했습니다. 다시 시도해 주세요.");

    private void CloseWorkspace()
    {
        var previous = desktopWorkspace;
        desktopWorkspace = null;
        UpdateMenuWidgetButtons();
        workspaceBody.Content = null;
        previous?.Dispose();
    }

    private Task SignOut() => Run(() =>
    {
        if (!SaveMemoViews()) return Task.CompletedTask;
        CloseWorkspace();
        SuspendAccountWidgets();
        configureWidget = false;
        showDashboard = false;
        firebase.SignOut();
        connection = AccountConnection.Idle;
        RestoreWidgets();
        return Read();
    }, "로그아웃을 완료하지 못했습니다.");

    private Task ConnectAccount()
    {
        if (busy || !SaveMemoViews()) return Task.CompletedTask;
        connection = AccountConnection.Waiting;
        return Run(async () =>
        {
            SetMemoTransition(true);
            try { await firebase.ConnectAsync(lifetime.Token); }
            catch
            {
                connection = AccountConnection.Failed;
                throw;
            }
            finally { SetMemoTransition(false); }
            connection = AccountConnection.Connected;
            var guestWindows = AvailableWidgets().Where(entry => entry.CanOpen(null) && IsWidgetOpen(entry)).ToArray();
            SuspendAccountWidgets();
            RestoreWidgets();
            foreach (var entry in guestWindows) OpenManagedWidget(entry);
            await Read();
        }, "계정 데이터를 불러오지 못했습니다.");
    }

    private TextBlock ShortcutNotice()
    {
        var notice = Text(shortcutNotice ?? string.Empty, 12, Muted);
        notice.Margin = new Thickness(12, 0, 12, 6);
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        return notice;
    }
}
