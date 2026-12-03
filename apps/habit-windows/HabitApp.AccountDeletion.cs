using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private bool readingDeletion, handlingDeletion, accountWasDisabled;
    private string? deletionPageOwner;
    private DateTimeOffset deletionPageUntil;
    private string? accountViewsOwner, cleanupNotice;
    private DateTimeOffset? accountViewsReset;
    private readonly HashSet<(string Uid, DateTimeOffset? ResetAt)> deferredCleanupPrompts = [];
    private readonly bool observeDeletion;

    private Task OpenAccountDeletion()
    {
        if (firebase.Uid is not { } uid) return Task.CompletedTask;
        Process.Start(new ProcessStartInfo(FirebaseHabits.WebOrigin + "/propig/account-deletion") { UseShellExecute = true });
        deletionPageOwner = uid;
        deletionPageUntil = DateTimeOffset.UtcNow.AddMinutes(15);
        return Task.CompletedTask;
    }

    private async Task PollAccountDeletion()
    {
        if (!observeDeletion || readingDeletion || firebase.Uid is not { } uid || exiting) return;
        readingDeletion = true;
        try { await firebase.CheckDeletionAsync(uid, lifetime.Token,
            deletionPageOwner == uid && deletionPageUntil > DateTimeOffset.UtcNow); }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or UnauthorizedAccessException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException) { }
        finally
        {
            readingDeletion = false;
            if (!exiting) ProcessLocalDeletion();
        }
    }

    private void ScheduleAccountDeletion() => main.Dispatcher.BeginInvoke(new Action(() =>
    {
        if (!SessionRestored || exiting) return;
        ProcessLocalDeletion();
        if (main.IsVisible) PaintMain();
    }));

    private void ProcessLocalDeletion()
    {
        if (handlingDeletion || exiting) return;
        handlingDeletion = true;
        try
        {
            var store = firebase.Deletion;
            var cleanup = new WindowsAccountCleanup(firebase.DataDirectory);
            var states = store.Read();
            var active = firebase.Uid;
            var changedOwner = SessionRestored && active != accountViewsOwner;
            var currentState = active == null ? null : states.GetValueOrDefault(active);
            var activeCleanup = currentState != null && (currentState.ResetPending || currentState.Cleanup.Count != 0);
            var changedReset = active != null && active == accountViewsOwner && accountViewsReset != currentState?.Applied;
            if (changedOwner || activeCleanup || changedReset)
            {
                if (!changedOwner) SaveMemoViews(reveal: false);
                CloseWorkspace();
                SuspendAccountWidgets();
                lastWindowsControlReport = null;
            }

            foreach (var uid in states.Keys)
            {
                store.InAccount(uid, () =>
                {
                    var state = store.Read(uid);
                    if (state.DeletedAt != null && state.Kept == null && !state.Cleanup.Any(job => job.WholeAccount))
                        ConfirmLocalDeletion(uid, null, cleanup.HasCopies(uid));
                    if (state.DeletedAt == null && state.ResetAt is { } reset && state.ResetPending &&
                        (uid == firebase.Uid || state.Cleanup.Count != 0) && !state.Cleanup.Any(job => job.ResetAt == reset))
                        ConfirmLocalDeletion(uid, reset, cleanup.HasCopies(uid));
                    foreach (var job in store.Read(uid).Cleanup.ToArray())
                    {
                        var (failed, legacyRetained) = cleanup.Run(job, states.Keys.Any(owner => owner != uid));
                        if (failed.Length == 0) store.Complete(job);
                        else cleanupNotice = "이 PC에서 정리하지 못했습니다. " + string.Join(", ", failed) + " · 다시 시도합니다.";
                        if (legacyRetained) cleanupNotice = "이전 버전 저장소에 다른 기록이 있어 남겼습니다.";
                    }
                });
            }

            if (active == firebase.Uid && (changedOwner || activeCleanup || changedReset) && SessionRestored)
            {
                if (changedOwner)
                {
                    showDashboard = false;
                    connection = AccountConnection.Idle;
                    status = accountWasDisabled ? "계정을 사용할 수 없습니다." : "로그인 상태를 확인해 주세요.";
                }
                choices = layoutStore.Preferences();
                savedLayout = layoutStore.ReadOrUpdate();
                if (!ActiveCleanupPending()) RestoreWidgets();
                Paint();
            }
            if (accountWasDisabled)
            {
                cleanupNotice = "계정을 사용할 수 없습니다.";
                accountWasDisabled = false;
                if (SessionRestored) PaintMain();
            }
            if (active != firebase.Uid) ScheduleAccountDeletion();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            cleanupNotice = "이 PC의 계정 정리를 완료하지 못했습니다. 다시 시도합니다.";
        }
        finally { handlingDeletion = false; }
    }

    private bool ActiveCleanupPending() => firebase.Uid is { } uid && firebase.Deletion.Read(uid) is { } state &&
        (state.ResetPending || state.Cleanup.Count != 0);

    private void ConfirmLocalDeletion(string uid, DateTimeOffset? resetAt, bool hasCopies)
    {
        if (resetAt != null && !hasCopies)
        {
            firebase.Deletion.RecordEmptyReset(uid, resetAt.Value);
            return;
        }
        if (deferredCleanupPrompts.Contains((uid, resetAt))) return;
        ShowMain();
        var account = uid.Length > 8 ? uid[..8] + "…" : uid;
        var message = resetAt is { } reset
            ? $"계정 {account}의 그뚠 데이터가 {reset.ToLocalTime():g}에 지워졌습니다. 이 PC의 사본도 지울까요? 남겨 두어도 이전 편집은 서버에 다시 올라가지 않습니다."
            : $"계정 {account}이 삭제되었습니다. 이 PC에 남은 이 계정의 메모, 할 일, 습관, 위젯 배치와 캐시를 지울까요?";
        var dialog = new Window
        {
            Owner = main, Title = "그뚠뎃 · 이 PC의 계정 데이터", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Width = 460, ShowInTaskbar = false
        };
        var chose = false;
        Task Choose(bool keep)
        {
            try
            {
                firebase.Deletion.Decide(uid, resetAt, keep);
                chose = true;
                dialog.Close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                MessageBox.Show(dialog, "선택을 기록하지 못했습니다. 다시 시도해 주세요.", dialog.Title, MessageBoxButton.OK);
            }
            return Task.CompletedTask;
        }
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Button("이 PC에서 지우기", () => Choose(false)));
        buttons.Children.Add(Button("남겨 두기", () => Choose(true)));
        var keep = (Button)buttons.Children[1];
        keep.IsDefault = true;
        dialog.Content = new StackPanel { Margin = new Thickness(16), Children = { text, buttons } };
        dialog.ShowDialog();
        if (!chose) deferredCleanupPrompts.Add((uid, resetAt));
    }

    private Button RetryLocalDeletion() => Button("이 PC 정리 다시 시도", () =>
    {
        deferredCleanupPrompts.Clear();
        cleanupNotice = null;
        ProcessLocalDeletion();
        PaintMain();
        return Task.CompletedTask;
    });

    private Button ViewRetainedCopies(string uid) => Button("보관한 이 PC 사본", () =>
    {
        if (firebase.Uid != uid || ActiveCleanupPending()) return Task.CompletedTask;
        var sections = new StackPanel { Margin = new Thickness(16) };
        void Add(string message, int size = 13) => sections.Children.Add(new TextBlock
        {
            Text = message, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
        });
        try
        {
            var todos = new TodoStore(firebase.DataDirectory, uid);
            foreach (var prior in todos.Exists ? todos.Read().RetainedCopies : [])
            {
                Add($"할 일 · {prior.ResetAt.ToLocalTime():g}", 16);
                foreach (var task in prior.Tasks) Add(task.Title);
            }
            var habits = new HabitLedger(firebase.DataDirectory, uid).Read();
            foreach (var prior in habits.RetainedCopies)
            {
                Add($"습관 · {prior.ResetAt.ToLocalTime():g}", 16);
                foreach (var (day, rows) in prior.Days.OrderByDescending(pair => pair.Key))
                    foreach (var row in rows) Add($"{day:d}  {(row.Checked ? "✓" : "○")}  {row.Name}");
            }
            Add("보관한 메모는 메모 위젯에서 읽을 수 있습니다.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Add("이 PC의 사본을 읽지 못했습니다.");
        }
        new Window
        {
            Owner = main, Title = "그뚠뎃 · 보관한 이 PC 사본", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 480, Height = 420, ShowInTaskbar = false,
            Content = new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        }.ShowDialog();
        return Task.CompletedTask;
    });

    private Button ResumeRegistration(string uid) => Button("이 PC 다시 등록", () =>
    {
        if (firebase.Uid != uid || ActiveCleanupPending()) return Task.CompletedTask;
        return Run(() =>
        {
            var state = firebase.Deletion;
            state.InAccount(uid, () =>
            {
                if (firebase.Uid != uid || state.Read(uid) is not { RegistrationPaused: true, RetainedReset: { } reset } ||
                    !SaveMemoViews()) return;
                CloseWorkspace();
                SuspendAccountWidgets();
                new WindowsAccountCleanup(firebase.DataDirectory).RetireRegistration(uid, reset);
                choices = layoutStore.Preferences();
                savedLayout = layoutStore.ReadOrUpdate();
                lastWindowsControlReport = null;
                state.ResumeRegistration(uid);
                RestoreWidgets();
                NotifyDeviceLayoutChanged();
            });
            return Task.CompletedTask;
        }, "이 PC를 다시 등록하지 못했습니다.");
    });
}
