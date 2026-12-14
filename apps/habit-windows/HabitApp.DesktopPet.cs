using System.IO;
using System.Text.Json;
using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private DesktopPet? desktopPet;
    private (Func<bool> Visible, Action Toggle)? DesktopPetControl => catalog.Compact
        ? (() => desktopPet?.IsVisible == true, ToggleDesktopPet) : null;

    private void ToggleDesktopPet()
    {
        if (exiting || !SessionRestored || !catalog.Compact) return;
        if (desktopPet is { } current)
        {
            current.Close();
            SavePetOption(settings => settings.ShowDesktopPet = false);
        }
        else
        {
            ShowDesktopPet();
            SavePetOption(settings => settings.ShowDesktopPet = true);
        }
    }

    private void SavePetOption(Action<Choices> change)
    {
        try { SaveChoices(change); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            MessageBox.Show("바탕화면 그뚠이를 이번 실행에만 변경했어요. 설정을 저장할 수 없습니다.",
                "바탕화면 그뚠이", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ShowDesktopPet()
    {
        if (desktopPet != null || exiting) return;
        var deck = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        var pose = savedLayout.Placement(deck.Id).Window.XlCharacter;
        var pet = new DesktopPet(choices.PetPosition, pose,
            anchor => SavePetOption(settings => settings.PetPosition = anchor), OpenFromPet,
            () => (groupHiddenWidgets.Count == 0 ? "그뚠이만 남기기" : "숨긴 창 다시 표시", GroupVisibilityAction().Enabled),
            ToggleWidgetVisibility, ToggleDesktopPet);
        desktopPet = pet;
        pet.Closed += (_, _) => { if (ReferenceEquals(desktopPet, pet)) desktopPet = null; };
        pet.Show();
    }

    private void OpenFromPet(WidgetEntry entry)
    {
        if (exiting || !SessionRestored || suspendingWidgets || applyingSavedLayout || ActiveCleanupPending() ||
            !catalog.CanOpen(entry, firebase.Uid)) return;
        FindOrOpen(entry);
        if (WidgetWindow(entry) is ProPigWindow window && window.IsWidgetCollapsed) window.SetWidgetCollapsed(false);
    }
}
