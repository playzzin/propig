using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed record GeuttunDeckTransferData(string Name, List<GeuttunDeckPage> Pages, string ActivePageId, int Unassigned, GeuttunDeckGrid? Grid = null);

internal static class GeuttunDeckTransfer
{
    private const string Format = "propig.geuttun-xl.profile";
    private const string Extension = ".geuttun-xl.json";
    private const int Limit = 40 * 1024 * 1024;
    // Both older branches exported version 4. Combining groups and GIFs needs its own portable version.
    private const int GroupOrAnimationVersion = 4, GroupsAndAnimationVersion = 5;
    private const int GridVersion = 6, MediaVersion = 7, TimeVersion = 8;
    private sealed record Portable(string Format, int Version, string Name, string ActivePageId, List<GeuttunDeckPage> Pages,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckGrid? Grid = null);

    internal static GeuttunDeckTransferData Read(string path)
    {
        RequireLocal(path);
        if (Path.GetFileName(path).Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            return GeuttunDeckLegacyProfile.Read(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 2 or > Limit) throw new InvalidDataException("프로필 크기는 40MB까지 지원합니다.");
        var transfer = JsonSerializer.Deserialize<Portable>(stream);
        if (transfer is not { Format: Format, Version: >= 1 and <= TimeVersion, Pages.Count: >= 1 and <= GeuttunDeckStore.MaxStoredPages } ||
            transfer.Pages.Any(page => page?.Keys == null || page.Keys.Values.Any(key => key == null || !key.HasValidArtwork)))
            throw new InvalidDataException("그뚠뎃 프로필과 키 그림의 형식을 확인해 주세요.");
        DisconnectLocalLinks(transfer.Pages);
        GeuttunDeckGrid.Validate(transfer.Grid);
        if (transfer.Version < TimeVersion && UsesTime(transfer.Pages)) throw new InvalidDataException("시계 키의 버전을 확인하세요.");
        if (transfer.Version < GridVersion && GeuttunDeckGrid.Expanded(transfer.Pages) ||
            transfer.Pages.Any(page => page.Keys.Keys.Any(k => k is < 0 or >= GeuttunDeckGrid.Maximum)))
            throw new InvalidDataException("가져올 키 배열과 키 번호를 확인해 주세요.");
        var groups = transfer.Pages.Any(page => page.IsGroup);
        var animation = GeuttunDeckStore.HasAnimatedIcons(transfer.Pages);
        if (transfer.Version < GroupOrAnimationVersion && (groups || animation || transfer.Pages.Count > GeuttunDeckStore.MaxPages) ||
            transfer.Version < GroupsAndAnimationVersion && groups && animation)
            throw new InvalidDataException("가져올 그뚠뎃 프로필의 버전을 확인해 주세요.");
        return new(transfer.Name, transfer.Pages, transfer.ActivePageId, transfer.Pages.Sum(p => p.Keys.Values.Count(k => k.Action == "none")), transfer.Grid);
    }

    private static bool UsesTime(IEnumerable<GeuttunDeckPage> pages) =>
        pages.Any(page=>page.Keys.Values.Any(key=>key.Action is "timer" or "stopwatch"));

    private static bool UsesMedia(IEnumerable<GeuttunDeckPage> pages) =>
        pages.Any(page => page.Keys.Values.Any(key => key.Actions().Any(step => step.Action == GeuttunDeckActions.Media)));

    // A portable profile must never select an existing local group or profile, even if its IDs are known.
    private static void DisconnectLocalLinks(List<GeuttunDeckPage> pages)
    {
        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            if (!page.Keys.Values.Any(k => GeuttunDeckActions.IsLocalLink(k.Action))) continue;
            pages[i] = page with { Keys = page.Keys.ToDictionary(p => p.Key, p =>
                GeuttunDeckActions.IsLocalLink(p.Value.Action) ? p.Value with { Action="none",Target="" } : p.Value) };
        }
    }

    internal static int Write(string destination, GeuttunDeckStore store, Func<bool> current)
    {
        RequireLocal(destination);
        if (!destination.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("파일 이름의 끝을 .geuttun-xl.json으로 지정해 주세요.");
        var snapshot = store.Read();
        var profile = store.Profiles(snapshot).Single(p => p.Id == store.ActiveProfile(snapshot));
        var pages = GeuttunDeckStore.TransferPages(snapshot.Pages, out var omitted);
        DisconnectLocalLinks(pages);
        var groups = pages.Any(page => page.IsGroup);
        var animation = GeuttunDeckStore.HasAnimatedIcons(pages);
        var version = groups && animation ? GroupsAndAnimationVersion : groups || animation ? GroupOrAnimationVersion :
            pages.Any(page => page.Keys.Values.Any(key => key.HasExtensions())) ? 3 :
            pages.Any(page => page.Background != null) ? 2 : 1;
        var grid = GeuttunDeckGrid.For(snapshot);
        if (GeuttunDeckGrid.Expanded(pages)) version = GridVersion;
        if (UsesMedia(pages)) version = MediaVersion;
        if (UsesTime(pages)) version = TimeVersion;
        var transfer = new Portable(Format, version, profile.Name, snapshot.ActivePageId, pages, grid == GeuttunDeckGrid.Default ? null : grid);
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, transfer);
                if (output.Length > Limit) throw new InvalidDataException("프로필 크기는 40MB까지 지원합니다.");
                output.Flush(flushToDisk: true);
            }
            if (!current()) throw new InvalidOperationException("계정 또는 프로필이 바뀌어 내보내기를 취소했습니다.");
            File.Move(temp, destination, overwrite: true);
            return omitted;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void RequireLocal(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('/' or '\\') ||
            path.AsSpan(2).Contains(':') || new DriveInfo(path[..3]).DriveType is not
                (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
            throw new InvalidDataException("이 PC의 드라이브에서 파일을 선택해 주세요.");
    }

    // Imported key artwork uses Windows imaging codecs. Keep all reads off the dispatcher and never run imported keys.
    private static Task<GeuttunDeckTransferData> ReadAsync(string path)
    {
        var result = new TaskCompletionSource<GeuttunDeckTransferData>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { result.SetResult(Read(path)); }
            catch (Exception e) { result.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    internal static bool TryImport(GeuttunDeckView view, GeuttunDeckStore store, GeuttunDeckTransferData transfer, Func<bool> current)
    {
        if (!current() || !view.FlushInspectorEdit() || !current()) return false;
        store.AddImportedProfile(transfer.Name, transfer.Pages, transfer.ActivePageId, transfer.Grid);
        view.ReloadProfiles();
        return true;
    }

    internal static void Attach(Window owner, GeuttunDeckView view, GeuttunDeckStore store, Func<bool> current)
    {
        bool busy = false;
        view.ExportProfileRequested += () =>
        {
            if (busy || !current()) return;
            busy = true;
            try
            {
                var initial = store.ActiveProfile(store.Read());
                var dialog = new SaveFileDialog { Title = "현재 그뚠뎃 프로필 내보내기", FileName = "그뚠뎃" + Extension,
                    DefaultExt = Extension, Filter = "그뚠뎃 프로필|*" + Extension, OverwritePrompt = true };
                bool SameProfile() => current() && store.ActiveProfile(store.Read()) == initial;
                if (dialog.ShowDialog(owner) != true || !SameProfile()) return;
                var hasLinks = store.Read().Pages.Any(p => p.Keys.Values.Any(k => GeuttunDeckActions.IsLocalLink(k.Action)));
                var omitted = Write(dialog.FileName, store, SameProfile);
                view.ShowProfileStatus((omitted == 0 ? "✓ 현재 프로필의 키와 아이콘을 파일에 저장했습니다." :
                    $"✓ 프로필을 내보냈습니다. 읽을 수 없는 그림 {omitted}개는 복사본에서 기본 아이콘으로 표시됩니다.") +
                    (hasLinks ? " 실행 그룹과 프로필 전환 키는 가져온 PC에서 다시 연결하세요." : ""));
            }
            catch (Exception e) when (GeuttunDeckView.ExpectedError(e)) { view.ShowProfileStatus("! " + GeuttunDeckView.ErrorText(e)); }
            finally { busy = false; }
        };
        view.ImportProfileRequested += async () =>
        {
            if (busy || !current()) return;
            busy = true;
            try
            {
                var initial = store.ActiveProfile(store.Read());
                bool SameProfile() => current() && store.ActiveProfile(store.Read()) == initial;
                var dialog = new OpenFileDialog { Title = "그뚠뎃 프로필 또는 이전 .sdProfile 폴더의 manifest.json 선택",
                    Filter = "그뚠뎃 · Stream Dock XL 프로필|*.geuttun-xl.json;manifest.json|그뚠뎃 프로필|*.geuttun-xl.json|Stream Dock XL 프로필|manifest.json",
                    CheckFileExists = true, DereferenceLinks = false };
                if (dialog.ShowDialog(owner) != true || !SameProfile()) return;
                view.ShowProfileStatus("… 프로필을 읽는 중입니다.");
                var transfer = await ReadAsync(dialog.FileName);
                if (!SameProfile()) return;
                store.InspectImport(transfer);
                var count = transfer.Pages.Sum(p => p.Keys.Count);
                string pending = transfer.Unassigned == 0 ? "" : $"\n동작을 다시 지정할 키 {transfer.Unassigned}개는 이름과 자리를 유지합니다.";
                if (MessageBox.Show(owner, $"‘{transfer.Name}’ · 페이지 {transfer.Pages.Count}개 · 키 {count}개{pending}\n\n새 그뚠뎃 프로필에 복사할까요? 기존 배치와 원본 파일은 유지됩니다.",
                        "그뚠뎃 프로필 가져오기", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    view.ShowProfileStatus("가져오기를 취소했습니다.");
                    return;
                }
                if (!TryImport(view, store, transfer, SameProfile)) return;
                view.ShowProfileStatus($"✓ 새 프로필에 페이지 {transfer.Pages.Count}개와 키 {count}개를 가져왔습니다.");
            }
            catch (Exception e) when (GeuttunDeckView.ExpectedError(e)) { if (current()) view.ShowProfileStatus("! " + GeuttunDeckView.ErrorText(e)); }
            finally { busy = false; }
        };
    }
}
