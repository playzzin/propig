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
            FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 7, 0) };
        icon.SetResourceReference(TextBlock.ForegroundProperty, dock ? "QrAccent" : "HabitMint");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center });
        button.Content = row;
        button.Padding = new(3);
        button.Margin = new(3);
        button.MinHeight = 44;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    internal static string WebAddress(string value)
    {
        var text = value.Trim();
        if (!text.Contains("://", StringComparison.Ordinal) && text.Contains('.') &&
            !text.Contains(':') && !text.Contains('\\') && !text.Any(char.IsWhiteSpace))
            text = "https://" + text;
        return text;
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

    private async Task SendToLauncher(RegisterAt at, GeuttunDeckKey key)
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
            string message;
            if (FindLauncher?.Invoke() is { } view)
                message = await view.AddDeckShortcut(linked.FilePath, item, valid);
            else
            {
                var before = linked.Read();
                int slot = QuickLauncherView.DestinationFor(before, item);
                if (!valid()) return;
                linked.AddAt(before.Revision, slot, null, [item]);
                message = $"그뚠런처 {slot + 1}번에 추가했어요.";
            }
            if (SameRegistrationLocation(at)) Say(message);
        }
        catch (Exception error) when (RegistrationError(error))
        {
            if (SameRegistrationLocation(at)) Say("! " + ErrorText(error), true);
        }
    }

    private bool Vacant(RegisterAt at) => SameRegistration(at) && !editing && !ShelfOpen &&
        !launching && !RegistrationInProgress && !editorDialogOpen && !IsBackSlot(at.Slot) &&
        at.Slot < buttons.Count && Page?.Keys.ContainsKey(at.Slot) == false;

    private void ShowQuickAdd(int slot, string? droppedImage = null)
    {
        if (state == null || Page == null || Window.GetWindow(this) is not { } owner) return;
        var at = RegistrationAt(slot, GeuttunDeckBatchKind.Registration);
        if (!Vacant(at)) return;
        if (QuickAdd != null) QuickAdd.IsOpen = false;
        var anchor = buttons[slot];
        var body = new StackPanel { Width = 304 };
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
        bool Valid() => QuickAdd == popup && popup.IsOpen && Vacant(at);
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
        var cancel = Command("취소", "Cancel", () => anchor.Focus());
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
            var tip = new TextBlock { Text = "웹 주소를 입력하면 이름과 로고를 자동으로 찾습니다.",
                TextWrapping = TextWrapping.Wrap, Margin = new(5,5,5,9), FontSize = 12 };
            tip.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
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
            body.Children.Add(submit);
            field.Focus();
        }
        void FromFiles(string[] paths)
        {
            if (!Vacant(at)) return;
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
            Tile("더 많은 기능", "Editor", "\uE713", () => EditSlot(slot, focusSearch: true));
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

    private void LinkShelf(RegisterAt at, bool images, string? path = null)
    {
        if (!Vacant(at) || ShelfHost.Content is not GeuttunShelfPanel panel) return;
        OpenShelf(images);
        if (!ShelfOpen) return;
        panel.SelectForKey(at.Slot, (id, isImage) =>
        {
            ReturnToKeys();
            if (!Vacant(at))
            {
                Say("! 배치가 바뀌어 키를 추가하지 않았어요. 빈칸을 다시 선택해 주세요.", true);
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
        Dispatcher.InvokeAsync(() => { if (Vacant(at)) ShowQuickAdd(slot, path); });
        return true;
    }
}

internal sealed partial class QuickLauncherView
{
    internal static int DestinationFor(LauncherState snapshot, LauncherItem item)
    {
        var duplicate = snapshot.Groups.FirstOrDefault(group => group.Items.Count == 1 &&
            group.Items[0].Action == item.Action && string.Equals(group.Items[0].Target, item.Target,
                item.Action == "web" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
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
        if (state?.Groups.Any(g => g.Slot == slot && g.Items.Count == 1 && g.Items[0].Target == item.Target) != true)
            throw new ArgumentException("추가하지 못했어요. 런처의 안내를 확인해 주세요.");
        return $"그뚠런처 {slot + 1}번에 추가했어요.";
    }
}
