using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace ProPig.Habits;

internal static partial class GeuttunDeckEditor
{
    internal static string? LogicEditLabel(GeuttunDeckKey? before, GeuttunDeckKey? after)
    {
        if (after == null) return null;
        var title = after.Title.Trim();
        if (before?.Steps != after.Steps) return $"‘{title}’ 연속 동작 편집";
        if (before?.Hold != after.Hold || before?.Double != after.Double) return $"‘{title}’ 누르는 방법 편집";
        return null;
    }

    private sealed class ActionPicker
    {
        private readonly ComboBox widget, page, audio, media, profile;
        private ComboBox? linkedGroup;
        private readonly Func<IReadOnlyList<LauncherGroupChoice>>? launcherChoices;
        private IReadOnlyList<LauncherGroupChoice> availableGroups = [];
        private readonly TextBlock targetLabel;
        private readonly TextBlock targetHint;
        private readonly DockPanel targetPanel = new();
        private readonly TextBox address = Field("동작 대상", "", 2048, autoSave: true);
        private readonly Button browse;
        private readonly Action<string> browseTarget;
        private readonly Dictionary<string, string> addresses = [];
        private readonly GeuttunDeckStep initial;
        private readonly Func<string, string?> shortcutReferences;
        private GeuttunDeckShortcutField shortcut;
        private string lastAction = "";
        private string? targetContext;
        private bool updating;

        internal ComboBox Choice { get; }
        internal string KindId => Selection(Choice);
        private string SelectedTarget => KindId switch
        {
            "launcher-group" when linkedGroup != null => Selection(linkedGroup),
            "widget" => Selection(widget), "page" => Selection(page), "audio" => Selection(audio),
            GeuttunDeckActions.Media => Selection(media), GeuttunDeckActions.Profile => Selection(profile),
            "hotkey" => shortcut.Value, "group" => initial.Target,
            _ => Kind(KindId).TypedTarget ? address.Text.Trim() : ""
        };
        internal string Target => KindId == initial.Action &&
            (KindId == "widget" && WidgetEntry.CurrentId(initial.Target) == SelectedTarget ||
             KindId == "hotkey" && GeuttunDeckHotkey.Named(initial.Target)?.Name == SelectedTarget) ? initial.Target : SelectedTarget;

        internal string TargetName => KindId switch
        {
            "launcher-group" => availableGroups.FirstOrDefault(g => g.Target == Target)?.Name ?? "",
            "widget" => SelectedName(widget), "page" => SelectedName(page), "audio" => SelectedName(audio),
            GeuttunDeckActions.Media => SelectedName(media), GeuttunDeckActions.Profile => SelectedName(profile),
            _ => Target
        };

        internal GeuttunDeckStep Step => new(KindId, Target);
        internal GeuttunDeckStep? OptionalStep => KindId == "none" ? null : Step;
        internal Action<string>? SuggestTitle { get; set; }
        internal Action<GeuttunDeckKey>? SuggestArtwork { get; set; }
        internal event Action<TextBox?>? Changed;

        internal ActionPicker(Window owner, Panel panel, IReadOnlyList<GeuttunDeckPage> pages,
            string label, GeuttunDeckStep initial, TextBlock error, Style chip, bool step = false, string? targetContext = null,
            Func<string, string?>? shortcutReferences = null, Func<IReadOnlyList<LauncherGroupChoice>>? launcherChoices = null,
            IReadOnlyList<(string Id, string Name)>? profiles = null)
        {
            this.initial = initial;
            this.launcherChoices = launcherChoices;
            this.shortcutReferences = shortcutReferences ?? (_ => null);
            this.targetContext = targetContext;
            Choice = ActionChoices(label, initial.Action, step);
            panel.Children.Add(Choice);
            targetLabel = Label(panel, "위젯");
            panel.Children.Add(targetPanel);
            targetHint = Validation();
            panel.Children.Add(targetHint);
            ComboBox Targets(string name, IEnumerable<(string, string)> items, string? target = null) => Choices(name,
                items.Prepend(("", "대상 선택…")), target ?? initial.Target);
            widget = Targets("열 위젯", GeuttunDeckStore.WidgetTargets.Select(pair => (pair.Key, pair.Value)), WidgetEntry.CurrentId(initial.Target));
            page = Targets("이동할 페이지", pages.Select(p => (p.Id, p.Name)));
            audio = Targets("음소거 전환 대상", AudioTargets);
            media = Targets("재생·음량 항목", GeuttunDeckMedia.All.Select(item => (item.Id, item.Name)));
            var destinations = (profiles ?? []).ToList();
            // Keep a link to a deleted profile visible: saving another field must not erase it silently.
            if (initial is { Action: GeuttunDeckActions.Profile, Target.Length: > 0 } && destinations.All(p => p.Id != initial.Target))
                destinations.Insert(0, (initial.Target, "연결 끊김 · 다른 프로필을 선택하세요"));
            profile = Targets("전환할 프로필", destinations);
            shortcut = Shortcut(initial.Action == "hotkey" ? initial.Target : null);
            if (targetContext == null)
                foreach (var control in new FrameworkElement[] { widget, page, audio, media, profile, address })
                    AutomationProperties.SetLabeledBy(control, targetLabel);
            addresses[initial.Action] = initial.Target;

            browseTarget = kind =>
            {
                string path;
                if (kind == "folder")
                {
                    var picker = new OpenFolderDialog { Title = "열 폴더 선택" };
                    if (picker.ShowDialog(owner) != true) return;
                    path = picker.FolderName;
                }
                else
                {
                    var app = kind == "app";
                    var picker = new OpenFileDialog { Title = app ? "Windows 앱 또는 바로가기 선택" : "열 파일이나 링크 선택",
                        Filter = app ? "앱 · 바로가기|*.exe;*.lnk|모든 파일|*.*" : "모든 파일|*.*",
                        CheckFileExists = true, DereferenceLinks = false };
                    if (picker.ShowDialog(owner) != true) return;
                    path = picker.FileName;
                }
                TrySave(() =>
                {
                    var draft = kind == "reveal" && WindowsLaunchTarget.ResolveContainingFolder(path) != null
                        ? new GeuttunDeckKey(Path.GetFileName(path), "reveal", path, "#51412C", "folder")
                        : GeuttunDeckDropTargets.FromPath(path);
                    error.Text = "";
                    updating = true;
                    try
                    {
                        Choose(Choice, draft.Action);
                        address.Text = draft.Target;
                        SuggestTitle?.Invoke(draft.Title);
                        SuggestArtwork?.Invoke(draft);
                    }
                    finally { updating = false; }
                    NotifyChanged();
                }, error);
            };
            browse = Command("찾아보기…", () => browseTarget(KindId), secondaryStyle: chip);
            DockPanel.SetDock(browse, Dock.Right);
            ShowTarget();
            UpdateHint();
            Choice.SelectionChanged += (_, _) =>
            {
                bool record = !updating && lastAction != "hotkey" && KindId == "hotkey";
                ShowTarget();
                NotifyChanged();
                if (record) shortcut.BeginRecording(deferFocus: true);
            };
            widget.SelectionChanged += (_, _) => NotifyChanged();
            page.SelectionChanged += (_, _) => NotifyChanged();
            audio.SelectionChanged += (_, _) => NotifyChanged();
            media.SelectionChanged += (_, _) => NotifyChanged();
            profile.SelectionChanged += (_, _) => NotifyChanged();
            address.TextChanged += (_, _) => NotifyChanged(address);
        }

        private static string SelectedName(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Content as string ?? "";

        private GeuttunDeckShortcutField Shortcut(string? value) => new(value, (name, title) =>
        {
            if (name.Length != 0) SuggestTitle?.Invoke(title ?? name);
            NotifyChanged();
        }, shortcutReferences);

        private void NotifyChanged(TextBox? field = null)
        {
            if (updating) return;
            UpdateHint();
            Changed?.Invoke(field);
        }

        private void UpdateHint()
        {
            var hint = KindId == "hotkey" && GeuttunDeckHotkey.IsBlocked(initial.Target) && Target.Length == 0
                ? null : GeuttunDeckKeyLogic.TargetHint(KindId, Target);
            targetHint.Visibility = hint == null ? Visibility.Collapsed : Visibility.Visible;
            if (targetHint.Text != (hint ?? "")) ShowValidation(targetHint, hint ?? "");
        }

        private ComboBox LinkedGroups()
        {
            if (linkedGroup != null) return linkedGroup;
            var prompt = "실행 그룹 선택…";
            try { availableGroups = launcherChoices?.Invoke() ?? []; }
            catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
            { prompt = "런처 설정을 확인해 주세요."; }
            var choices = availableGroups.Select(g => (g.Target,g.Caption)).ToList();
            var selected = initial.Action == "launcher-group" ? initial.Target : "";
            if (selected != "" && !choices.Any(c => c.Target == selected))
                choices.Insert(0,(selected,"연결 끊김 · 다른 그룹을 선택하세요"));
            if (selected == "") choices.Insert(0,("",prompt));
            linkedGroup = Choices("연결할 실행 그룹",choices,selected);
            AutomationProperties.SetAutomationId(linkedGroup,"XLLauncherGroup");
            AutomationProperties.SetLabeledBy(linkedGroup,targetLabel);
            linkedGroup.SelectionChanged += (_,_) => NotifyChanged();
            linkedGroup.DropDownOpened += (_, _) =>
            {
                string previous = Selection(linkedGroup);
                bool wasUpdating = updating;
                updating = true;
                try
                {
                    availableGroups = launcherChoices?.Invoke() ?? [];
                    linkedGroup.Items.Clear();
                    if (!availableGroups.Any(c => c.Target == previous))
                        linkedGroup.Items.Add(new ComboBoxItem { Tag = previous, Content = previous == "" ?
                            "실행 그룹 선택…" : "연결 끊김 · 다른 그룹을 선택하세요" });
                    foreach (var c in availableGroups)
                        linkedGroup.Items.Add(new ComboBoxItem { Tag = c.Target, Content = c.Caption, ToolTip = c.Details });
                    Choose(linkedGroup, previous);
                }
                catch (Exception e) when (GeuttunDeckView.ExpectedError(e)) { linkedGroup.IsDropDownOpen = false; }
                finally { updating = wasUpdating; }
            };
            return linkedGroup;
        }

        private void ShowTarget()
        {
            if (Kind(lastAction).TypedTarget) addresses[lastAction] = address.Text;
            lastAction = KindId;
            targetPanel.Children.Clear();
            var caption = Kind(lastAction).TargetCaption;
            targetPanel.Visibility = targetLabel.Visibility = caption == null ? Visibility.Collapsed : Visibility.Visible;
            if (caption == null) return;

            FrameworkElement control = lastAction switch
            {
                "widget" => widget, "page" => page, "audio" => audio, "hotkey" => shortcut,
                GeuttunDeckActions.Media => media, GeuttunDeckActions.Profile => profile,
                GeuttunDeckActions.LauncherGroup => LinkedGroups(),
                _ => address
            };
            targetLabel.Text = caption;
            if (control == address)
            {
                var wasUpdating = updating;
                updating = true;
                address.Text = addresses.GetValueOrDefault(lastAction) ?? "";
                updating = wasUpdating;
                if (lastAction != "web") targetPanel.Children.Add(browse);
            }
            if (lastAction == "launcher-group" && linkedGroup != null)
            {
                var reconnect = Command("다른 그룹에 다시 연결", () => { linkedGroup.Focus(); linkedGroup.IsDropDownOpen = true; });
                AutomationProperties.SetAutomationId(reconnect, "XLReconnectGroup");
                DockPanel.SetDock(reconnect, Dock.Bottom);
                targetPanel.Children.Add(reconnect);
            }
            targetPanel.Children.Add(control);
            NameTarget(control);
        }

        internal void SetTargetContext(string context)
        {
            if (targetContext == context) return;
            targetContext = context;
            if (targetPanel.Children.Count > 0) NameTarget(targetPanel.Children[^1]);
        }

        private void NameTarget(UIElement control)
        {
            if (targetContext == null) return;
            var target = lastAction == "app" ? "앱" : targetLabel.Text;
            AutomationProperties.SetName(control, $"{targetContext} · {target}");
            if (control is GeuttunDeckShortcutField chords) chords.SetAutomationContext(targetContext);
        }

        internal void ApplyPick(Pick pick)
        {
            // A canceled picker must never replace the selected key with an empty action.
            if (pick.Quick && pick.Action is "app" or "file" or "folder") { browseTarget(pick.Action); return; }
            updating = true;
            try
            {
                if (pick.Target != null)
                {
                    if (pick.Action == "widget") Choose(widget, pick.Target);
                    else if (pick.Action == "page") Choose(page, pick.Target);
                    else if (pick.Action == "audio") Choose(audio, pick.Target);
                    else if (pick.Action == GeuttunDeckActions.Media) Choose(media, pick.Target);
                    else if (pick.Action == "hotkey") shortcut = Shortcut(pick.Target);
                    SuggestTitle?.Invoke(pick.Action == "audio" ? AudioKey(pick.Target).Title :
                        pick.Action == GeuttunDeckActions.Media ? GeuttunDeckMedia.Find(pick.Target)?.Title ?? pick.Name : pick.Name);
                }
                if (KindId == pick.Action) ShowTarget();
                else Choose(Choice, pick.Action);
            }
            finally { updating = false; }
            NotifyChanged();

            if (KindId == "widget" && pick.Quick) { widget.Focus(); widget.IsDropDownOpen = true; }
            else if (KindId == "launcher-group" && linkedGroup != null && pick.Quick)
            { linkedGroup.Focus(); linkedGroup.IsDropDownOpen = linkedGroup.Items.Count > 1; }
            else if (KindId == "hotkey" && pick.Target == null) shortcut.BeginRecording(deferFocus: true);
            else if (KindId == "hotkey") shortcut.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            else if (targetPanel.Children.OfType<FrameworkElement>().LastOrDefault() is { } target) target.Focus();
            else Choice.Focus();
        }

    }

    private sealed class SequenceFields
    {
        private sealed record Row(ActionPicker Picker, Slider Delay, StackPanel Panel, ListBoxItem Item, TextBlock Summary)
        {
            internal GeuttunDeckStep Step => Picker.Step with { Delay = (int)Math.Round(Delay.Value * 1000) };
        }

        private readonly List<Row> rows = [];
        private readonly StackPanel section = new() { Visibility = Visibility.Collapsed };
        private readonly ListBox review = new() { MaxHeight = 144 };
        private readonly ContentControl detail = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        private readonly Button add, up, down, remove;
        private readonly Window owner;
        private readonly TextBlock error;
        private readonly Style chip;
        private readonly IReadOnlyList<GeuttunDeckPage> pages;
        private readonly Func<string, string?>? shortcutReferences;
        private readonly TextBlock hint;

        internal event Action<TextBox?>? Changed;
        internal GeuttunDeckSteps Steps => new(rows.Select(row => row.Step));

        internal SequenceFields(Window owner, Panel parent, IReadOnlyList<GeuttunDeckPage> pages,
            GeuttunDeckSteps? steps, TextBlock error, Style chip, Func<string, string?>? shortcutReferences = null)
        {
            this.owner = owner;
            this.pages = pages;
            this.shortcutReferences = shortcutReferences;
            this.error = error;
            this.chip = chip;
            parent.Children.Add(section);
            Label(section, "실행 순서");
            AutomationProperties.SetName(review, "연속 동작 실행 순서");
            review.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushSurfaceSunken");
            review.SetResourceReference(Control.ForegroundProperty, "HabitText");
            review.SetResourceReference(Control.BorderBrushProperty, "HabitControlLine");
            ScrollViewer.SetHorizontalScrollBarVisibility(review, ScrollBarVisibility.Disabled);
            section.Children.Add(review);
            var commands = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            section.Children.Add(commands);
            add = Command("단계 추가", () => AddStep(new("none", ""), focus: true), secondaryStyle: chip);
            up = Command("위로", () => Move(-1), secondaryStyle: chip);
            down = Command("아래로", () => Move(1), secondaryStyle: chip);
            remove = Command("단계 삭제", Remove, secondaryStyle: chip);
            AutomationProperties.SetName(up, "선택한 단계를 위로 이동");
            AutomationProperties.SetName(down, "선택한 단계를 아래로 이동");
            AutomationProperties.SetName(remove, "선택한 단계 삭제");
            foreach (var command in new[] { add, up, down, remove }) commands.Children.Add(command);
            section.Children.Add(detail);
            hint = Validation();
            section.Children.Add(hint);
            review.SelectionChanged += (_, e) =>
            {
                if (e.OriginalSource == review) ShowSelection();
            };

            if (steps != null)
            {
                foreach (var step in steps) AddStep(step);
                review.SelectedIndex = 0;
            }
        }

        internal void Show(bool visible)
        {
            section.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible && rows.Count == 0) AddStep(new("none", ""));
        }

        internal void ShowHint(string? message)
        {
            hint.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            if (hint.Text != (message ?? "")) ShowValidation(hint, message ?? "");
        }

        private void AddStep(GeuttunDeckStep step, bool focus = false)
        {
            if (rows.Count >= GeuttunDeckSteps.MaxSteps) return;
            var panel = new StackPanel();
            var action = Label(panel, "단계 동작");
            var picker = new ActionPicker(owner, panel, pages, "단계 동작", step, error, chip,
                step: true, targetContext: $"{rows.Count + 1}단계", shortcutReferences: shortcutReferences);
            AutomationProperties.SetLabeledBy(picker.Choice, action);
            var wait = Label(panel, "");
            var delay = new Slider
            {
                Minimum = 0, Maximum = GeuttunDeckSteps.MaxDelay / 1000d, Value = step.Delay / 1000d,
                IsSnapToTickEnabled = true, TickFrequency = .1, SmallChange = .1, LargeChange = 1
            };
            AutomationProperties.SetName(delay, "실행 전 대기 시간(초)");
            panel.Children.Add(delay);
            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var item = new ListBoxItem { Content = summary, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var row = new Row(picker, delay, panel, item, summary);
            rows.Add(row);
            review.Items.Add(item);
            void Update(TextBox? field = null)
            {
                wait.Text = $"실행 전 대기 · {Seconds(row.Step)}초";
                UpdateSummary(row);
                Changed?.Invoke(field);
            }
            picker.Changed += Update;
            delay.ValueChanged += (_, _) => Update();
            review.SelectedItem = item;
            Update();
            if (focus)
            {
                review.ScrollIntoView(item);
                picker.Choice.Focus();
            }
        }

        private static string Seconds(GeuttunDeckStep step) =>
            (step.Delay / 1000m).ToString("0.0##", CultureInfo.CurrentCulture);

        private void UpdateSummary(Row row)
        {
            var step = row.Step;
            var kind = Kind(step.Action).Name;
            var target = StepName(step, pages);
            var description = step.Action == "none" || target == kind ? kind : $"{kind} · {target}";
            var number = rows.IndexOf(row) + 1;
            row.Picker.SetTargetContext($"{number}단계");
            row.Summary.Text = $"{number}. {description} · {Seconds(step)}초";
            row.Item.ToolTip = row.Summary.Text;
            AutomationProperties.SetName(row.Item, row.Summary.Text);
        }

        private void ShowSelection()
        {
            var selected = review.SelectedIndex;
            detail.Content = selected >= 0 ? rows[selected].Panel : null;
            add.IsEnabled = rows.Count < GeuttunDeckSteps.MaxSteps;
            up.IsEnabled = selected > 0;
            down.IsEnabled = selected >= 0 && selected + 1 < rows.Count;
            remove.IsEnabled = selected >= 0 && rows.Count > 1;
        }

        private void Move(int delta)
        {
            var from = review.SelectedIndex;
            var to = from + delta;
            if (from < 0 || to < 0 || to >= rows.Count) return;
            var row = rows[from];
            review.Items.RemoveAt(from);
            rows.RemoveAt(from);
            rows.Insert(to, row);
            review.Items.Insert(to, row.Item);
            review.SelectedItem = row.Item;
            ShowSelection();
            foreach (var entry in rows) UpdateSummary(entry);
            Changed?.Invoke(null);
            review.ScrollIntoView(row.Item);
            if (!(delta < 0 ? up : down).IsEnabled) row.Item.Focus();
        }

        private void Remove()
        {
            var index = review.SelectedIndex;
            if (index < 0 || rows.Count <= 1) return;
            review.Items.RemoveAt(index);
            rows.RemoveAt(index);
            review.SelectedIndex = Math.Min(index, rows.Count - 1);
            ShowSelection();
            foreach (var row in rows) UpdateSummary(row);
            Changed?.Invoke(null);
            if (!remove.IsEnabled) rows[review.SelectedIndex].Item.Focus();
        }
    }

}
