using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const string BackCaption = "‹ 뒤로";

    private bool IsBackSlot(int slot) => slot == GeuttunDeckStore.GroupBackSlot && Page?.IsGroup == true;
    private bool CanGroupSelection => Page is { IsGroup: false } page && HasMultiSelection &&
        selectedSlots.Count(page.Keys.ContainsKey) > 1 && selectedSlots.All(slot => page.Keys.GetValueOrDefault(slot)?.Action != "group");

    private void CreateGroupAt(int slot) => CreateGroup([slot]);
    private void CreateSelectionGroup()
    {
        if (CanGroupSelection) CreateGroup([.. selectedSlots]);
    }

    private void CreateGroup(int[] slots, int? anchor = null)
    {
        if (!CanPlaceCatalogAction() || !FlushInspectorEdit() || Page is not { IsGroup: false } page || state == null) return;
        var expected = slots.ToDictionary(slot => slot, slot => page.Keys.GetValueOrDefault(slot));
        var slot = anchor ?? slots.Min();
        WithFeedback(() =>
        {
            state = store.CreateGroup(store.ActiveProfile(state), page.Id, expected, anchor);
            SetKeySelection([slot], slot, slot);
            Display();
            ShowLayoutNotice("키 폴더를 만들었어요");
        });
    }

    private bool OpenSelectedGroup(int slot)
    {
        if (!current() || Page is not { IsGroup: false } displayedPage || displayedPage.Keys.GetValueOrDefault(slot)?.Action != "group" ||
            !FlushInspectorEdit() || state == null || Page is not { IsGroup: false } page || page.Id != displayedPage.Id ||
            page.Keys.GetValueOrDefault(slot) is not { Action: "group" } key) return false;
        ChangeGroup(() => store.OpenGroup(store.ActiveProfile(state), page.Id, slot, key));
        return Page?.Id == key.Target;
    }

    private bool LeaveCurrentGroup()
    {
        if (!current() || state == null || Page is not { IsGroup: true } page || !FlushInspectorEdit()) return false;
        var slot = GeuttunDeckStore.GroupOwner(state, page.Id)?.Slot;
        ChangeGroup(() => store.LeaveGroup(store.ActiveProfile(state), page.Id));
        if (Page?.Id == page.Id) return false;
        if (slot is { } original) buttons[original < buttons.Count ? original : 0].Focus();
        return true;
    }

    private void ChangeGroup(Func<GeuttunDeckState> change)
    {
        WithFeedback(() =>
        {
            state = change();
            moving = null;
            CloseInspector();
            ResetKeySelection();
            Display();
            Say("");
        });
    }

    private void PaintGroupLocation()
    {
        var owner = state != null && Page is { IsGroup: true } page ? GeuttunDeckStore.GroupOwner(state, page.Id) : null;
        GroupLocation.Visibility = owner != null ? Visibility.Visible : Visibility.Collapsed;
        if (owner is not { } location) return;
        GroupParent.Content = location.Page.Name;
        GroupParent.ToolTip = location.Page.Name;
        GroupLocationName.Text = "› " + location.Key.Title;
        GroupLocationName.ToolTip = location.Key.Title;
    }

    private static string? RemovedGroupsNotice(GeuttunDeckState? before, GeuttunDeckState? after)
    {
        if (before == null || after == null) return null;
        var remaining = after.Pages.Select(page => page.Id).ToHashSet(StringComparer.Ordinal);
        var removed = before.Pages.Where(page => page.IsGroup && !remaining.Contains(page.Id)).ToArray();
        return removed.Length == 0 ? null : $"키 폴더 안 키 {removed.Sum(page => page.Keys.Count)}개도 함께 지워져요";
    }

    private GeuttunDeckGroup? GroupSettings(GeuttunDeckKey? key) => key is { Action: "group" }
        ? state?.Pages.FirstOrDefault(candidate => candidate.Id == key.Target)?.Group : null;

    private GeuttunDeckEditor.GroupEditor GroupOptions(string profile, GeuttunDeckPage page, int index, GeuttunDeckKey? key)
    {
        if (key is not { Action: "group" }) return new(page.IsGroup ? null : () => CreateGroupAt(index), null, true, null);
        return new(null, () => OpenSelectedGroup(index), GroupSettings(key)?.KeepOpen != true, close =>
        {
            if (!FlushInspectorEdit() || Page?.Keys.GetValueOrDefault(index) is not { Action: "group" } currentKey ||
                currentKey.Target != key.Target) return;
            WithFeedback(() =>
            {
                state = store.SetGroupKeepOpen(profile, page.Id, index, currentKey, keepOpen: !close);
                if (inspector is { } selected) inspector = selected with { GroupKeepOpen = !close };
                Display();
                ShowLayoutNotice("키 폴더 설정을 바꿨어요");
            });
        });
    }

    private FrameworkElement? AutomaticGroupImage(GeuttunDeckKey key, Brush? ink)
    {
        if (key.Action != "group" ||
            state?.Pages.FirstOrDefault(page => page.Id == key.Target) is not { Group.CustomIcon: false } group ||
            group.Keys.Count == 0) return null;
        var preview = new UniformGrid { Rows = 2, Columns = 2, Width = 36, Height = 36 };
        AutomationProperties.SetAutomationId(preview, "XLGroupPreview");
        foreach (var child in group.Keys.OrderBy(pair => pair.Key).Take(4).Select(pair => pair.Value))
        {
            var artwork = GeuttunDeckArtwork.Preview(child.Image);
            FrameworkElement image = artwork != null
                ? new Image { Source = artwork, Stretch = Stretch.Uniform }
                : GeuttunDeckEditor.Graphic(child.Icon, 14, ink);
            if (child.Image != null && artwork == null)
            {
                preview.ToolTip = GeuttunDeckArtwork.MissingArtworkHint;
                AutomationProperties.SetHelpText(preview, GeuttunDeckArtwork.MissingArtworkHint);
            }
            var box = new Viewbox { Child = image, Width = 16, Height = 16 };
            if (WebLinkLogos.Automatic(child))
                WebLogos?.Bind(box, child.Target, 16, logo => box.Child = logo);
            preview.Children.Add(box);
        }
        return preview;
    }

    private bool CloseGroupAfterRun(GeuttunDeckState latest, PressSource source)
    {
        if (source.Trial || editing || latest.ActivePageId != source.Page ||
            latest.Pages.FirstOrDefault(page => page.Id == source.Page)?.Group is not { KeepOpen: false }) return false;
        state = store.LeaveGroup(source.Profile, source.Page);
        Display();
        return true;
    }
}
