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
        var dashboard = uid != null && showDashboard && !catalog.Compact && !ActiveCleanupPending();
        workspacePanel.Visibility = dashboard ? Visibility.Visible : Visibility.Collapsed;
        catalogPanel.Visibility = dashboard ? Visibility.Collapsed : Visibility.Visible;
        if (uid == null || !dashboard)
        {
            PaintWidgetCatalog(uid);
            return;
        }

        // 메인 창 위쪽에는 자주 쓰는 동작만 둔다. 계정 삭제는 위젯 관리 아래쪽 계정 줄에 있다.
        var actions = new WrapPanel { Margin = new Thickness(12, 8, 6, 2) };
        actions.Children.Add(Button("위젯 관리", () => { ShowManager(); return Task.CompletedTask; }, primary: true));
        actions.Children.Add(CreateWidgetsMenu());
        AddAccountDeletionActions(actions, uid);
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
        if (firebase.DeletionInProgress(uid))
            toolbar.Children.Add(StatusNotice("◷", "계정 삭제 진행 중 · 동기화 일시 중지", "Pending"));
        if (busy && desktopWorkspace == null) toolbar.Children.Add(Text("Windows 앱 연결 확인 중", 12, Muted));
        workspaceToolbar.Content = toolbar;
        if (desktopWorkspace == null && !busy) OpenWorkspace(uid);
    }

    private void PaintWidgetCatalog(string? uid)
    {
        var actions = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        var footer = new StackPanel { Margin = new Thickness(16, 0, 16, 4) };
        if (uid == null)
        {
            if (!SessionRestored) footer.Children.Add(StatusNotice("◷", "계정 연결 확인 중", "Pending"));
            else
            {
                if (connection == AccountConnection.Waiting)
                    footer.Children.Add(StatusNotice("◷", "브라우저에서 앱 연결을 승인해 주세요.", "Pending"));
                else if (connection == AccountConnection.Failed)
                    footer.Children.Add(StatusNotice("⚠", "로그인 확인 필요 · 다시 시도해 주세요.", "Attention"));
                else if (!catalog.Compact)
                    footer.Children.Add(Text("게스트 · 계정 위젯은 로그인 후 사용할 수 있습니다.", 12, Muted));
                if ((PcWidgetWindows.SettingsEntry(pendingPanel ?? "") ?? WidgetEntry.ById(pendingPanel)) is { } requested)
                    footer.Children.Add(Text($"연결 후 열기 · {requested.Label}{(pendingPanel?.StartsWith("settings/") == true ? " 설정" : "")}", 12, Muted));
                var login = Button(connection == AccountConnection.Failed ? "로그인 다시 시도" : "ProPig Google 로그인",
                    ConnectAccount);
                login.IsEnabled = !busy;
                actions.Children.Add(login);
            }
        }
        else
        {
            if (connection == AccountConnection.Connected) footer.Children.Add(StatusNotice("✓", "계정 연결 완료", "Applied"));
            if (firebase.DeletionInProgress(uid))
                footer.Children.Add(StatusNotice("◷", "계정 삭제 진행 중 · 동기화 일시 중지", "Pending"));
            if (!catalog.Compact && !ActiveCleanupPending()) actions.Children.Add(Button("대시보드", () => { ShowDashboard(); return Task.CompletedTask; }));
            actions.Children.Add(Button("계정 삭제", OpenAccountDeletion));
            AddAccountDeletionActions(actions, uid);
            actions.Children.Add(Button("로그아웃", SignOut));
            if (ActiveCleanupPending()) actions.Children.Add(ContinueAsGuest(uid));
        }
        if (cleanupNotice != null) footer.Children.Add(Text(cleanupNotice, 12, Muted));
        if (activeCleanupNeedsAction()) actions.Children.Add(RetryLocalDeletion());
        foreach (var (owner, state) in firebase.Deletion.Read())
            if (state.Kept == true && state.Cleanup.Count == 0) actions.Children.Add(ClearKeptAccount(owner));
        bool activeCleanupNeedsAction() => ActiveCleanupPending() ||
            firebase.Deletion.Read().Values.Any(state => state.Cleanup.Count != 0 || state.DeletedAt != null && state.Kept == null);
        footer.Children.Add(actions);
        footer.Children.Add(StartScreenSelector());
        if (shortcutNotice != null) footer.Children.Add(ShortcutNotice());
        manager.SetApplicationMenu(CreateWidgetActions(catalog.Compact ? "앱 설정" : "위젯 및 앱 동작"));
        manager.SetStarterLayout(MakeStarterLayout());
        catalogToolbar.Content = footer;
        manager.Refresh();
    }

    private void AddAccountDeletionActions(Panel actions, string uid)
    {
        var state = firebase.Deletion.Read(uid);
        if (state.RegistrationPaused) actions.Children.Add(ResumeRegistration(uid));
        if (state.RetainedReset != null) actions.Children.Add(ViewRetainedCopies(uid));
    }

    private static FrameworkElement StatusNotice(string icon, string message, string state)
    {
        var notice = Text(icon + " " + message, 12);
        notice.Margin = new Thickness(0);
        notice.SetResourceReference(TextBlock.ForegroundProperty, "WidgetManager" + state + "Text");
        AutomationProperties.SetName(notice, message);
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        var chip = new Border { Child = notice, Padding = new Thickness(5, 2, 5, 2), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 4) };
        chip.SetResourceReference(Border.BackgroundProperty, "WidgetManager" + state + "Fill");
        chip.SetResourceReference(Border.BorderBrushProperty, "WidgetManagerStatusOutline");
        return chip;
    }

    private void UpdateMenuWidgetButtons()
    {
        // 지금 보는 화면을 바탕화면 위젯으로 띄울 수 있을 때만 두 버튼을 보여 준다(대시보드·상점에서는 숨김).
        var entry = desktopWorkspace?.CurrentMenu is { OpensInMainWindow: false } current ? current : null;
        var shown = entry == null ? Visibility.Collapsed : Visibility.Visible;
        if (openMenuWidget != null) openMenuWidget.Visibility = shown;
        if (configureMenuWidget != null) configureMenuWidget.Visibility = shown;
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
        await PollAccountDeletion();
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
        showDashboard = false;
        if (firebase.Uid is { } signedOut) ForgetDeckEdits(signedOut);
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
            await PollAccountDeletion();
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
