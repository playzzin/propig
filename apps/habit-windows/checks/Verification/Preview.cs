using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ProPig.Habits;

namespace Geuttun.Verify;

internal sealed partial class Preview
{
    internal ProPigWindow Window { get; }
    private static readonly WidgetEntry DeckEntry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
    private readonly GeuttunDeckStore store;
    private readonly GeuttunDeckView deck;
    private readonly WidgetLayoutStore layout;
    private readonly bool test;
    internal readonly PcWidgetWindows.OpenRequests WindowRequests = new();
    // Trial key transfers stay in this single preview process, including across the two windows.
    private IDataObject? buttonClipboard;
    private readonly TextBlock status = new()
    {
        Text = "키를 눌러 보세요. 외부 앱과 시스템 명령은 실행되지 않아요.",
        FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0)
    };
    private ProPigWindow? dock;
    private QuickLauncherView? launcher;
    private readonly Button open = new() { Content = "런처 열기", MinHeight = 34, MinWidth = 90 };

    internal Preview(string root, bool test)
    {
        this.test = test;
        layout = new(root, "rehearsal");
        Window = new(Program.Title, 1090, 610, DeckEntry.Label) { MinHeight = 290, MinWidth = 400 };
        Window.UseWidgetFrame();
        store = new(root, null, GeuttunDeckKind.XL)
        {
            PreviewExternal = key => "✓ " + Notify(key.Title),
            // Reading endpoint status is local. No muting or media controls are registered.
            LiveData = new(() => null, () => null, () => null, test ? null : new GeuttunDeckAudio().ReadAsync)
        };
        Sample.CreateIfMissing(store);
        deck = new(store, () => Window.IsVisible && !Window.IsWidgetCollapsed, id =>
        {
            if (id == WidgetEntry.QuickLauncher.Id) ShowLauncher();
        }, new GeuttunDeckLauncher(start: _ => throw new InvalidOperationException("검증용 창은 외부 앱을 실행하지 않아요.")),
            readClipboard: () => buttonClipboard, writeClipboard: data => buttonClipboard = data)
        { ClickFeedback = null };
        Window.ApplyNativePresentation = deck.ApplyPresentation;
        var panel = new DockPanel();
        var notice = BuildNotice();
        DockPanel.SetDock(notice, Dock.Bottom);
        panel.Children.Add(notice);
        panel.Children.Add(deck);
        Window.Content = panel;
        Window.AddWidgetAction("그뚠 런처 열기", ShowLauncher, "\uE8FD");
        Connect(Window, DeckEntry, ShowLauncher);
        Window.Closing += (_, args) =>
        {
            if (!args.Cancel && !deck.FlushInspectorEdit()) args.Cancel = true;
            if (!args.Cancel && !test && dock?.IsVisible == true)
            {
                args.Cancel = true;
                WindowRequests.Dismiss(DesktopSurface.GeuttunXL);
                Window.Hide();
            }
        };
        Window.Closed += (_, _) => dock?.Close();
    }

    private string Notify(string title)
    {
        string message = $"‘{title}’ 키를 확인했어요. 외부 실행은 생략했어요.";
        status.Text = message;
        return message;
    }

    private FrameworkElement BuildNotice()
    {
        var bar = new DockPanel { Margin = new Thickness(8, 2, 8, 6) };
        var badge = new Border
        {
            CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = Program.Badge, FontWeight = FontWeights.SemiBold, FontSize = 12 }
        };
        badge.SetResourceReference(Border.BackgroundProperty, "DeckLauncherSelected");
        badge.Child.SetValue(TextBlock.ForegroundProperty, Application.Current.FindResource("HabitText"));
        DockPanel.SetDock(badge, Dock.Left);
        bar.Children.Add(badge);
        open.SetResourceReference(FrameworkElement.StyleProperty, "XlChip");
        AutomationProperties.SetAutomationId(open, "PreviewOpenLauncher");
        open.Click += (_, _) => ShowLauncher();
        DockPanel.SetDock(open, Dock.Right);
        bar.Children.Add(open);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        status.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        bar.Children.Add(status);
        return bar;
    }

    internal void Open(bool launcherFirst)
    {
        if (launcherFirst) ShowLauncher();
        else BringForward();
    }

    private void BringForward() => Reveal(Window);

    private void Reveal(ProPigWindow target)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        if (!target.IsVisible) target.Show();
        if (target.WindowState == WindowState.Minimized) target.WindowState = WindowState.Normal;
        if (target.IsWidgetCollapsed) target.SetWidgetCollapsed(false);
        if (!test) target.Activate();
    }

    private void ShowLauncher()
    {
        if (dock != null) { Reveal(dock); return; }
        var window = new ProPigWindow("그뚠 런처 · " + Program.Badge, 260, 420, WidgetEntry.QuickLauncher.Label);
        LauncherState? profile = null;
        string mascot = QuickLauncherSkins.DefaultMascot;
        try
        {
            profile = store.LinkedLauncher.Read();
            mascot = profile.ProfileMascot ?? store.LinkedLauncher.ReadAppearance().Mascot;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Let the dock present the regular retry and backup controls.
        }
        window.UseLauncherDock(mascot, profile?.Layout ?? "vertical", profile?.ButtonCount ?? 4,
            profile?.Profiles.Count > 1, profile != null && QuickLauncherArrangement.HasOverflow(profile));
        window.UseWidgetFrame();
        var view = new QuickLauncherView(store.LinkedLauncher, () => window.IsVisible && !window.IsWidgetCollapsed,
            _ => throw new InvalidOperationException("검증용 창은 외부 앱을 실행하지 않아요."), _ => 0,
            readClipboard: () => buttonClipboard, writeClipboard: data => buttonClipboard = data)
            { PreviewExternal = Notify, PreviewDeck = BringForward };
        dock = window;
        launcher = view;
        window.Content = view;
        Action? configure = null;
        view.ConfigureDock(window.SetWidgetCollapsed, window.DragWidgetFromHandle, () => configure?.Invoke(),
            window.RequestClose, window.CenterLauncher, _ => { }, extent: window.SetLauncherExtent);
        window.WidgetCollapseChanged += () => view.SetDockFolded(window.IsWidgetCollapsed);
        window.ApplyNativePresentation = placement =>
        {
            view.ApplyPresentation(placement);
            window.SetLauncherScale(placement.ScalePercent);
        };
        window.ClosingAccepted += () => WindowRequests.Dismiss(DesktopSurface.QuickLauncher);
        window.Closed += (_, _) =>
        {
            dock = null;
            launcher = null;
            view.Dispose();
            open.Content = "런처 열기";
            status.Text = "런처를 닫았어요. 이 창에서 언제든 다시 열 수 있어요.";
            if (!test && !Window.IsVisible) Window.Close();
        };
        configure = Connect(window, WidgetEntry.QuickLauncher, BringForward);
        Reveal(window);
        open.Content = "런처 보기";
        status.Text = "런처도 별도 설정을 사용해요. 버튼을 끌어 순서를 바꿔 보세요.";
    }
}
