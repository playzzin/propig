using System.IO;
using System.Windows;

namespace ProPig.Habits;

// Keep Windows clipboard data opaque. Only a still-open source view in this process,
// in the same account and profile session, can redeem its existing copy ticket.
internal sealed class ProgramTransfer
{
    internal const string DeckFormat = "ProPig.XL.KeyReference.v1";
    internal const string LauncherFormat = "ProPig.QuickLauncher.Clipboard.v1";
    private static WeakReference<ProgramTransfer>? last;
    private readonly string accountFile, format;
    private readonly Guid token;
    private readonly Func<bool> active;
    private readonly Func<LauncherItem[]>? items;
    private readonly Func<GeuttunDeckKey>? key;

    internal ProgramTransfer(QuickLauncherStore owner, Guid token, Func<bool> active,
        Func<LauncherItem[]>? items = null, Func<GeuttunDeckKey>? key = null)
    {
        accountFile = owner.FilePath;
        this.token = token;
        this.active = active;
        this.items = items;
        this.key = key;
        format = items != null ? DeckFormat : LauncherFormat;
        last = new(this);
    }

    internal static ProgramTransfer Resolve(IDataObject data, string format, QuickLauncherStore account)
    {
        if (last == null || !last.TryGetTarget(out var source) || source.format != format ||
            !StringComparer.OrdinalIgnoreCase.Equals(source.accountFile, account.FilePath) ||
            !data.TryGetData<MemoryStream>(format, false, out var ticket) || ticket?.Length != 16 ||
            new Guid(ticket.ToArray()) != source.token || !source.active())
            throw new ArgumentException("같은 계정에서 원본 창을 열고 다시 복사해 주세요.");
        return source;
    }

    internal LauncherItem[] Buttons() => items!();
    internal GeuttunDeckKey Key() => key!();

    internal static bool CanBeButton(GeuttunDeckKey source) =>
        source.Action is "web" or "app" or "folder" or "file" && source.Hold == null && source.Double == null;

    internal static LauncherItem AsButton(GeuttunDeckKey source)
    {
        if (!CanBeButton(source))
            throw new ArgumentException("앱·파일·폴더·웹 주소 한 가지로 연결된 키를 복사해 주세요.");
        return new(source.Title, source.Action, source.Target)
        {
            Icon = source.Action == "web" ? source.Icon : null,
            DeckImage = source.HasValidArtwork ? source.StoredImage : null
        };
    }

    internal static GeuttunDeckKey AsKey(string profile, LauncherGroup group)
    {
        if (group.Items.Count == 0) throw new ArgumentException("빈 실행 그룹은 붙여넣을 수 없어요.");
        if (group.Items.Count > 1 || group.Workspace!=null)
            return new(group.Name, GeuttunDeckActions.LauncherGroup, $"{profile}/{group.Id}", "#27554F", "grid");
        var item = group.Items[0];
        return ItemKey(group.Name, item with { DeckImage = item.ValidImage });
    }

    internal static GeuttunDeckKey ItemKey(string name, LauncherItem item)
    {
        return new(name, item.Action, item.Target, "#27554F", item.Icon ?? item.Action switch
        {
            "web" => "globe", "folder" => "folder", "app" => "app", _ => "note"
        }, item.DeckImage?.Text);
    }
}

// A drag is shorter lived than a clipboard copy. The destination can reserve one drop
// on this dispatcher, but only the source can complete it after OLE returns Copy.
internal sealed class ProgramDrag<T> : IDisposable
{
    private const string Format = "ProPig.ProgramDrag.v1";
    [ThreadStatic] private static ProgramDrag<T>? active;
    private readonly Guid token = Guid.NewGuid();
    private readonly string accountFile;
    private Action<T>? accept;

    internal ProgramDrag(IDataObject data, QuickLauncherStore account)
    {
        accountFile = account.FilePath;
        data.SetData(Format, new MemoryStream(token.ToByteArray(), writable: false), false);
        active = this;
    }

    internal static bool Match(IDataObject data, QuickLauncherStore account, Action<T>? drop = null)
    {
        if (active is not { accept: null } source ||
            !StringComparer.OrdinalIgnoreCase.Equals(source.accountFile, account.FilePath) ||
            !data.TryGetData<MemoryStream>(Format, false, out var ticket) || ticket?.Length != 16 ||
            new Guid(ticket.ToArray()) != source.token || active != source || source.accept != null) return false;
        source.accept = drop;
        return true;
    }

    internal bool Requested => active == this && accept != null;

    internal void Complete(T item)
    {
        if (!Requested) return;
        var write = accept!;
        Dispose();
        write(item);
    }

    public void Dispose()
    {
        if (active == this) active = null;
        accept = null;
    }
}
