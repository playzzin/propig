using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal enum GroupApproval { Cancel, Once, Remember }

internal sealed partial class QuickLauncherStore
{
    private static readonly ConcurrentDictionary<(string Path, string Fingerprint), byte> Approved = new();
    internal static void ForgetApprovals(string path)
    {
        foreach (var key in Approved.Keys.Where(k => StringComparer.OrdinalIgnoreCase.Equals(k.Path, path)))
            Approved.TryRemove(key, out _);
    }

    internal bool ConfirmRun(string profileId, LauncherGroup group, Func<bool> current,
        Func<LauncherGroup, GroupApproval> ask)
    {
        if (!current()) return false;
        // Only a stable digest of this account's exact execution targets is remembered.
        var signature = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            profileId, group.Id, Items = group.Items.Select(item => new { item.Action, item.Target })
        })));
        if (group.Workspace != null) signature = LauncherWorkspace.Digest(signature+LauncherWorkspace.Signature(group));
        if (Approved.ContainsKey((FilePath, signature))) return true;
        var file = new WidgetSettingsFile<AppearanceFile>(AppearancePath, profileByteLimit: 8192);
        void Check(AppearanceFile settings)
        {
            if (settings.Version != 1 || settings.ConfirmedGroups is { Count: > 48 } ||
                (settings.Value != null && !ValidAppearance(CompatibleAppearance(settings.Value))))
                throw new InvalidDataException("실행 그룹 확인 설정을 읽지 못했어요.");
        }
        if (new FileInfo(AppearancePath) is { Exists: true, Length: > 8192 }) throw new InvalidDataException();
        if (file.ReadOrUpdate(() => new(), inspect: Check).ConfirmedGroups?.Contains(signature) == true) return true;
        LauncherActivity.Report(FilePath,LauncherSignal.Review,group.Id,()=>Application.Current?.Windows.OfType<Window>()
            .FirstOrDefault(w=>w.Title=="실행 그룹 확인")?.Activate());
        var choice = ask(group);
        LauncherActivity.Report(FilePath,LauncherSignal.Busy,group.Id);
        if (choice == GroupApproval.Cancel || !current()) return false;
        if (choice == GroupApproval.Remember)
            file.ReadOrUpdate(() => new(), s =>
            {
                s.ConfirmedGroups = (s.ConfirmedGroups ?? []).Append(signature).Distinct().TakeLast(48).ToList();
                if (JsonSerializer.SerializeToUtf8Bytes(s).Length > 8192) throw new InvalidDataException();
            }, inspect: Check);
        Approved[(FilePath, signature)] = 0;
        return true;
    }

    internal static GroupApproval AskGroup(LauncherGroup group)
    {
        if (Application.Current is not { } app || !app.Dispatcher.CheckAccess()) return GroupApproval.Cancel;
        var owner = app.Windows.OfType<ProPigWindow>().FirstOrDefault(w => w.IsVisible && w.IsActive) ??
            app.Windows.OfType<ProPigWindow>().FirstOrDefault(w => w.IsVisible);
        if (owner == null) return GroupApproval.Cancel;
        var dialog = new ProPigWindow("실행 그룹 확인", 370, 360) { Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var panel = new DockPanel { Margin = new Thickness(16) };
        var prompt = new TextBlock { Text = group.Workspace != null ? $"{group.Name} · 작업 환경 복원" : $"{group.Name} · {group.Items.Count}개를 한꺼번에 엽니다",
            FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new(0,0,0,8) };
        var remember = new CheckBox { Content = "다시 묻지 않기 · 이 실행 그룹의 구성이 같을 때", Margin = new(0,10,0,8) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "취소", IsCancel = true, MinWidth = 64, Margin = new(0,0,6,0) };
        var run = new Button { Content = "모두 열기", MinWidth = 82 };
        run.SetResourceReference(FrameworkElement.StyleProperty, "HabitPrimaryButton");
        cancel.SetResourceReference(FrameworkElement.StyleProperty, "HabitButton");
        run.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(cancel);
        actions.Children.Add(run);
        DockPanel.SetDock(prompt, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        DockPanel.SetDock(remember, Dock.Bottom);
        panel.Children.Add(prompt);
        panel.Children.Add(actions);
        panel.Children.Add(remember);
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = string.Join("\n", group.Items.Select(i => "• " + i.Title + (group.Workspace == null ? "" : "\n  " + i.Target))) } });
        dialog.Content = panel;
        return dialog.ShowDialog() != true ? GroupApproval.Cancel :
            remember.IsChecked == true ? GroupApproval.Remember : GroupApproval.Once;
    }
}
