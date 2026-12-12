using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherStore
{
    internal string WithBackupNotice(string message) => snapshots.TakeWarning()
        ? message + " 자동 백업에 실패했어요. 저장 공간과 권한을 확인하세요." : message;

    internal BackupPoint[] BackupHistory() => snapshots.History();
    internal DateTimeOffset[] BackupDates() => snapshots.Dates();
    internal void OpenBackupFolder() => snapshots.OpenFolder();

    private ProfilesFile ReadBackup(DateTimeOffset stamp, DateOnly? day)
    {
        using var input = snapshots.Open(stamp, day);
        if (input.Length is < 1 or > MaxFileBytes) throw BadProfiles();
        var data = JsonSerializer.Deserialize<ProfilesFile>(input) ?? throw BadProfiles();
        Prepare(data);
        return data;
    }

    internal LauncherProfile[] BackupProfiles(DateTimeOffset stamp, DateOnly? day = null)
    {
        var data = ReadBackup(stamp, day);
        return data.Profiles!.OrderByDescending(p => p.Id == data.ActiveProfileId)
            .Select(p => new LauncherProfile(p.Id,p.Name) { GroupCount = p.Groups.Count }).ToArray();
    }

    internal LauncherState RestoreBackup(long revision, DateTimeOffset stamp, string id, DateOnly? day = null)
    {
        var profile = Profile(ReadBackup(stamp, day),id);
        // Use a fresh identity for every restored group. Never reactivate a deleted XL link.
        return ImportProfile(revision,new(ProfileFormat,1,profile.Name,profile.Layout,profile.ButtonCount,
            profile.Mascot ?? ReadAppearance().Mascot,profile.Groups));
    }
}

internal sealed partial class QuickLauncherView
{
    private void AddBackupPicker(Panel parent, At at)
    {
        var panel = new StackPanel { Margin = new(0,4,0,4) };
        var section = Identify(new Expander { Header = "자동 백업에서 복원", Content=panel, Margin = new(2,5,2,4) },
            "LauncherBackupHistory","자동 백업에서 복원");
        section.SetResourceReference(ForegroundProperty,"HabitText");
        parent.Children.Add(section);
        bool Current() => Valid(at) && showingConfiguration && form.IsAncestorOf(section);
        ComboBox Field(string id,string caption)
        {
            var field = Identify(new ComboBox { MinHeight=28, Margin=new(0,3,0,3), MaxDropDownHeight=180 },id,caption);
            field.SetResourceReference(StyleProperty,"WidgetAppearancePicker");
            panel.Children.Add(field);
            return field;
        }
        var dates = Field("LauncherBackupDate","백업 시각");
        var profiles = Field("LauncherBackupProfile","복원할 프로필");
        var hint = Label("",11,"HabitMuted");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextTrimming = TextTrimming.None;
        panel.Children.Add(hint);
        panel.Children.Add(Command("백업 폴더 열기", "LauncherBackupsOpen", "이 계정의 런처 백업 폴더 열기", () =>
        {
            if (!Current()) return;
            try { store.OpenBackupFolder(); }
            catch (Exception e) when (Expected(e) || e is System.ComponentModel.Win32Exception)
            { hint.Text = "백업 폴더를 열 수 없어요. 저장 위치와 권한을 확인해 주세요."; }
        }));
        var restore = Command("새 프로필로 복원","LauncherBackupRestore","기존 프로필을 그대로 두고 복원",() =>
        {
            if (!Current() || dates.SelectedItem is not ComboBoxItem { Tag: BackupPoint point } ||
                profiles.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            ChangeConfiguration(at,()=>store.RestoreBackup(at.Revision,point.Stamp,id,point.Day),
                "새 프로필로 복원했습니다. XL 키와 자동 전환 앱은 필요할 때 다시 연결하세요.",true);
        });
        restore.IsEnabled = false;
        panel.Children.Add(restore);
        int ticket = 0;
        section.Expanded += (_,_) =>
        {
            if (!Current() || dates.Items.Count > 0) return;
            try
            {
                foreach (var point in store.BackupHistory())
                    dates.Items.Add(new ComboBoxItem { Content=point.Label, Tag=point });
                if (dates.Items.Count == 0) hint.Text="아직 백업이 없어요. 프로필을 편집할 때 이 PC에 저장됩니다.";
                else dates.SelectedIndex=0;
            }
            catch (Exception error) when (Expected(error)) { hint.Text="백업 폴더를 열 수 없어요."; }
        };
        dates.SelectionChanged += async (_,_) =>
        {
            var request=++ticket;
            profiles.Items.Clear();
            restore.IsEnabled=false;
            if (!Current() || dates.SelectedItem is not ComboBoxItem { Tag: BackupPoint point }) return;
            hint.Text="백업 확인 중…";
            try
            {
                var choices = await Task.Run(()=>store.BackupProfiles(point.Stamp,point.Day));
                if (!Current() || request != ticket) return;
                foreach (var profile in choices)
                    profiles.Items.Add(new ComboBoxItem { Tag=profile.Id,Content=$"{profile.Name}  ·  그룹 {profile.GroupCount}개" });
                profiles.SelectedIndex=0;
                restore.IsEnabled=state!.Profiles.Count < QuickLauncherStore.MaxProfiles;
                hint.Text=restore.IsEnabled ? $"최근 {GeuttunDeckSnapshots.Limit}개와 일별 {GeuttunDeckSnapshots.DailyLimit}일치를 따로 보관합니다." :
                    "프로필이 가득 찼어요. 빈자리를 만든 후 복원하세요.";
            }
            catch (Exception error) when (Expected(error))
            {
                if (Current() && request == ticket) hint.Text="이 백업을 읽지 못했어요. 다른 시각을 선택하세요.";
            }
        };
    }
}
