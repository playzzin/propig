using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherStore
{
    internal const string ProfileExtension = ".geuttun-launcher.json";
    private const string ProfileFormat = "propig.geuttun-launcher.profile";
    private const int ProfileLimit = 4 * 1024 * 1024;
    internal sealed record PortableProfile(string Format, int Version, string Name, string Layout,
        int ButtonCount, string Mascot, List<LauncherGroup> Groups);

    // Transfer visible settings only. Never export account information, app links or unknown extension data.
    private static List<LauncherGroup> PortableGroups(IEnumerable<LauncherGroup> groups) => groups.Select(g =>
        new LauncherGroup(Guid.NewGuid().ToString("N"), g.Name, g.Items.Select(i =>
            new LauncherItem(i.Title, i.Action, i.Target) { Icon = i.Icon, DeckImage = i.ValidImage }).ToList())
            { Slot = g.Slot, Workspace = g.Workspace is not {} w ? null : w with
                {
                    Deck=null, SwitchTo=null, Seats=w.Seats.Select(seat=>seat==null?null:seat with {Project=null}).ToArray()
                } }).ToList();

    private static void RequireTransferFile(string path)
    {
        if (!path.EndsWith(ProfileExtension,StringComparison.OrdinalIgnoreCase) || !GeuttunDeckDropTargets.IsLocalShape(path))
            throw new InvalidDataException("이 PC에서 .geuttun-launcher.json 파일을 선택해 주세요.");
    }

    internal void ExportProfile(string path, long revision, string mascot, Func<bool> current)
    {
        RequireTransferFile(path);
        var state = Read();
        if (state.Revision != revision || !current()) throw new InvalidOperationException(Stale);
        var active = state.Profiles.Single(p => p.Id == state.ActiveProfileId);
        var profile = new PortableProfile(ProfileFormat, state.Groups.Any(g=>g.Workspace!=null)?2:1, active.Name, state.Layout, state.ButtonCount,
            state.ProfileMascot ?? mascot, PortableGroups(state.Groups));
        ValidatePortable(profile);
        string temp = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, profile);
                if (file.Length > ProfileLimit) throw new InvalidDataException("프로필 파일의 크기 제한을 넘었습니다.");
                file.Flush(flushToDisk:true);
            }
            if (!current() || Read().Revision != revision) throw new InvalidOperationException(Stale);
            File.Move(temp, path, overwrite:true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static PortableProfile InspectProfile(string path)
    {
        RequireTransferFile(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is 0 or > ProfileLimit) throw BadProfiles();
        var profile = JsonSerializer.Deserialize<PortableProfile>(file) ?? throw BadProfiles();
        ValidatePortable(profile);
        return profile;
    }

    private static void ValidatePortable(PortableProfile profile)
    {
        if (profile.Format != ProfileFormat || profile.Version is not (1 or 2) || !KnownLayout(profile.Layout) ||
            !KnownMascot(profile.Mascot) || !GeuttunDeckTargets.ValidLabel(profile.Name) ||
            profile.ButtonCount is < MinButtonCount or > MaxButtonCount) throw BadProfiles();
        ValidateGroups(profile.Groups, true);
        if(profile.Version!=(profile.Groups.Any(g=>g.Workspace!=null)?2:1) ||
            profile.Groups.Any(g=>g.Workspace is {} w && (!w.Bound(g) || w.Deck!=null || w.SwitchTo!=null ||
                w.Seats.Any(seat=>seat?.Project!=null)))) throw BadProfiles();
    }

    internal LauncherState ImportProfile(long revision, PortableProfile input) => ProfilesAccess(revision, data =>
    {
        ValidatePortable(input);
        if (data.Profiles!.Count >= MaxProfiles) throw new ArgumentException($"프로필은 {MaxProfiles}개까지 만들 수 있습니다.");
        string title = AvailableName(data, input.Name);
        var imported = NewProfile(Guid.NewGuid().ToString("N"), title, PortableGroups(input.Groups));
        SortGroups(imported.Groups);
        imported.Mascot = input.Mascot;
        imported.Layout = input.Layout;
        imported.ButtonCount = input.ButtonCount;
        data.Profiles.Add(imported);
        data.ActiveProfileId = imported.Id;
        data.ManualProfileId = null;
        return true;
    });
}

internal sealed partial class QuickLauncherView
{
    private async Task TransferProfile(At at, bool export, string? path = null)
    {
        if (ManagerWindow is not { } owner || !Valid(at) || busy) return;
        bool Current() => Valid(at) && ManagerWindow == owner && showingConfiguration && owner.IsVisible;
        const string filter = "그뚠 런처 프로필|*" + QuickLauncherStore.ProfileExtension;
        try
        {
            if (export)
            {
                var picker = new SaveFileDialog { Title = "현재 런처 프로필 내보내기", Filter = filter, OverwritePrompt = true,
                    DefaultExt = QuickLauncherStore.ProfileExtension, FileName = "그뚠 런처" + QuickLauncherStore.ProfileExtension };
                if (picker.ShowDialog(owner) != true || !Current()) return;
                store.ExportProfile(picker.FileName, at.Revision, appearance.Mascot, Current);
                Say("현재 프로필을 파일에 저장했습니다.");
                return;
            }
            if (path == null)
            {
                var open = new OpenFileDialog { Title = "런처 프로필 가져오기", Filter = filter, CheckFileExists = true };
                if (open.ShowDialog(owner) != true || !Current()) return;
                path = open.FileName;
            }
            var incoming = await Task.Run(() => QuickLauncherStore.InspectProfile(path));
            if (!Current()) return;
            string shape = Arrangements.Single(x => x.Id == incoming.Layout).Label;
            var counts = incoming.Groups.SelectMany(g=>g.Items).GroupBy(i=>i.Action)
                .Select(g => (g.Key switch { "web" => "링크", "app" => "앱", "folder" => "폴더", _ => "파일" }) + $" {g.Count()}개");
            var question = $"‘{incoming.Name}’  ·  {shape}  ·  바로가기 {incoming.Groups.Count}개\n" + string.Join("  ·  ",counts) +
                "\n\n새 프로필에 추가합니다. 기존 프로필은 유지됩니다.\n신뢰하는 파일만 가져오고 실행 전에 등록 대상을 확인하세요.";
            if (MessageBox.Show(owner, question,"런처 프로필 가져오기",MessageBoxButton.OKCancel,
                MessageBoxImage.Information,MessageBoxResult.Cancel)!=MessageBoxResult.OK || !Current()) return;
            ChangeProfile(at, () => store.ImportProfile(at.Revision, incoming), "새 프로필을 가져왔습니다.");
        }
        catch (Exception error) when (Expected(error))
        {
            if (Current()) Report(at, error is JsonException ? new InvalidDataException("런처 프로필 파일 형식을 확인해 주세요.") : error);
        }
    }
}
