using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal static class ProfileRecoveryDialog
{
    internal static async Task Run(FrameworkElement owner, string title, Func<bool> current, Func<ProfileRecovery> scan,
        Action<ProfileRecovery, CancellationToken> recover, Action reload, Action<string, bool> report)
    {
        if (Window.GetWindow(owner) is not { } window || !current()) return;
        using var cancellation = new CancellationTokenSource();
        void Cancel(object sender, RoutedEventArgs args) => cancellation.Cancel();
        bool Ready() => !cancellation.IsCancellationRequested && owner.IsVisible && current();
        owner.Unloaded += Cancel;
        try
        {
            report("자동 백업을 확인하고 있어요.", false);
            var ticket = await Task.Run(scan, cancellation.Token);
            if (!Ready()) return;
            var when = ticket.Time.ToLocalTime().ToString("yyyy년 M월 d일 HH:mm:ss");
            if (MessageBox.Show(window,
                $"{when} 백업으로 이 PC의 {title} 프로필 전체를 복구할까요?\n\n" +
                "현재 파일은 자동 백업 폴더에 별도로 보관합니다. 백업 이후의 변경은 새 배치에 포함되지 않아요.",
                title + " · 자동 백업 복구", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                if (Ready()) report("복구를 취소했어요. 저장 파일은 그대로예요.", true);
                return;
            }
            if (!Ready()) return;
            await Task.Run(() => recover(ticket, cancellation.Token), cancellation.Token);
            if (!Ready()) return;
            reload();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (GeuttunDeckView.ExpectedError(error) || error is System.Security.SecurityException)
        {
            if (Ready()) report(error is FileNotFoundException or DirectoryNotFoundException
                ? "저장 파일을 찾을 수 없어요. 다시 읽어 주세요."
                : GeuttunDeckView.ErrorText(error), true);
        }
        finally { owner.Unloaded -= Cancel; }
    }
}

internal sealed partial class GeuttunDeckView
{
    private bool recovering;
    private async void RecoverLayout(object sender, RoutedEventArgs args)
    {
        if (recovering || state != null || !current()) return;
        recovering = true;
        Recover.IsEnabled = ReadAgain.IsEnabled = Retry.IsEnabled = false;
        try
        {
            await ProfileRecoveryDialog.Run(this, "그뚠뎃", () => current() && state == null,
                store.FindRecovery, store.Recover, () =>
                {
                    LoadState();
                    if (state != null) Say("✓ 백업에서 복구했어요. 이전 파일은 자동 백업 폴더에 보관했어요.");
                }, (message, warning) => Say(message, warning, retry: true));
        }
        finally
        {
            recovering = false;
            Recover.IsEnabled = ReadAgain.IsEnabled = Retry.IsEnabled = true;
        }
    }
}

internal sealed partial class QuickLauncherView
{
    private bool recovering;
    private async void RecoverGroups()
    {
        if (recovering || state != null || !Live || busy) return;
        var ticket = lifetime;
        recovering = true;
        try
        {
            await ProfileRecoveryDialog.Run(this, "그뚠 런처", () => Live && lifetime == ticket && state == null,
                store.FindRecovery, store.Recover, () =>
                {
                    Reload();
                    if (state != null) Say("자동 백업에서 런처 프로필을 복구했어요.");
                }, (message, warning) => Say(message, warning));
        }
        finally { recovering = false; }
    }

    private void DrawRecoveryPanel(Canvas canvas, Size size)
    {
        AutomationProperties.SetHelpText(canvas, "프로필을 다시 읽거나 최근 자동 백업을 확인하세요.");
        const double height = 44, gap = 6;
        var text = new StackPanel { Width = size.Width };
        text.Children.Add(new TextBlock
        {
            Text = "프로필을 열 수 없어요", Foreground = DockInk, FontSize = 14, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 5, 0, 3)
        });
        text.Children.Add(new TextBlock
        {
            Text = "기존 파일은 유지했어요", Foreground = Colors.Dim, FontSize = 12, TextAlignment = TextAlignment.Center
        });
        canvas.Children.Add(text);
        for (int i = 0; i < 2; i++)
        {
            bool retry = i == 0;
            string title = retry ? "다시 읽기" : "백업 확인";
            var button = DockButton(retry ? "LauncherRetrySlot" : "LauncherRecoverySlot", title, size.Width, height);
            var content = new Grid { Width = size.Width, Height = height, IsHitTestVisible = false };
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var icon = GlyphLabel(retry ? "\uE72C" : "\uE81C", 16);
            icon.Foreground = DockInk;
            line.Children.Add(icon);
            line.Children.Add(new TextBlock
            {
                Text = title, Foreground = DockInk, FontWeight = FontWeights.SemiBold, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0)
            });
            content.Children.Add(new Border
            {
                Background = DockTile, BorderBrush = retry ? Accent : DockLine,
                CornerRadius = new(10), BorderThickness = new(1), Child = line
            });
            AddFaceFocus(button, content, new(new(0, 0, size.Width, height), new(0, 1), false, false));
            button.Content = content;
            AutomationProperties.SetHelpText(button, retry ? "현재 파일 다시 읽기" : "복구 가능한 최근 자동 백업 확인");
            button.Click += (_, _) =>
            {
                if (!Live || busy || recovering || state != null || DockInputBlocked || !canvas.Children.Contains(button)) return;
                if (retry) Reload();
                else RecoverGroups();
            };
            Canvas.SetTop(button, size.Height - height - (retry ? height + gap : 0));
            slotFocus[i] = button;
            canvas.Children.Add(button);
        }
    }
}
