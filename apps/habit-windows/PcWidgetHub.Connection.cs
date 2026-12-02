using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class PcWidgetHub
{
    // These fixed destinations reveal an app panel. No executable argument, path or device binding comes from the URL.
    internal static bool CanTrustView(string action) => action is "ai-panel" or "dock-controls";
    internal bool MatchesSharedDevice(string uid, string id) => activeAccount() == uid &&
        devices().GetValueOrDefault(uid) is { Share: true, Removing: false } link && link.Id.ToString("N") == id;
    internal bool IsTrustedView(string uid, string? device, string action) => device != null && CanTrustView(action) &&
        MatchesSharedDevice(uid, device) && devices()[uid].TrustedViews?.Contains(action) == true;

    private event Action<string>? ConnectionChanged;
    internal void NotifyConnectionChanged(string uid) => ConnectionChanged?.Invoke(uid);

    private void SavePersonalization(string account, Action<PcDeviceLink> change)
    {
        if (!updateDevice(account, change).Share) return;
        upload = null;
        _ = RefreshAccount(account, force: true);
    }

    internal FrameworkElement ConnectionSettings(string uid, Func<bool> current)
    {
        var panel = new StackPanel { Margin = new Thickness(4) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var sharing = Option("내 계정의 웹에서 이 PC 보기");
        var system = Option("시스템 정보 공유");
        var usage = Option("AI 사용량 공유");
        var deck = Option("MiraBox 상태 공유");
        var alias = new TextBox { MaxLength = 32, Margin = new Thickness(0, 2, 0, 3), Padding = new Thickness(5, 2, 5, 2) };
        System.Windows.Automation.AutomationProperties.SetName(alias, "웹에 표시할 PC 별칭");
        panel.Children.Add(new TextBlock { Text = "웹에 표시할 PC 별칭" });
        panel.Children.Add(WidgetPresentation.WithInputFocusOutline(alias));
        var saveAlias = Button("별칭 저장");
        var aliasDirty = false;
        var refreshing = false;
        alias.TextChanged += (_, _) => { if (!refreshing) aliasDirty = true; };
        panel.Children.Add(new TextBlock { Text = "이 PC를 선택한 웹 화면에서 확인 없이 열기", TextWrapping = TextWrapping.Wrap });
        var trusted = new Dictionary<string, CheckBox>();
        foreach (var action in new[] { "ai-panel", "dock-controls" })
        {
            var option = trusted[action] = Option(PcWidgetActions.Names[action]);
        }
        var connectionStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(connectionStatus);
        var retry = Button("웹 측정값 삭제 다시 시도");
        saveAlias.Click += (_, _) => Apply(() =>
        {
            var name = alias.Text.Trim();
            if (!ValidAlias(name)) return "PC 별칭은 표시 가능한 글자 32자까지 입력해 주세요.";
            SavePersonalization(uid, link => link.Alias = name.Length == 0 ? null : name);
            aliasDirty = false;
            return "PC 별칭을 저장했습니다.";
        });
        sharing.Click += (_, _) => Apply(() => ChangeSharing(uid, sharing.IsChecked == true ? "share-on" : "share-off"));
        system.Click += (_, _) => SetItem(items => items with { System = system.IsChecked == true });
        usage.Click += (_, _) => SetItem(items => items with { Usage = usage.IsChecked == true });
        deck.Click += (_, _) => SetItem(items => items with { Mirabox = deck.IsChecked == true });
        foreach (var (action, option) in trusted)
        {
            option.Click += (_, _) => Apply(() =>
            {
                updateDevice(uid, value =>
                {
                    value.TrustedViews ??= new();
                    if (option.IsChecked == true) value.TrustedViews.Add(action); else value.TrustedViews.Remove(action);
                });
                return "원격 확인 설정을 저장했습니다.";
            });
        }
        retry.Click += (_, _) => Apply(() => ChangeSharing(uid, "share-delete-retry"));
        panel.Children.Add(status);
        panel.Loaded += (_, _) => { ConnectionChanged += Update; Update(uid); };
        panel.Unloaded += (_, _) => ConnectionChanged -= Update;
        panel.IsVisibleChanged += (_, _) => { if (panel.IsVisible) Update(uid); };
        Update(uid);
        return panel;

        void SetItem(Func<PcShareItems, PcShareItems> change) => Apply(() =>
        {
            SavePersonalization(uid, link => link.ShareItems = change(link.ShareItems ?? PcShareItems.All));
            return "공유 항목을 저장했습니다.";
        });
        void Update(string changed)
        {
            if (changed != uid || activeAccount() != uid || !current()) return;
            var link = devices().GetValueOrDefault(uid);
            var items = link?.ShareItems ?? PcShareItems.All;
            refreshing = true;
            if (!aliasDirty) alias.Text = link?.Alias ?? "";
            refreshing = false;
            sharing.IsChecked = link?.Share == true;
            sharing.IsEnabled = link?.Removing != true;
            (system.IsChecked, usage.IsChecked, deck.IsChecked) = (items.System, items.Usage, items.Mirabox);
            foreach (var (action, option) in trusted)
            {
                option.IsChecked = link?.TrustedViews?.Contains(action) == true;
                option.IsEnabled = link?.Share == true && !link.Removing;
            }
            var removal = DeletionStatus(uid, link);
            retry.Visibility = removal is "failed" or "pending" ? Visibility.Visible : Visibility.Collapsed;
            connectionStatus.Text = removal switch
            {
                "complete" => "웹에 공유한 측정값을 삭제했습니다.",
                "failed" => "웹 측정값 삭제를 완료하지 못했습니다.",
                "pending" or "deleting" => "웹 측정값을 삭제하는 중입니다.",
                _ => link?.Share == true && upload is { } update && update.Account == uid && update.Device == link.Id
                    ? update.Status : link?.Share == true ? "이 PC를 웹에 공유합니다." : "이 PC에서만 표시합니다."
            };
        }
        Button Button(string title)
        {
            var button = new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Left,
                Style = (Style)Application.Current.FindResource("HabitButton") };
            panel.Children.Add(button);
            return button;
        }
        CheckBox Option(string title)
        {
            var box = new CheckBox { Content = title, Style = (Style)Application.Current.FindResource("HabitOption") };
            panel.Children.Add(box);
            return box;
        }
        void Apply(Func<string> save)
        {
            if (!current()) { Update(uid); return; }
            try { status.Text = save(); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { status.Text = "설정을 저장하지 못했습니다."; }
            Update(uid);
        }
    }
}
