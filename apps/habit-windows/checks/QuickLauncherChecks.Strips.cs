using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckCompactStrips(string root)
    {
        const string pet = "geuttun-basic";
        var observed = new List<string>();
        foreach (string mode in new[] { "vertical", "horizontal" })
        foreach (var (n, profiles, pages) in new[] { (1,false,false), (4,false,false), (7,false,false), (12,false,false),
                     (4,true,false), (4,false,true), (4,true,true) })
        {
            var store = new QuickLauncherStore(root, $"strip-{mode}-{n}-{profiles}-{pages}");
            var state = store.SetLayout(0, mode);
            state = store.SetButtonCount(state.Revision, n);
            var original = state.ActiveProfileId;
            string? second = null;
            if (pages)
                for (int i = 0; i <= n; i++) state = store.AddAt(state.Revision, i, $"Item {i}", [Web(DockUrl(i))]);
            if (profiles)
            {
                state = store.AddProfile(state.Revision, "Grid");
                second = state.ActiveProfileId;
                state = store.SetLayout(state.Revision, "square");
                state = store.SelectProfile(state.Revision, original);
            }
            var size = QuickLauncherArrangement.Desired(mode, n, pet, false, profiles, pages);
            var line = QuickLauncherArrangement.Create(mode, n);
            var axis = mode == "horizontal";
            var thickness = axis ? size.Height : size.Width;
            var railLength = axis ? size.Width : size.Height;
            var occupied = axis ? line.Size.Width : line.Size.Height;
            // Navigation can reuse the existing margins, but it must not change the
            // width or the saved length of any of the four compact frames.
            int priorChrome = profiles ? (pages ? 86 : 48) : (pages ? 80 : 42);
            Check(Math.Abs(railLength - occupied - priorChrome) < .01,
                $"{mode} with {n} slots changed its saved rail length.");
            Check(Math.Abs(thickness - 44) <= .5 && line.Slots.All(c => c.Bounds.Width is >= 32 and <= 36 && c.Bounds.Height is >= 32 and <= 36) &&
                railLength - occupied > 0 && railLength - occupied <= (profiles || pages ? 90 : 85) && (n != 4 || railLength <= (profiles && pages ? 232 : 235)) &&
                QuickLauncherSkins.Mascots.All(p => QuickLauncherArrangement.Desired(mode,n,p.Id,false,profiles,pages) == size &&
                    QuickLauncherArrangement.Desired(mode,n,p.Id,true,profiles,pages) == new Size(44,44)),
                $"{mode} with {n} slots fits its natural strip without a separate portrait cap.");
            var host = new ProPigWindow("Strip fixture", size.Width, size.Height, "그뚠 런처");
            using var view = new QuickLauncherView(store, () => true,
                _ => throw new InvalidOperationException("Navigation must not launch."), _ => throw new InvalidOperationException());
            host.UseLauncherDock(pet,mode,n);
            host.UseWidgetFrame();
            host.Content = view;
            void Fold(bool folded) { host.SetWidgetCollapsed(folded); view.SetDockFolded(folded); }
            view.ConfigureDock(Fold, () => { }, () => { }, () => { }, () => { }, _ => { }, extent: host.SetLauncherExtent);
            bool Fits(Size expected) => Math.Abs(host.ActualWidth - expected.Width) <= 1 && Math.Abs(host.ActualHeight - expected.Height) <= 1;
            try
            {
                host.Show();
                Until(() => Fits(size) && Locate<Canvas>(view, "QuickLauncherDockSlots")?.IsVisible == true);
                if (n == 4) observed.Add($"{mode} {(profiles ? (pages ? "both" : "profiles") : pages ? "pages" : "default")} {host.ActualWidth:0.#}x{host.ActualHeight:0.#} DIP");
                ButtonBase Usable(string id)
                {
                    var button = Find<ButtonBase>(view, id);
                    host.UpdateLayout();
                    var actual = button.TransformToAncestor(host).TransformBounds(new Rect(button.RenderSize));
                    Check(button.IsVisible && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)) &&
                        actual.Left >= -.6 && actual.Top >= -.6 && actual.Right <= host.ActualWidth + .6 && actual.Bottom <= host.ActualHeight + .6,
                        $"{id} stays inside the real {mode} window.");
                    if (button.IsEnabled)
                    {
                        var point = new Point(actual.X + actual.Width/2, actual.Y + actual.Height/2);
                        Check(ReferenceEquals(TargetButton(host, point), button), $"{id} is hittable at its rendered center.");
                        Check(button.Focusable && KeyboardNavigation.GetIsTabStop(button), $"{id} is a keyboard-accessible control.");
                    }
                    return button;
                }
                var profile = Usable("QuickLauncherProfileName");
                Check(Locate<ButtonBase>(view,"QuickLauncherDockMenu") == null && Locate<ButtonBase>(view,"QuickLauncherDrop") == null,
                    "Strips have no separate menu or addition cap.");
                for (int i = 0; i < n; i++)
                {
                    var slot = Usable(pages ? "QuickLauncherRun-" + state.Groups[i].Id : "QuickLauncherEmpty-" + (i+1));
                    var face = slot.TransformToAncestor(host).TransformBounds(new Rect(slot.RenderSize));
                    Check(face.Width is >= 32 and <= 36 && face.Height is >= 32 and <= 36, "The displayed icon remains a usable square target.");
                }
                foreach (var id in new[] { "QuickLauncherProfilePrevious", "QuickLauncherProfileNext", "QuickLauncherPagePrevious", "QuickLauncherPageNext" })
                {
                    bool needed = id.StartsWith("QuickLauncherProfile",StringComparison.Ordinal) ? profiles : pages;
                    Check((Locate<ButtonBase>(view,id)?.IsVisible == true) == needed, "Profile and page arrows only occupy space when useful.");
                    if (!needed) continue;
                    var control = Usable(id);
                    double edge = profiles ? 19 : 24;
                    Check(Math.Min(control.ActualWidth, control.ActualHeight) >= edge - .8,
                        $"{mode} {id} should use at least {edge} DIP of the existing frame.");
                    if (!control.IsEnabled) continue;
                    foreach (double share in new[] { .1, .9 })
                    {
                        var point = control.TranslatePoint(new Point(
                            control.ActualWidth * (axis ? share : .5),
                            control.ActualHeight * (axis ? .5 : share)), host);
                        Check(TargetButton(host, point) == control, $"{id} lost its outside hit area.");
                    }
                }
                if (pages)
                    GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view), $"launcher-strip-{mode}-{(profiles ? "multi" : "single")}.png");
                if (profiles && !axis)
                {
                    Rect Frame(string id)
                    {
                        var control = Usable(id);
                        return control.TransformToAncestor(host).TransformBounds(new Rect(control.RenderSize));
                    }
                    var face = Frame("QuickLauncherProfileName");
                    var left = Frame("QuickLauncherProfilePrevious");
                    var right = Frame("QuickLauncherProfileNext");
                    var first = Frame(pages ? "QuickLauncherRun-"+state.Groups[0].Id : "QuickLauncherEmpty-1");
                    Check(Math.Abs(face.Left+face.Width/2-host.ActualWidth/2) <= 1 &&
                        face.Bottom <= left.Top+.05 && Math.Abs(left.Top-right.Top) < .1 &&
                        left.Right < right.Left && Math.Max(left.Bottom,right.Bottom) <= first.Top+.05 &&
                        Math.Abs((left.Left+right.Right)/2-(face.Left+face.Width/2)) <= 1,
                        "The vertical dock centers the portrait first, then left/right arrows in one row, then its first launch button.");
                }
                var visibleTargets = new[] { "QuickLauncherProfileName", "QuickLauncherProfilePrevious",
                    "QuickLauncherProfileNext", "QuickLauncherPagePrevious", "QuickLauncherPageNext" }
                    .Concat(Enumerable.Range(0,n).Select(i => pages ? "QuickLauncherRun-"+state.Groups[i].Id : "QuickLauncherEmpty-"+(i+1)))
                    .Select(id=>Locate<ButtonBase>(view,id)).Where(b=>b?.IsVisible==true)
                    .Select(b=>b!.TransformToAncestor(host).TransformBounds(new Rect(b.RenderSize))).ToList();
                for (int i = 0; i < visibleTargets.Count; i++)
                for (int j = i + 1; j < visibleTargets.Count; j++)
                {
                    var common = Rect.Intersect(visibleTargets[i], visibleTargets[j]);
                    Check(common.IsEmpty || common.Width < .05 || common.Height < .05,
                        "Fractional-DPI rounding must not overlap the profile, page, menu or launch hit areas.");
                }
                if (pages)
                {
                    Click(profile);
                    Click(Find<ButtonBase>(Manager(view,"QuickLauncherCharacterAdd"),"QuickLauncherCharacterAdd"));
                    var editor = Manager(view, "QuickLauncherInput");
                    Check(Find<ButtonBase>(editor, "QuickLauncherSubmit").IsVisible, "A completely filled visible page still provides an add action.");
                    CloseManager(view);
                    Check(store.Read().Revision == state.Revision, "Opening the registration sheet never changes the saved list.");
                    Click(Usable("QuickLauncherPageNext"));
                    Until(() => Locate<ButtonBase>(view,"QuickLauncherRun-" + state.Groups[^1].Id)?.IsVisible == true);
                    Usable("QuickLauncherRun-" + state.Groups[^1].Id);
                    Click(Usable("QuickLauncherPagePrevious"));
                }
                if (profiles)
                {
                    Click(Usable("QuickLauncherProfileNext"));
                    Until(() => store.Read().ActiveProfileId == second && store.Read().Layout == "square" && host.ActualWidth > 48 && host.ActualHeight > 48);
                    Click(Usable("QuickLauncherProfilePrevious"));
                    Until(() => store.Read().ActiveProfileId == original && Fits(size));
                }
                else if (!pages && n == 4)
                {
                    var first = Usable("QuickLauncherEmpty-1");
                    first.Focus();
                    var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(first)!, Environment.TickCount,
                        axis ? Key.Right : Key.Down) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    first.RaiseEvent(key);
                    var next = Usable("QuickLauncherEmpty-2");
                    Check(key.Handled && (next.IsKeyboardFocused || next.IsFocused), "The arrow key focuses the next visual strip slot.");
                    Click(profile);
                    SwitchTab(Manager(view, "QuickLauncherConfigMascot-geuttun-basic"), "Buttons");
                    Manager(view, "QuickLauncherConfigLayout-" + mode);
                    CloseManager(view);
                    ChooseDockMenu(view, "QuickLauncherMenuFold");
                    Until(() => host.IsWidgetCollapsed && Fits(QuickLauncherArrangement.Desired(mode,n,pet,true)));
                    Click(Usable("QuickLauncherCharacter"));
                    Until(() => !host.IsWidgetCollapsed && Fits(size));
                }
            }
            finally { view.ManagerWindow?.Close(); host.Close(); }
        }
        Console.WriteLine("PASS compact native strip measurements (" + string.Join(", ", observed) + ").");
    }
}
