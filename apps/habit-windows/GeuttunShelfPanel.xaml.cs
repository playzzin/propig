using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed class ShelfClipboardAccess
{
    internal Func<IDataObject?> Read { get; init; } = Clipboard.GetDataObject;
    internal Action<IDataObject> Write { get; init; } = data => Clipboard.SetDataObject(data, copy: true);
    internal Func<Func<bool>, bool> Paste { get; init; } = _ => false;
    internal Func<string?> Destination { get; init; } = () => null;
    internal Func<Window, Func<bool>, Action<string>, IDisposable> Listen { get; init; } =
        (owner, valid, capture) => new GeuttunShelfClipboard(owner, valid, capture);
}

internal sealed partial class GeuttunShelfPanel : UserControl, IDisposable
{
    private readonly Window owner;
    private readonly GeuttunShelfStore store;
    private readonly Func<bool> current;
    private readonly Action back;
    private readonly ShelfClipboardAccess clipboard;
    private readonly SemaphoreSlim updates = new(1, 1);
    private readonly Dictionary<Guid, BitmapSource> thumbnails = [];
    private readonly DispatcherTimer expiry = new() { Interval = TimeSpan.FromHours(1) };
    private IDisposable? listener;
    private ShelfState state = ShelfState.Empty;
    private bool disposed, open, ready, changingRecord, copying, importing, copyOnly, paused;
    private int revision, pending, pageSize = 20;
    private long lastClick;
    private string? storageError;
    internal bool Images { get; private set; }
    private bool Active => !disposed && current();
    private bool Here => Active && open && IsVisible;
    private bool Modal => Shade.Visibility == Visibility.Visible;
    private bool Recording => listener != null && state.Record && !paused;
    internal event Action<bool>? RecordingChanged;
    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    internal GeuttunShelfPanel(Window owner, GeuttunShelfStore store, Func<bool> current, Action back, ShelfClipboardAccess access)
    {
        this.owner = owner;
        this.store = store;
        this.current = current;
        this.back = back;
        clipboard = access;
        InitializeComponent();
        ConfigureOrganize();
        owner.Deactivated += OwnerDeactivated;
        owner.Activated += OwnerActivated;
        Back.Click += (_, _) => { if (selecting) StopSelecting(); else back(); };
        ImagesTab.Click += (_, _) => Open(true);
        ClipsTab.Click += (_, _) => Open(false);
        Mode.Click += async (_, _) =>
        {
            Mode.IsEnabled = false;
            await Change(s => s with { CopyOnly = !s.CopyOnly });
            Mode.IsEnabled = true;
            Guide();
        };
        ImportClipboard.Click += (_, _) => PasteImage();
        ImportFile.Click += (_, _) => ChooseFiles();
        NewPhrase.Click += (_, _) => EditText(null);
        Search.TextChanged += (_, _) =>
        {
            Placeholder.Visibility = Show(Search.Text.Length == 0);
            ClearSearch.Visibility = Show(Search.Text.Length != 0);
            if (!Images && open) RefreshList();
        };
        ClearSearch.Click += (_, _) => { Search.Clear(); Search.Focus(); };
        ImageSearch.TextChanged += (_, _) =>
        {
            ImageHint.Visibility = Show(ImageSearch.Text.Length == 0);
            ClearImageSearch.Visibility = Show(ImageSearch.Text.Length != 0);
            if (Images && open) RefreshList();
        };
        ClearImageSearch.Click += (_, _) => { ImageSearch.Clear(); ImageSearch.Focus(); };
        Exclusions.Click += (_, _) => EditExclusions();
        Record.Click += (_, _) => ToggleRecording();
        ClearHistory.Click += (_, _) => AskClearHistory();
        UndoDelete.Click += (_, _) => _ = RestoreDeleted();
        UndoArrange.Click += (_, _) => _ = RestoreDeleted();
        undoTimer.Tick += (_, _) => RefreshUndo();
        Pending.Click += (_, _) =>
        {
            if (removing || organizing) return;
            if (selecting) { ResetSelection(); Fit(); Guide(); }
            RefreshList();
        };
        More.Click += (_, _) => { pageSize += 20; DrawTexts(); };
        Cancel.Click += (_, _) => CloseDialog();
        Confirm.Click += (_, _) => submit?.Invoke();
        DialogDelete.Click += (_, _) => remove?.Invoke();
        AllowDrop = true;
        PreviewDragOver += HoverFiles;
        PreviewDragLeave += (_, _) => DropHint.Visibility = Visibility.Collapsed;
        PreviewDrop += DropFiles;
        SizeChanged += (_, _) => Fit();
        Scroller.ScrollChanged += (_, e) => { if (e.ViewportWidthChange != 0) SizeCards(); };
        expiry.Tick += (_, _) => { if (Active && state.Texts.Any(t => !t.Pinned)) _ = Change(); };
        _ = Change();
    }

    private void OwnerActivated(object? sender, EventArgs args)
    {
        if (Here && !Busy) Guide();
    }

    // If focus went elsewhere during image decoding, a later activation must not inherit that click.
    private void OwnerDeactivated(object? sender, EventArgs e)
    {
        CancelSort();
        if (copying && !writing) revision++;
    }

    private bool writing;
    private Action<Guid, bool>? pick;
    private int pickSlot;

    internal void SelectForKey(int slot, Action<Guid, bool> selected, string? importPath)
    {
        pick = selected;
        pickSlot = slot;
        Fit();
        if (!Images) RefreshList();
        Guide();
        if (importPath != null) _ = Add(() => GeuttunShelfImages.FromFiles([importPath]));
    }

    internal void Open(bool images)
    {
        if (!Active) return;
        CancelSort();
        ResetSelection();
        revision++;
        open = true;
        Images = images;
        PhotoTools.Visibility = Gallery.Visibility = Show(images);
        TextTools.Visibility = RecentsHead.Visibility = Recents.Visibility = Show(!images);
        ImagesTab.SetResourceReference(BackgroundProperty, images ? "DeckLauncherSelected" : "DeckLauncherSlot");
        ClipsTab.SetResourceReference(BackgroundProperty, !images ? "DeckLauncherSelected" : "DeckLauncherSlot");
        ImagesTab.SetResourceReference(BorderBrushProperty, images ? "HabitMint" : "DeckLauncherEdge");
        ClipsTab.SetResourceReference(BorderBrushProperty, !images ? "HabitMint" : "DeckLauncherEdge");
        Fit();
        RefreshList();
        Guide();
        (images ? ImagesTab : ClipsTab).Focus();
        if (!ready || state.Texts.Any(t => !t.Pinned && t.At <= DateTimeOffset.UtcNow.AddDays(-ShelfState.LifetimeDays)))
            _ = Change();
    }

    internal void Leave()
    {
        CancelSort();
        ResetSelection();
        marks.Clear();
        pick = null;
        open = false;
        revision++;
        CloseDialog();
        Search.Clear();
        ImageSearch.Clear();
        requestedItem = null;
        Recents.Children.Clear();
        Pinned.Children.Clear();
        Gallery.Children.Clear();
        DropHint.Visibility = Visibility.Collapsed;
        thumbnails.Clear();
    }

    private void Guide()
    {
        var destination = clipboard.Destination();
        var mode = copyOnly ? "복사만  ·  Ctrl+V로 붙여넣기" :
            destination != null ? $"붙여넣을 앱  ·  {destination}" : "대상 창이 없으면 복사만 합니다";
        Mode.ToolTip = mode + "\n눌러서 복사만 / 바로 붙여넣기 전환";
        Say(storageError ?? (!ready ? "보관함을 여는 중이에요." :
            pick != null ? "연결할 항목을 눌러 주세요." : mode + (Images ? "  ·  Alt+끌기로 다른 앱에 복사" : "  ·  Ctrl+클릭으로 선택")));
    }

    private void Say(string message)
    {
        Status.Text = message;
        Status.ToolTip = message;
    }

    internal static bool Recoverable(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException
        or InvalidOperationException or NotSupportedException or ArgumentException or CryptographicException or JsonException
        or ExternalException or FormatException or System.Security.SecurityException or OverflowException;

    private static string Warning(Exception error) => error switch
    {
        InvalidOperationException e when e.Source == typeof(GeuttunShelfPanel).Assembly.GetName().Name => e.Message,
        CryptographicException or JsonException => "보관함을 열지 못했어요. 기존 자료를 유지했습니다. Windows 계정을 확인해 주세요.",
        ExternalException => "클립보드를 사용 중이에요. 잠시 후 다시 시도해 주세요.",
        InvalidDataException or FormatException or NotSupportedException => "파일을 읽을 수 없어요. 원본이나 형식을 확인해 주세요.",
        _ => "작업을 마치지 못했어요. 파일과 저장 공간을 확인하고 다시 시도해 주세요."
    };

    // The dispatcher serializes state changes in arrival order. Image decoding never blocks incoming copies.
    private async Task Change(Func<ShelfState, ShelfState>? apply = null, string? message = null,
        ShelfImport[]? imports = null, bool incoming = false, Action? committed = null)
    {
        await updates.WaitAsync();
        try
        {
            if (!Active) return;
            var result = await Task.Run(() => store.Update(apply, imports));
            if (!Active) return;
            var changed = incoming && !state.Texts.SequenceEqual(result.Texts);
            state = result;
            committed?.Invoke();
            if (copyOnly != result.CopyOnly) { copyOnly = result.CopyOnly; Fit(); }
            ready = true;
            storageError = null;
            if (imports != null && open && Images)
                foreach (var item in imports) thumbnails[item.Info.Id] = item.Preview;
            if (state.Texts.Length > 0) expiry.Start();
            else expiry.Stop();
            if ((!state.Record || paused) && listener != null)
            {
                listener.Dispose();
                listener = null;
            }
            if (state.Record && listener == null && !paused)
            {
                listener = clipboard.Listen(owner, () => Active && Recording, Capture);
                if (listener is GeuttunShelfClipboard windows) windows.ExcludedApps = () => state.ExcludedApps;
            }
            if (!open) return;
            if (incoming)
            {
                if (Images || !changed) return;
                if (Modal || selecting || sortSource != null || Scroller.IsMouseOver || Scroller.VerticalOffset > 0 || Search.Text.Length > 0 ||
                    Recents.IsKeyboardFocusWithin || Pinned.IsKeyboardFocusWithin)
                {
                    Pending.Content = $"↑  새 기록 {++pending}개 보기";
                    Pending.ToolTip = selecting ? "선택을 끝내고 새 기록 보기" : "새 기록 보기";
                    Pending.Visibility = Visibility.Visible;
                    return;
                }
            }
            Render();
            if (message != null) Say(message);
            else if (Status.Text == "보관함을 여는 중이에요.") Guide();
        }
        catch (Exception error) when (Recoverable(error))
        {
            storageError = Warning(error);
            if (open && Active)
            {
                Render();
                Say(paused && state.Record ? "지금은 기록을 멈췄지만 설정을 저장하지 못했어요. 다시 열기 전에 확인해 주세요." : storageError);
            }
        }
        finally
        {
            updates.Release();
            if (Active) RecordingChanged?.Invoke(Recording);
        }
    }

    private void Capture(string text)
    {
        if (!Active || !Recording || !ShelfState.ValidText(text)) return;
        var now = DateTimeOffset.UtcNow;
        _ = Change(s => s.Capture(text, now), incoming: true);
    }

    private void EditExclusions()
    {
        if (!ready || !Here || Busy) return;
        Ask("기록에서 제외할 앱", "실행 파일 이름을 쉼표로 구분하세요. 예) msedge.exe, notepad.exe\n목록이 있으면 출처를 알 수 없는 복사도 건너뜁니다. 기존 기록은 유지됩니다.",
            "저장", () =>
            {
                var names = GeuttunShelfClipboard.AppNames(Editor.Text);
                if (names.Any(n => n.Length == 0 || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                { DialogError.Text = "경로 없이 앱 이름만 입력해 주세요."; return; }
                var value = names.Length == 0 ? null : string.Join(",", names);
                _ = SaveDialog(s => s with { ExcludedApps = value }, value == null ? "기록 제외 목록을 비웠어요." : $"앱 {names.Length}개를 기록에서 제외했어요.");
            }, content: state.ExcludedApps ?? "", allowEmpty: true);
    }

    private void ToggleRecording()
    {
        if (!ready) { _ = Change(); return; }
        if (Recording) _ = SetRecording(false);
        else Ask("새로 복사하는 글을 기록할까요?",
            "그뚠뎃을 열어 두면 다른 앱에서 복사한 글도 이 PC에 암호화해 저장합니다. 비밀번호도 포함될 수 있어요. 최근 글은 최대 100개 · 30일, 고정 문구는 직접 삭제할 때까지 보관합니다. 언제든 기록을 끌 수 있습니다. 삭제·만료 후에도 미리보기 업데이트 백업에는 사본이 남을 수 있어요.",
            "동의하고 켜기", () => _ = SetRecording(true));
    }

    private async Task SetRecording(bool on)
    {
        if (changingRecord) return;
        changingRecord = true;
        paused = !on;
        Record.IsEnabled = false;
        if (!on) { listener?.Dispose(); listener = null; }
        await Change(s => s with { Record = on }, on ? "지금부터 복사하는 글을 기록합니다." : "복사 기록을 껐어요.");
        changingRecord = false;
        Record.IsEnabled = true;
    }

    private void ChooseFiles()
    {
        if (!Here || importing || !ready || !Images) return;
        var picker = new OpenFileDialog { Filter = GeuttunShelfImages.FileFilter, Multiselect = true, Title = "보관할 이미지 선택" };
        try
        {
            if (picker.ShowDialog(owner) == true && Here)
            {
                var paths = picker.FileNames;
                _ = Add(() => GeuttunShelfImages.FromFiles(paths));
            }
        }
        catch (Exception error) when (Recoverable(error)) { Say(Warning(error)); }
    }

    private void PasteImage()
    {
        if (!Here || importing || !ready || !Images) return;
        try { _ = Add(GeuttunShelfImages.FromClipboard(clipboard.Read())); }
        catch (Exception error) when (Recoverable(error)) { Say(Warning(error)); }
    }

    private async Task Add(Func<ShelfImport[]> read)
    {
        if (!Here || importing || !Images || Modal || selecting) return;
        var selected = pick;
        int at = revision;
        bool SamePage() => Here && Images && revision == at && pick == selected;
        importing = true;
        ImportFile.IsEnabled = ImportClipboard.IsEnabled = false;
        Say("원본 이미지를 확인하고 있어요.");
        try
        {
            if (!ready) await Change();
            if (!ready || !SamePage()) return;
            var existing = state.Pictures;
            var requested = await Task.Run(read);
            // An explicit key import keeps its own ID. Deleting an unrelated photo must not break the key.
            var images = selected != null ? requested : await Task.Run(() => store.NewPictures(existing, requested));
            if (!SamePage()) return;
            if (images.Length == 0) { Say("이미 보관한 이미지예요. 같은 파일은 한 번만 저장합니다."); return; }
            ImageSearch.Clear();
            var skipped = requested.Length - images.Length;
            await Change(message: skipped == 0 ? $"이미지 {images.Length}장을 이 PC에 저장했어요."
                : $"이미지 {images.Length}장 저장  ·  중복 {skipped}장 제외", imports: images);
            if (!SamePage()) return;
            if (selected != null && images.Length == 1 && state.Pictures.Contains(images[0].Info))
                selected(images[0].Info.Id, true);
            else
            {
                Gallery.UpdateLayout();
                Gallery.Children.OfType<Border>().LastOrDefault()?.BringIntoView();
            }
        }
        catch (Exception error) when (Recoverable(error)) { if (Here) Say(Warning(error)); }
        finally
        {
            importing = false;
            ImportFile.IsEnabled = ImportClipboard.IsEnabled = true;
            if (Here) SyncSelectionTools();
        }
    }

    private bool CanDropFiles(DragEventArgs e) => Images && Here && !Modal && !importing && !selecting && ready &&
        e.AllowedEffects.HasFlag(DragDropEffects.Copy) && e.Data.GetDataPresent(DataFormats.FileDrop, false);

    private void HoverFiles(object sender, DragEventArgs e)
    {
        if (!Images || Modal) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        try
        {
            var valid = CanDropFiles(e);
            DropHint.Visibility = Show(valid);
            if (valid) e.Effects = DragDropEffects.Copy;
        }
        catch (Exception error) when (Recoverable(error)) { DropHint.Visibility = Visibility.Collapsed; }
    }

    private void DropFiles(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (!Images || Modal) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        try
        {
            if (!CanDropFiles(e) || e.Data.GetData(DataFormats.FileDrop, false) is not string[] paths) return;
            e.Effects = DragDropEffects.Copy;
            _ = Add(() => GeuttunShelfImages.FromFiles(paths));
        }
        catch (Exception error) when (Recoverable(error)) { Say(Warning(error)); }
    }

    private async Task Use(object item, bool justCopy)
    {
        if (!Here || Modal || copying || selecting || sorting || Environment.TickCount64 - lastClick < 250) return;
        int at = revision;
        var before = GeuttunShelfClipboard.GetClipboardSequenceNumber();
        bool Valid() => Here && !Modal && revision == at && (item is ShelfText t ? state.Texts.Any(x => x.Id == t.Id && x.Text == t.Text) :
            item is ShelfPicture p && state.Pictures.Contains(p));
        if (!Valid()) { Say("목록이 바뀌었어요. 다시 선택해 주세요."); RefreshList(); return; }
        if (!justCopy && pick is { } select)
        {
            if (item is ShelfPicture picture) select(picture.Id, true);
            else if (item is ShelfText { Pinned: true } text) select(text.Id, false);
            else Say("먼저 별을 눌러 즐겨찾기에 고정한 다음 선택하세요. 최근 기록은 자동으로 만료됩니다.");
            return;
        }
        copying = true;
        try
        {
            if (item is ShelfPicture) Say("원본을 불러오고 있어요.");
            var message = await SendItem(item, justCopy || copyOnly, before, Valid);
            if (Here && revision == at) Say(message[2..]);
        }
        catch (Exception error) when (Recoverable(error)) { if (Here) Say(Warning(error)); }
        finally { copying = writing = false; }
    }

    // Resolve the ID again on every tap. Neither the text nor a picture path is in the key.
    internal async Task<string> UseKey(string target, Func<bool> currentKey, bool copyOnly = false)
    {
        if (!Guid.TryParseExact(target, "N", out var id) || !Active || open || copying ||
            Environment.TickCount64 - lastClick < 250) return "! 잠시 후 다시 눌러 주세요.";
        int at = revision;
        bool Valid() => Active && !open && at == revision && currentKey();
        if (!Valid()) return "! 키가 바뀌었습니다.";
        var before = GeuttunShelfClipboard.GetClipboardSequenceNumber();
        copying = true;
        try
        {
            var latest = await Task.Run(() => store.Update());
            if (!Valid()) return "! 키가 바뀌었습니다.";
            var item = (object?)latest.Pictures.FirstOrDefault(p => p.Id == id)
                ?? latest.Texts.FirstOrDefault(t => t.Id == id && t.Pinned);
            return item == null ? "! 항목이 없어요. 문구를 다시 고정하거나 키를 우클릭해 ‘보관함 다시 연결’을 선택하세요."
                : await SendItem(item, copyOnly || latest.CopyOnly, before, Valid);
        }
        catch (Exception error) when (Recoverable(error)) { return "! " + Warning(error); }
        finally { copying = writing = false; }
    }

    private async Task<string> SendItem(object item, bool onlyCopy, uint before, Func<bool> valid)
    {
        DataObject data;
        if (item is ShelfPicture picture)
        {
            var prepared = await Task.Run(() => GeuttunShelfImages.ForPaste(store.ReadPicture(picture)));
            data = GeuttunShelfImages.ClipboardImage(prepared.Bitmap, prepared.Png);
        }
        else
        {
            data = new DataObject();
            data.SetText(((ShelfText)item).Text, TextDataFormat.UnicodeText);
        }
        if (!valid() || before != GeuttunShelfClipboard.GetClipboardSequenceNumber())
            return "! 항목이나 클립보드가 바뀌었어요. 다시 선택해 주세요.";
        data.SetData(GeuttunShelfClipboard.OwnFormat, new MemoryStream([1]), autoConvert: false);
        clipboard.Write(data);
        lastClick = Environment.TickCount64;
        var number = GeuttunShelfClipboard.GetClipboardSequenceNumber();
        writing = true;
        if (onlyCopy) return "✓ 복사했어요. 원하는 곳에 Ctrl+V로 붙여넣으세요.";
        if (valid() && clipboard.Paste(() => valid() && number == GeuttunShelfClipboard.GetClipboardSequenceNumber()))
            return "✓ 이전 창에 붙여넣기를 요청했어요.";
        return "✓ 복사했어요. 붙여넣을 창을 선택하고 Ctrl+V를 누르세요.";
    }

    internal void KeyInput(KeyEventArgs e)
    {
        if (!Here || e.Handled) return;
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Escape)
        {
            e.Handled = true;
            if (e.IsRepeat || !Shade.IsEnabled) return;
            if (sorting) CancelSort();
            else if (Modal) CloseDialog();
            else if (selecting) StopSelecting();
            else if (Images && ImageSearch.Text.Length != 0) ImageSearch.Clear();
            else if (!Images && Search.Text.Length != 0) Search.Clear();
            else back();
            return;
        }
        if (Modal || sorting) return;
        if (key == Key.Enter && e.IsRepeat) { e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && !selecting && key is Key.F or Key.K)
        {
            e.Handled = true;
            var field = Images ? ImageSearch : Search;
            field.Focus();
            field.SelectAll();
            return;
        }
        if (Search.IsKeyboardFocusWithin || ImageSearch.IsKeyboardFocusWithin) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.A && pick == null)
        {
            e.Handled = true;
            if (!e.IsRepeat) SelectAll(toggle: false);
            return;
        }
        if (selecting)
        {
            if (Keyboard.Modifiers == ModifierKeys.None && key == Key.Delete)
            {
                e.Handled = true;
                if (!e.IsRepeat) AskRemoveSelected();
            }
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.Z)
        {
            e.Handled = true;
            if (!e.IsRepeat) _ = RestoreDeleted();
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.V)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (Images) PasteImage();
            else
            {
                try
                {
                    if (clipboard.Read()?.GetData(DataFormats.UnicodeText, false) is string value && ShelfState.ValidText(value))
                        EditText(null, value);
                    else Say("복사한 글이 없거나 16,384자를 넘었어요.");
                }
                catch (Exception error) when (Recoverable(error)) { Say(Warning(error)); }
            }
            return;
        }
        if (Keyboard.FocusedElement is not Button { Tag: ShelfPicture or ShelfText } b) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.C)
        {
            e.Handled = true;
            if (!e.IsRepeat) _ = Use(b.Tag, true);
        }
        if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Delete or Key.F2)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (key == Key.Delete) RequestDelete(b.Tag);
            else Details(b.Tag);
        }
    }

    public void Dispose()
    {
        CancelSort();
        ResetSelection();
        marks.Clear();
        disposed = true;
        owner.Deactivated -= OwnerDeactivated;
        owner.Activated -= OwnerActivated;
        listener?.Dispose();
        listener = null;
        expiry.Stop();
        undoTimer.Stop();
        deletions.Clear();
        state = ShelfState.Empty;
        thumbnails.Clear();
    }
}
