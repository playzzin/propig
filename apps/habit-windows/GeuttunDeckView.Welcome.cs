using System.Windows;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    internal void DismissDeckWelcome() => changeWidgetOptions?.Invoke(options => options with
    {
        Deck = (options.Deck ?? new DeckAppearance()) with { HideWelcome = true }
    });
}

internal sealed partial class GeuttunDeckView
{
    private bool welcomeDismissed, shortcutsVisible;

    private void ConfigureWelcome()
    {
        WelcomeLink.Click += (_, _) =>
        {
            if (!Welcome.IsVisible || !current() || editing || launching || RegistrationInProgress ||
                Page == null || FirstFreeSlot() is not (>= 0 and var slot)) return;
            shortcutsVisible = false;
            EditSlot(slot);
            if (IsInspectorSlot(slot)) inspector?.Form.QuickAdd("web");
        };
        WelcomeClose.Click += (_, _) =>
        {
            if (!Welcome.IsVisible || !current()) return;
            if (!shortcutsVisible || ShowStarter)
            {
                welcomeDismissed = true;
                host?.DismissDeckWelcome();
            }
            shortcutsVisible = false;
            FitWelcome();
            if (sideTools) PaintScreenButtons();
            if (FirstFreeSlot() is >= 0 and var slot) buttons[slot].Focus();
        };
    }

    private bool HandleWelcomeKey(KeyEventArgs e)
    {
        if (editing || state == null || InWidgetSettings || Keyboard.Modifiers != ModifierKeys.None ||
            e.Key != Key.F1 && !(e.Key == Key.Escape && shortcutsVisible)) return false;
        e.Handled = true;
        if (e.IsRepeat) return true;
        shortcutsVisible = !shortcutsVisible;
        FitWelcome();
        if (sideTools) PaintScreenButtons();
        return true;
    }

    private bool ShowStarter => !welcomeDismissed && !appearance.HideWelcome && !appearance.Classic && !Gathered &&
            ActualWidth >= 540 && ActualHeight >= 420 && host?.IsDeckFullscreen != true &&
            Page is { Id: "home", Background: null, IsGroup: false } home &&
            home.Unavailable == 0 && state?.Profiles?.Count == 1 && state.Pages.Count <= 2 &&
            home.Keys.All(p => p is { Key: 0, Value: { Action: "widget", Target: "quick-launcher" } } ||
                p is { Key: 31, Value.Action: "next-page" });

    private void FitWelcome()
    {
        if (editing || state == null || InWidgetSettings) shortcutsVisible = false;
        bool visible = !editing && !InWidgetSettings && (shortcutsVisible || ShowStarter);
        Welcome.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        bool compact = ActualWidth < 540;
        WelcomeFace.Visibility = !compact && host?.ShowHeaderCharacter != false ? Visibility.Visible : Visibility.Collapsed;
        if (WelcomeFace.Visibility == Visibility.Visible) WelcomeFace.Source ??= QuickLauncherCompanion.Portrait("geuttun-wave");
        bool shortGuide = sideTools && shortcutsVisible;
        WelcomeTitle.Visibility = shortGuide && ActualHeight < 274 ? Visibility.Collapsed : Visibility.Visible;
        if (shortGuide)
        {
            WelcomeTitle.Text = "F2 편집    Ctrl+K 찾기";
            WelcomeHint.Text = WelcomeTitle.Visibility == Visibility.Visible
                ? "Ctrl+C 복사    Ctrl+V 붙여넣기\nCtrl+Z 실행 취소    Ctrl+Y 다시 실행"
                : "F2 편집   Ctrl+C 복사   Ctrl+V 붙여넣기\nCtrl+K 찾기   Ctrl+Z/Y 실행 취소·다시 실행";
        }
        else
        {
            WelcomeTitle.Text = shortcutsVisible ? "키 사용법" : "자주 쓰는 앱을 한곳에 모아 보세요";
            WelcomeHint.Text = shortcutsVisible
                ? "F2  편집     Ctrl+C / V  복사 · 붙여넣기     Ctrl+Z / Y  실행 취소 · 다시 실행     Ctrl+K  찾기"
                : ActualWidth >= 680 ? "앱이나 파일을 빈칸에 끌어 놓으세요. 키 사용법은 F1로 볼 수 있어요."
                : "앱이나 파일을 빈칸에 끌어 놓으세요.";
        }
        WelcomeLink.Visibility = !compact && FirstFreeSlot() >= 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
