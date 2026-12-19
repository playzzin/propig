using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ProPig.Habits;

// The dock and the key grid keep their native styles and share the same action vocabulary.
internal static class GeuttunQuickAdd
{
    internal static Button Tile(Button button, string title, string glyph, bool dock = false)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 17, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, dock ? "QrAccent" : "HabitMint");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var chip = new Border { Child = icon, Width = 29, Height = 29, CornerRadius = new(9),
            Background = new SolidColorBrush(Color.FromArgb(22, 100, 207, 170)), Margin = new(0,0,7,0) };
        row.Children.Add(chip);
        row.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center });
        button.Content = row;
        button.Padding = new(3);
        button.Margin = new(3);
        button.MinHeight = 46;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        Motion(button, chip);
        return button;
    }

    internal static void Motion(Button button, FrameworkElement art)
    {
        void Paint(bool pressed) => GeuttunDeckBrandFace.PressSurface(art, pressed, button.IsMouseOver);
        button.MouseEnter += (_, _) => Paint(button.IsPressed);
        button.MouseLeave += (_, _) => Paint(false);
        button.PreviewMouseLeftButtonDown += (_, _) => Paint(true);
        button.PreviewMouseLeftButtonUp += (_, _) => Paint(false);
        button.LostMouseCapture += (_, _) => Paint(false);
    }

    // Preview only the host. Never put a query string or user credentials into status text.
    internal static string AddressHint(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "웹 주소를 입력하면 이름과 로고를 자동으로 찾습니다.";
        return GeuttunDeckDropTargets.Web(WebAddress(value)) is { } url
            ? $"웹사이트  ·  {url.IdnHost}" : "웹 주소를 확인해 주세요. 예) music.youtube.com";
    }

    internal static string WebAddress(string value)
    {
        var text = value.Trim();
        if (!text.Contains("://", StringComparison.Ordinal) && text.Contains('.') &&
            !text.Contains(':') && !text.Contains('\\') && !text.Any(char.IsWhiteSpace))
            text = "https://" + text;
        return text;
    }

    internal static string? BrowseReplacement(Window owner, string action)
    {
        if (action == "folder")
        {
            var folder = new OpenFolderDialog { Title = "다시 연결할 폴더 선택" };
            return folder.ShowDialog(owner) == true ? folder.FolderName : null;
        }
        var file = new OpenFileDialog { Title = action == "app" ? "다시 연결할 앱 선택" : "다시 연결할 파일 선택",
            DereferenceLinks = false, CheckFileExists = true,
            Filter = action == "app" ? "앱 또는 바로가기|*.exe;*.lnk" : "모든 파일|*.*" };
        return file.ShowDialog(owner) == true ? file.FileName : null;
    }

    internal static GeuttunDeckKey Reconnect(GeuttunDeckKey original, GeuttunDeckKey replacement)
    {
        if (original.Action is not ("folder" or "app" or "file") || original.Action != replacement.Action)
            throw new InvalidOperationException("기존 키와 같은 종류의 앱, 파일 또는 폴더를 선택해 주세요.");
        return original with { Target = replacement.Target };
    }

    internal static GeuttunDeckSlotChange[] Repairs(IReadOnlyDictionary<int, GeuttunDeckKey> keys, int slot,
        GeuttunDeckKey replacement)
    {
        var original = keys[slot];
        var id = ProgramLibrary.Identity(original) ?? throw new InvalidOperationException("원래 경로를 확인할 수 없어요.");
        return keys.Where(k => ProgramLibrary.Identity(k.Value) == id)
            .OrderByDescending(k => k.Key == slot).ThenBy(k => k.Key)
            .Select(k => new GeuttunDeckSlotChange(k.Key, k.Value, Reconnect(k.Value, replacement))).ToArray();
    }
}

internal sealed partial class GeuttunDeckView
{
    internal Popup? QuickAdd { get; private set; }
    internal Func<QuickLauncherView?>? FindLauncher { get; set; }
    internal void OpenLinkedLauncher()
    {
        if (IsLoaded && current()) openWidget(WidgetEntry.QuickLauncher.Id);
    }

    private void DetachLauncherButton(RegisterAt at, GeuttunDeckKey linked)
    {
        if (!SameRegistration(at) || Page?.Keys.GetValueOrDefault(at.Slot) != linked ||
            !LauncherGroupChoice.Valid(linked.Target) || !FlushInspectorEdit()) return;
        WithFeedback(() =>
        {
            var ids = linked.Target.Split('/');
            var profile = store.LinkedLauncher.LinkedProfile(ids[0]);
            var group = profile.Groups.FirstOrDefault(g => g.Id == ids[1]);
            if (group is not { Workspace:null, Items.Count:1 })
                throw new InvalidOperationException("연결된 앱이 변경됐어요. 런처에서 확인하세요.");
            var item = ProgramTransfer.AsKey(ids[0],group);
            var independent = linked with { Action=item.Action, Target=item.Target, Title=item.Title,
                Icon=item.Icon, StoredImage=linked.StoredImage ?? item.StoredImage };
            if (CommitSlotChanges(at,[new(at.Slot,linked,independent)],false,"연결 해제"))
            {
                WebLogos?.Register(independent,linked);
                ShowLayoutNotice("이 키만 독립 버튼으로 바꿨어요");
            }
        });
    }

    private void RevealLauncherButton(RegisterAt at, GeuttunDeckKey key, bool edit = false)
    {
        if (!SameRegistration(at) || Page?.Keys.GetValueOrDefault(at.Slot) != key || !LauncherGroupChoice.Valid(key.Target)) return;
        WithFeedback(() =>
        {
            var ids = key.Target.Split('/');
            var launcher = store.LinkedLauncher;
            var snapshot = launcher.LinkedProfile(ids[0]);
            var match = ProgramLibrary.Index(snapshot).FirstOrDefault(row => row.PageId == ids[1]);
            if (match == null) { Say("! 런처 버튼을 찾지 못했어요. F2로 다시 연결하세요.", true); return; }
            match.SharedEdit = edit;
            LauncherWorkspaceSession.Host?.RouteResult(match, edit, launcher);
        });
    }

    private void QuickEditSlot(int slot)
    {
        if (!CanLocate || ShelfOpen || !FlushInspectorEdit() || Window.GetWindow(this) is not { } owner ||
            Page?.Keys.GetValueOrDefault(slot) is not {} key || !ProgramTransfer.CanBeButton(key)) return;
        var at = RegistrationAt(slot,GeuttunDeckBatchKind.Edit);
        bool Valid() => SameRegistration(at) && !ShelfOpen && Page?.Keys.GetValueOrDefault(slot) == key;
        DuoShortcutEditor.Result? result = null;
        if (!ShowEditorDialog(() => (result = DuoShortcutEditor.Show(owner,key,$"그뚠뎃  ·  {slot+1}번",true,Valid,launcher)) != null)
            || !Valid() || result == null) return;
        if (result.Key != key)
        {
            if (!CommitSlotChanges(at,[new(slot,key,result.Key)],false,"빠른 편집")) return;
            WebLogos?.Register(result.Key,key);
            ShowLayoutNotice("버튼을 저장했어요");
            if (IsInspectorSlot(slot)) BindInspector(slot, false);
        }
        if (result.Connect && SameRegistrationLocation(at) && Page?.Keys.GetValueOrDefault(slot) == result.Key)
            _ = SendToLauncher(RegistrationAt(slot,GeuttunDeckBatchKind.Edit),result.Key,connect:true);
    }

    private async Task RepairPath(int slot, GeuttunDeckKey key)
    {
        if (Window.GetWindow(this) is not { } window || Page?.Keys.GetValueOrDefault(slot) != key ||
            !CanLocate || !FlushInspectorEdit()) return;
        var at = RegistrationAt(slot, GeuttunDeckBatchKind.Edit);
        try
        {
            var path = GeuttunQuickAdd.BrowseReplacement(window, key.Action);
            if (path == null || !SameRegistration(at)) return;
            Say("선택한 경로를 확인하고 있어요.");
            var keys = await ResolveEntries([new(true, path)], CancellationToken.None);
            if (!CanLocate || !SameRegistration(at)) return;
            var changes = GeuttunQuickAdd.Repairs(at.Keys, slot, keys.Single());
            if (changes.Length > 1)
            {
                var answer = MessageBox.Show(window,
                    $"이 페이지에서 같은 경로를 쓰는 키 {changes.Length}개를 모두 다시 연결할까요?\n\n" +
                    $"예   ·   {changes.Length}개 모두 변경\n아니요   ·   {slot+1}번만 변경\n취소   ·   변경하지 않음",
                    "경로 복구", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer == MessageBoxResult.Cancel || !CanLocate || !SameRegistration(at)) return;
                if (answer != MessageBoxResult.Yes) changes = [changes[0]];
            }
            if (CommitSlotChanges(at, changes, restoring: false, label: "경로 다시 연결"))
                ShowLayoutNotice($"키 {changes.Length}개를 기존 이름과 그림으로 다시 연결했어요");
        }
        catch (Exception error) when (RegistrationError(error))
        {
            if (SameRegistration(at)) Say("! " + ErrorText(error), true);
        }
    }

    private async Task SendToLauncher(RegisterAt at, GeuttunDeckKey key, bool connect = false)
    {
        bool Valid() => SameRegistration(at) && !launching && !RegistrationInProgress &&
            Page?.Keys.GetValueOrDefault(at.Slot) == key && !ShelfOpen;
        if (!Valid()) return;
        try
        {
            var linked = store.LinkedLauncher;
            var item = ProgramTransfer.AsButton(key);
            var valid = store.WatchSourceKey(at.Profile, at.Page, at.Slot, key, Valid);
            if (!valid()) { Say("! 키가 바뀌었어요. 다시 선택해 주세요.", true); return; }
            var before = linked.Read();
            var duplicate = QuickLauncherView.MatchingButton(before, item);
            if (duplicate != null)
            {
                if (connect) Connect(before, duplicate);
                else Say($"그뚠런처 {duplicate.Slot + 1}번에 이미 있어요. ‘런처와 연결’로 함께 관리할 수 있어요.");
                return;
            }
            string message;
            if (FindLauncher?.Invoke() is { } view)
                message = await view.AddDeckShortcut(linked.FilePath, item, valid);
            else
            {
                int slot = QuickLauncherView.DestinationFor(before, item);
                if (!valid()) return;
                linked.AddAt(before.Revision, slot, null, [item]);
                message = $"그뚠런처 {slot + 1}번에 추가했어요.";
            }
            if (!SameRegistrationLocation(at)) return;
            if (!connect) { Say(message); return; }
            var saved = linked.Read();
            if (saved.ActiveProfileId == before.ActiveProfileId && QuickLauncherView.MatchingButton(saved, item) is { } group)
                Connect(saved, group);
            else Say("! 런처에 추가했지만 목록이 바뀌어 키는 그대로 두었어요.", true);

            void Connect(LauncherState snapshot, LauncherGroup target)
            {
                // No cross-store lock. A stale or failed link leaves the original key usable.
                if (!valid() || target.Workspace != null || target.Items.Count != 1 ||
                    !QuickLauncherStore.SameTarget(target.Items[0], item))
                {
                    Say("! 키 또는 런처가 바뀌었어요. 확인 후 다시 연결해 주세요.", true);
                    return;
                }
                var updated = key with { Action = GeuttunDeckActions.LauncherGroup,
                    Target = $"{snapshot.ActiveProfileId}/{target.Id}" };
                if (CommitSlotChanges(at, [new(at.Slot, key, updated)], restoring: false, label: "런처 연결"))
                    ShowLayoutNotice($"런처 {target.Slot + 1}번과 연결했어요");
            }
        }
        catch (Exception error) when (RegistrationError(error))
        {
            if (SameRegistrationLocation(at)) Say("! " + ErrorText(error), true);
        }
    }

    private bool CanRegisterAt(RegisterAt at, GeuttunDeckKey? expected = null) => SameRegistration(at) && !editing && !ShelfOpen &&
        !launching && !RegistrationInProgress && !editorDialogOpen && !IsBackSlot(at.Slot) &&
        at.Slot < buttons.Count && Page is { } page && !page.IsReserved(at.Slot) && page.Keys.GetValueOrDefault(at.Slot) == expected;

    private void ShowQuickAdd(int slot, string? droppedImage = null)
    {
        if (state == null || Page == null || Window.GetWindow(this) is not { } owner) return;
        var at = RegistrationAt(slot, GeuttunDeckBatchKind.Registration);
        if (!CanRegisterAt(at)) return;
        if (QuickAdd != null) QuickAdd.IsOpen = false;
        var anchor = buttons[slot];
        var body = new StackPanel { Width = Math.Clamp(owner.ActualWidth - 36, 286, 332) };
        var title = new TextBlock { Text = $"{slot + 1}번 키에 추가", FontSize = 16,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(4,0,0,0) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        var header = new DockPanel { Margin = new(0,0,0,5) };
        body.Children.Add(header);
        var actions = new UniformGrid { Columns = 2 };
        body.Children.Add(actions);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly,
            MaxHeight = Math.Clamp(owner.ActualHeight - 34, 180, 410) };
        var surface = new Border { Child = scroll, Padding = new(10) };
        surface.SetResourceReference(StyleProperty, "WidgetFlyoutSurface");
        surface.SetResourceReference(BackgroundProperty, "DeckLauncherPanel");
        var popup = QuickAdd = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom,
            Child = surface, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 2 };
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(surface, KeyboardNavigationMode.Cycle);
        bool Valid() => QuickAdd == popup && popup.IsOpen && CanRegisterAt(at);
        void Finish(Action run)
        {
            bool valid = Valid();
            popup.IsOpen = false;
            if (valid) run();
        }
        Button Command(string label, string id, Action run, bool close = true)
        {
            var b = new Button { Content = label, MinHeight = 38, Margin = new(3), Padding = new(6,3,6,3) };
            b.SetResourceReference(StyleProperty, "XlChip");
            b.SetResourceReference(BackgroundProperty, "DeckLauncherSlot");
            AutomationProperties.SetName(b, label);
            AutomationProperties.SetAutomationId(b, "DeckQuick" + id);
            b.Click += (_, _) =>
            {
                if (close) Finish(run);
                else if (Valid()) run();
            };
            return b;
        }
        var cancel = Command("닫기", "Cancel", () => anchor.Focus());
        DockPanel.SetDock(cancel, Dock.Right);
        header.Children.Add(cancel);
        header.Children.Add(title);
        void Tile(string label, string id, string icon, Action run, bool close = true) =>
            actions.Children.Add(GeuttunQuickAdd.Tile(Command(label, id, run, close), label, icon));
        void ShowAddress()
        {
            actions.Visibility = Visibility.Collapsed;
            title.Text = $"{slot + 1}번 키 · 웹사이트";
            var field = new TextBox { Padding = new(9,7,9,7), MinHeight = 42, Margin = new(3), MaxLength = 2048,
                VerticalContentAlignment = VerticalAlignment.Center };
            field.SetResourceReference(BackgroundProperty, "DeckLauncherSlot");
            field.SetResourceReference(ForegroundProperty, "HabitText");
            field.SetResourceReference(BorderBrushProperty, "HabitControlLine");
            field.SetResourceReference(TextBox.CaretBrushProperty, "HabitText");
            AutomationProperties.SetName(field, "웹 주소");
            AutomationProperties.SetAutomationId(field, "DeckQuickAddress");
            var tip = new TextBlock { Text = GeuttunQuickAdd.AddressHint(""),
                TextWrapping = TextWrapping.Wrap, Margin = new(5,5,5,9), FontSize = 12 };
            tip.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            field.TextChanged += (_, _) =>
            {
                tip.Text = GeuttunQuickAdd.AddressHint(field.Text);
                tip.SetResourceReference(TextBlock.ForegroundProperty,
                    GeuttunDeckDropTargets.Web(GeuttunQuickAdd.WebAddress(field.Text)) == null ? "HabitMuted" : "HabitMint");
            };
            void Submit()
            {
                var address = GeuttunQuickAdd.WebAddress(field.Text);
                if (GeuttunDeckDropTargets.Web(address) == null)
                {
                    tip.Text = "https://로 시작하는 웹 주소를 확인해 주세요.";
                    tip.SetResourceReference(TextBlock.ForegroundProperty, "GeuttunBrushStatusAttention");
                    field.Focus();
                    return;
                }
                Finish(() => _ = RegisterFrom(slot, () => new DataObject(DataFormats.UnicodeText, address)));
            }
            var submit = Command("웹사이트 추가", "Submit", Submit, false);
            submit.MinHeight = 44;
            submit.SetResourceReference(BackgroundProperty, "DeckLauncherSelected");
            field.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                e.Handled = true;
                if (!e.IsRepeat) Submit();
            };
            body.Children.Add(field);
            body.Children.Add(tip);
            var confirm = new UniformGrid { Columns = 2 };
            confirm.Children.Add(Command("‹  뒤로", "Back", () =>
            {
                body.Children.Remove(confirm);
                body.Children.Remove(field);
                body.Children.Remove(tip);
                title.Text = $"{slot + 1}번 키에 추가";
                actions.Visibility = Visibility.Visible;
                actions.Children[1].Focus();
            }, false));
            confirm.Children.Add(submit);
            body.Children.Add(confirm);
            field.Focus();
        }
        void FromFiles(string[] paths)
        {
            if (!CanRegisterAt(at)) return;
            _ = RegisterFrom(slot, () => new DataObject(DataFormats.FileDrop, paths), GeuttunDeckBatchKind.Registration);
        }
        void Browse(string type)
        {
            try
            {
                if (type == "folder")
                {
                    var picker = new OpenFolderDialog { Title = "폴더 선택", Multiselect = true };
                    if (picker.ShowDialog(owner) == true) FromFiles(picker.FolderNames);
                    return;
                }
                var files = new OpenFileDialog { Title = type == "app" ? "앱 또는 바로가기 선택" : "파일 선택",
                    Multiselect = true, DereferenceLinks = false, CheckFileExists = true,
                    Filter = type == "app" ? "프로그램과 바로가기|*.exe;*.lnk" : "모든 파일|*.*" };
                if (files.ShowDialog(owner) == true) FromFiles(files.FileNames);
            }
            catch (Exception ex) when (RegistrationError(ex)) { if (SameRegistration(at)) Say("! " + ErrorText(ex), true); }
        }
        if (droppedImage == null)
        {
            Tile("프로그램", "App", "\uE71D", () => Browse("app"));
            Tile("웹사이트", "Web", "\uE774", ShowAddress, false);
            Tile("파일", "File", "\uE8A5", () => Browse("file"));
            Tile("폴더", "Folder", "\uE8B7", () => Browse("folder"));
            Tile("이미지", "Image", "\uEB9F", () => LinkShelf(at, true));
            Tile("고정 문구", "Phrase", "\uE718", () => LinkShelf(at, false));
            Tile("붙여넣기", "Paste", "\uE77F", () => _ = RegisterFrom(slot, readClipboard));
            Tile("상세 설정", "Editor", "\uE713", () => EditSlot(slot, focusSearch: true));
        }
        else
        {
            Tile("이미지 복사 키", "Import", "\uEB9F", () => LinkShelf(at, true, droppedImage));
            Tile("파일 열기 키", "OpenFile", "\uE8A5", () => FromFiles([droppedImage]));
            var hint = new TextBlock { Text = "복사 키는 이 PC의 이미지 보관함에 한 장을 저장합니다.",
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new(5) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            body.Children.Add(hint);
        }
        surface.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; popup.IsOpen = false; anchor.Focus(); }
            else if (actions.IsVisible && droppedImage == null && Keyboard.Modifiers == ModifierKeys.Control &&
                (e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key) == Key.V)
            {
                e.Handled = true;
                if (!e.IsRepeat) Finish(() => _ = RegisterFrom(slot, readClipboard));
            }
            else if (actions.IsVisible && e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (!e.IsRepeat) Finish(() => EditSlot(slot, focusSearch: true));
            }
        };
        void Close(object? sender, EventArgs args) => popup.IsOpen = false;
        owner.Deactivated += Close;
        popup.Closed += (_, _) =>
        {
            owner.Deactivated -= Close;
            if (QuickAdd == popup) QuickAdd = null;
        };
        popup.Opened += (_, _) => actions.Children[0].Focus();
        popup.IsOpen = true;
    }

    private void LinkShelf(RegisterAt at, bool images, string? path = null, GeuttunDeckKey? existing = null)
    {
        if (!CanRegisterAt(at, existing) || ShelfHost.Content is not GeuttunShelfPanel panel) return;
        OpenShelf(images);
        if (!ShelfOpen) return;
        panel.SelectForKey(at.Slot, (id, isImage) =>
        {
            ReturnToKeys();
            if (!CanRegisterAt(at, existing))
            {
                Say("! 배치가 바뀌어 연결하지 않았어요. 키를 다시 선택해 주세요.", true);
                return;
            }
            if (existing != null)
            {
                var replacement = existing with { Target = id.ToString("N") };
                if (replacement == existing) Say("이미 같은 항목에 연결되어 있어요.");
                else if (CommitSlotChanges(at, [new(at.Slot, existing, replacement)], false, "보관함 다시 연결"))
                {
                    ShowLayoutNotice($"{at.Slot + 1}번 키를 다시 연결했어요");
                    buttons[at.Slot].Focus();
                }
                return;
            }
            var title = (isImage ? "이미지 " : "문구 ") + (at.Slot + 1);
            var key = new GeuttunDeckKey(title, GeuttunDeckActions.Shelf, id.ToString("N"),
                isImage ? "#275D6A" : "#554478", isImage ? "grid" : "note");
            if (OfferRegistration(at, [new(at.Slot, null, key)])) buttons[at.Slot].Focus();
        }, path);
    }

    private bool OfferDroppedPicture(int slot, IDataObject data)
    {
        if (editing || Page == null || Page.Keys.ContainsKey(slot) || IsBackSlot(slot) ||
            !data.GetDataPresent(DataFormats.FileDrop, false) ||
            data.GetData(DataFormats.FileDrop, false) is not string[] { Length: 1 } files ||
            Path.GetExtension(files[0]).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp")) return false;
        var at = RegistrationAt(slot, GeuttunDeckBatchKind.Registration);
        var path = files[0];
        Dispatcher.InvokeAsync(() => { if (CanRegisterAt(at)) ShowQuickAdd(slot, path); });
        return true;
    }
}

internal sealed partial class QuickLauncherView
{
    internal static LauncherGroup? MatchingButton(LauncherState snapshot, LauncherItem item) =>
        snapshot.Groups.FirstOrDefault(group => group.Workspace == null && group.Items.Count == 1 &&
            QuickLauncherStore.SameTarget(group.Items[0], item));

    internal static int DestinationFor(LauncherState snapshot, LauncherItem item)
    {
        var duplicate = MatchingButton(snapshot, item);
        if (duplicate != null) throw new ArgumentException($"그뚠런처 {duplicate.Slot + 1}번에 이미 있어요.");
        int slot = Enumerable.Range(0, QuickLauncherStore.MaxGroups).FirstOrDefault(
            n => snapshot.Groups.All(g => g.Slot != n), -1);
        if (slot < 0) throw new ArgumentException("그뚠런처에 빈칸이 없어요. 한 칸을 비우고 다시 추가해 주세요.");
        return slot;
    }

    internal async Task<string> AddDeckShortcut(string path, LauncherItem item, Func<bool> currentKey)
    {
        if (!string.Equals(store.FilePath, path, StringComparison.OrdinalIgnoreCase) || Position() is not { } at ||
            state == null || ManagerWindow != null || editingLayout || dockFolded || !currentKey())
            throw new ArgumentException("런처를 펼치고 편집을 마친 뒤 다시 추가해 주세요.");
        var slot = DestinationFor(state, item);
        await Register(at, null, [new GeuttunDeckDropData.Entry(item.Action != "web", item.Target)],
            emptySlot: slot, directSlot: true, copied: [item], sourceCurrent: currentKey);
        if (state?.Groups.Any(g => g.Slot == slot && g.Items.Count == 1 && QuickLauncherStore.SameTarget(g.Items[0], item)) != true)
            throw new ArgumentException("추가하지 못했어요. 런처의 안내를 확인해 주세요.");
        return $"그뚠런처 {slot + 1}번에 추가했어요.";
    }
}
