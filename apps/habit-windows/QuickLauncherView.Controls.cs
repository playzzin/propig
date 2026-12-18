using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private sealed class GroupCard : Border
    {
        internal bool IsDock { get; init; }
        internal bool RenamePending { get; set; }
        internal Border? BeforeGuide { get; set; }
        internal Border? AfterGuide { get; set; }
        protected override AutomationPeer OnCreateAutomationPeer() => new GroupPeer(this);

        private sealed class GroupPeer(GroupCard owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
            protected override string GetClassNameCore() => "QuickLauncherGroup";
            protected override bool IsControlElementCore() => true;
            protected override bool IsContentElementCore() => true;
        }
    }

    private static TextBlock Label(string value, double size = 12, string brush = "HabitText")
    {
        var text = new TextBlock { Text = value, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return text;
    }

    private static Button Command(string caption, string id, string name, Action click, bool primary = false)
    {
        var button = Identify(new Button { Content = caption, Padding = new Thickness(7, 3, 7, 3),
            MinHeight = 34, ToolTip = name }, id, name);
        button.SetResourceReference(StyleProperty, primary ? "HabitPrimaryButton" : "WidgetManagerButton");
        button.Click += (_, _) => click();
        return button;
    }

    private static Border Surface(UIElement child, string fill)
    {
        var border = new Border { Child = child, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, fill);
        border.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
        return border;
    }

    private static Border Icon(string glyph, bool small = false)
    {
        var icon = Label(glyph, small ? 13 : 17, "HabitMint");
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Child = icon, Width = small ? 25 : 33, Height = small ? 25 : 33,
            CornerRadius = new CornerRadius(small ? 6 : 8), VerticalAlignment = VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushAccentSoft");
        return tile;
    }

    private Button MakeDropZone()
    {
        var button = Command("", "QuickLauncherDrop", "파일이나 링크를 놓아 새 바로가기 만들기", () =>
        {
            if (Position() is { } at) ShowInput(at, null);
        });
        button.AllowDrop = true;
        button.MinHeight = 62;
        button.SetResourceReference(BackgroundProperty, "GeuttunBrushAccentSoft");
        button.SetResourceReference(BorderBrushProperty, "GeuttunBrushAccentBorder");
        var block = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
        var title = Label("파일이나 링크를 놓으세요", 14);
        title.FontWeight = FontWeights.SemiBold;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        dropHint.Text = "여러 항목은 실행 그룹 하나로 열립니다.";
        dropHint.FontSize = 11;
        dropHint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        dropHint.HorizontalAlignment = HorizontalAlignment.Center;
        dropHint.TextWrapping = TextWrapping.Wrap;
        dropHint.TextAlignment = TextAlignment.Center;
        Identify(dropHint, "QuickLauncherDropHint", dropHint.Text);
        block.Children.Add(title);
        block.Children.Add(dropHint);
        button.Content = block;
        AutomationProperties.SetHelpText(button, "파일·폴더·웹 주소를 놓거나 Ctrl+V로 붙여넣습니다. 누르면 직접 등록할 수 있습니다.");
        WireDrop(button, null);
        return button;
    }

    private UIElement MakeHeading()
    {
        var add = Command("+ 추가", "QuickLauncherAdd", "새 바로가기 추가 (Ctrl+N)", () =>
        {
            if (Position() is { } at) ShowInput(at, null);
        });
        var bar = new DockPanel { Margin = compact ? new Thickness(12, 9, 45, 0) : new Thickness(1, 9, 1, 5) };
        DockPanel.SetDock(add, Dock.Right);
        add.MinHeight = 35;
        bar.Children.Add(add);
        selectBatch = Command("선택", "QuickLauncherSelectBatch", "바로가기 여러 개를 선택해 옮기거나 복사하기", () =>
        {
            if (Position() is { } at) ChooseBatch(at);
        });
        selectBatch.Margin = new Thickness(0, 0, 4, 0);
        selectBatch.MinHeight = 35;
        DockPanel.SetDock(selectBatch, Dock.Right);
        bar.Children.Add(selectBatch);
        var label = Label("내 바로가기", 14);
        label.FontWeight = FontWeights.SemiBold;
        DockPanel.SetDock(label, Dock.Left);
        bar.Children.Add(label);
        count.Margin = new Thickness(6, 0, 4, 0);
        count.FontSize = 11;
        count.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        bar.Children.Add(count);
        return bar;
    }

    private void RenderGroups()
    {
        sheetHistory.Content = null;
        groupHeading = null;
        if (ManagerWindow != null && formFrame.Visibility != Visibility.Visible)
            sheetHeader.Child = sheetGroup == null ? catalogHeading : null;
        if (editTip != state?.SourceProof) ForgetEdits();
        if (compact) RenderDock();
        groupButtons.Clear();
        groups.Children.Clear();
        if (compact && ManagerWindow == null) return;
        count.Text = state == null ? "" : state.Groups.Count.ToString();
        selectBatch.Visibility = state?.Groups.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(count, state == null ? "" : $"저장한 바로가기 {state.Groups.Count}개");
        if (state == null)
        {
            groups.Children.Add(Command("다시 불러오기", "QuickLauncherReload", "저장된 바로가기 다시 불러오기",
                () => { if (Live && !busy) Reload(); }));
            groups.Children.Add(Command("백업 확인", "QuickLauncherRecover", "자동 백업에서 복구", RecoverGroups));
            return;
        }
        expanded.RemoveWhere(id => state.Groups.All(g => g.Id != id));
        if (state.Groups.Count == 0)
        {
            if (sheetGroup != null) { sheetGroup = null; LayoutSheet(); }
            var empty = Label("첫 바로가기를 만들어 보세요.\n파일을 끌어 놓거나 주소를 복사해 Ctrl+V를 누르세요.", 12, "HabitMuted");
            empty.TextWrapping = TextWrapping.Wrap;
            empty.TextAlignment = TextAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(3, 15, 3, 18);
            groups.Children.Add(Identify(empty, "QuickLauncherEmpty", empty.Text));
            return;
        }
        var at = VisibleStamp();
        if (compact && sheetGroup != null)
        {
            var group = state.Groups.FirstOrDefault(g => g.Id == sheetGroup);
            if (group != null) { groups.Children.Add(FocusedGroup(at, group)); return; }
            sheetGroup = null;
            LayoutSheet();
        }
        foreach (var group in state.Groups) groups.Children.Add(MakeCard(at, group));
    }

    private GroupCard MakeCard(At at, LauncherGroup group)
    {
        var card = Identify(new GroupCard { Tag = group.Id, AllowDrop = true, CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(3) },
            "QuickLauncherGroup-" + group.Id, group.Name);
        card.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceRaised");
        card.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
        var rows = new StackPanel();
        card.Child = rows;
        var row = new Grid();
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        rows.Children.Add(row);
        string summary = group.Items.Count switch
        {
            0 => "여기에 파일이나 링크를 추가하세요.",
            1 => group.Items[0].Target,
            _ => string.Join(" · ", group.Items.Select(x => x.Title))
        };
        var run = Command("", "QuickLauncherRun-" + group.Id, group.Name + (group.Items.Count == 0 ? " 항목 추가" : " 열기"), () =>
        {
            if (group.Items.Count == 0) ShowInput(at, group.Id);
            else _ = Run(at, group.Id, null);
        });
        run.Height = 49;
        run.BorderThickness = new Thickness(0);
        run.Background = Brushes.Transparent;
        run.ToolTip = group.Items.Count == 0 ? summary : $"{group.Name} · {group.Items.Count}개 열기\n{summary}\n" + LauncherGroupChoice.ReuseHint;
        AutomationProperties.SetHelpText(run, group.Items.Count == 0 ? summary : $"{group.Items.Count}개 열기. 다른 그룹 위로 끌어 합칠 수 있습니다.");
        row.Children.Add(run);
        groupButtons[group.Id] = run;
        WireDrag(run, group.Id);

        var face = new DockPanel { Margin = new Thickness(4, 0, 4, 0), IsHitTestVisible = false };
        var icon = group.Items.Count == 1 ? ItemPicture(group.Items[0], 26) : Icon("\uE8FD");
        icon.Margin = new Thickness(2, 0, 7, 0);
        DockPanel.SetDock(icon, Dock.Left);
        face.Children.Add(icon);
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Label(group.Name, 13);
        name.FontWeight = FontWeights.SemiBold;
        details.Children.Add(name);
        details.Children.Add(Label(summary, 10.5, "HabitMuted"));
        face.Children.Add(details);
        row.Children.Add(face);
        bool open = expanded.Contains(group.Id);
        var members = Command($"{group.Items.Count} {(open ? "▴" : "▾")}", "QuickLauncherMembers-" + group.Id,
            $"{group.Name} 항목 {group.Items.Count}개 {(open ? "접기" : "보기")}", () =>
        {
            if (busy || !Valid(at)) return;
            if (!expanded.Add(group.Id)) expanded.Remove(group.Id);
            RenderGroups();
            if (groupButtons.TryGetValue(group.Id, out var primary) && primary.Parent is Grid replacement)
                replacement.Children.OfType<Button>().FirstOrDefault(b =>
                    AutomationProperties.GetAutomationId(b) == "QuickLauncherMembers-" + group.Id)?.Focus();
        });
        members.Margin = new Thickness(1, 0, 2, 0);
        members.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(members, 1);
        row.Children.Add(members);
        var options = MakeMenu(at, group);
        card.ContextMenu = options;
        Button? more = null;
        more = Command("⋯", "QuickLauncherMenu-" + group.Id, group.Name + " 더보기", () =>
        {
            if (busy || !Valid(at)) return;
            options.PlacementTarget = more;
            options.Placement = PlacementMode.Bottom;
            options.IsOpen = true;
        });
        more.VerticalAlignment = VerticalAlignment.Center;
        more.MinWidth = 26;
        Grid.SetColumn(more, 2);
        row.Children.Add(more);
        WireDrop(card, group.Id);
        if (open)
        {
            var line = new Border { Height = 1, Margin = new Thickness(4, 0, 4, 2) };
            line.SetResourceReference(Border.BackgroundProperty, "HabitLine");
            rows.Children.Add(line);
            for (int i = 0; i < group.Items.Count; i++) rows.Children.Add(MakeMember(at, group, i));
        }
        return card;
    }

    private Grid MakeMember(At at, LauncherGroup group, int index)
    {
        var item = group.Items[index];
        var row = new Grid { Margin = new Thickness(1, 2, 1, 2) };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var run = Command("", $"QuickLauncherMemberRun-{group.Id}-{index}", item.Title + " 열기", () => _ = Run(at, group.Id, index));
        run.MinHeight = 38;
        run.BorderThickness = new Thickness(0);
        run.Background = Brushes.Transparent;
        run.ToolTip = item.Target;
        AutomationProperties.SetHelpText(run, item.Target);
        row.Children.Add(run);
        var face = new DockPanel { IsHitTestVisible = false, Margin = new Thickness(3, 0, 4, 0) };
        var icon = ItemPicture(item, 19);
        icon.Margin = new Thickness(0, 0, 7, 0);
        DockPanel.SetDock(icon, Dock.Left);
        face.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Label(item.Title));
        var detail = item.Action switch
        {
            "app" => "앱", "folder" => "폴더", "file" => "파일",
            "web" when Uri.TryCreate(item.Target, UriKind.Absolute, out var url) =>
                string.Equals(url.Host, item.Title, StringComparison.OrdinalIgnoreCase) ? "웹 링크" : url.Host,
            _ => item.Target
        };
        text.Children.Add(Label(detail, 10.5, "HabitMuted"));
        face.Children.Add(text);
        row.Children.Add(face);
        var edit = Command("편집", $"QuickLauncherItemEdit-{group.Id}-{index}", item.Title + " 편집",
            () => EditMember(at, group, index));
        edit.Margin = new Thickness(2, 0, 3, 0);
        edit.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(edit, 1);
        row.Children.Add(edit);
        var remove = Command(group.Items.Count == 1 ? "비우기" : "제거", $"QuickLauncherMemberRemove-{group.Id}-{index}",
            item.Title + (group.Items.Count == 1 ? " · 칸 비우기 또는 빈 그룹 유지" : " · 이 항목만 제거"),
            () => ShowRemove(at, group, index));
        remove.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);
        return row;
    }

    private ContextMenu MakeMenu(At at, LauncherGroup group, bool focused = false)
    {
        var popup = new ContextMenu();
        popup.Opened += (_, _) => menu = popup;
        popup.Closed += (_, _) => { if (ReferenceEquals(menu, popup)) menu = null; };
        MenuItem Item(string name, Action click)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => { if (!busy && Valid(at)) click(); };
            return item;
        }
        var again = Item("실패한 항목만 다시 열기", () =>
        {
            if (retryGroup is {} retry) _ = Run(at,group.Id,null,retry);
        });
        again.Visibility = Visibility.Collapsed;
        popup.Opened += (_,_) => again.Visibility = retryGroup is {} retry && retry.At == at && retry.Group == group.Id
            ? Visibility.Visible : Visibility.Collapsed;
        popup.Items.Add(again);
        if (!focused)
        {
            popup.Items.Add(Item(group.Workspace == null ? "현재 창 배치 추가…" : "작업 환경 · 화면 변경…",
                () => _ = SaveWorkspace(at, group)));
            var details = Item("작업 결과 · 다시 시도…", () => WorkspaceDetails(at, group));
            popup.Items.Add(details);
            popup.Opened += (_, _) => details.Visibility = Valid(at) && LauncherWorkspaceSession.Find(store, state!, group) != null
                ? Visibility.Visible : Visibility.Collapsed;
            popup.Items.Add(Item("이 그룹에 항목 추가…", () => ShowInput(at, group.Id)));
            popup.Items.Add(Item("이름 변경…", () => ShowGroupName(at, group)));
        }
        var join = new MenuItem { Header = "다른 그룹에 합치기" };
        foreach (var other in state!.Groups.Where(g => g.Id != group.Id && group.Workspace == null && g.Workspace == null))
        {
            var dest = Item(other.Name, () => Merge(at, group.Id, other.Id));
            dest.ToolTip = $"‘{other.Name}’에 합치기";
            join.Items.Add(dest);
        }
        if (join.HasItems) popup.Items.Add(join);
        var ungroup = Identify(Item("그룹 풀기…", () => ConfirmUngroup(at, group)),
            "QuickLauncherUngroup-" + group.Id, group.Name + " 그룹 풀기");
        if (!focused && group.Items.Count >= 2 && group.Workspace == null) popup.Items.Add(ungroup);
        if (focused && group.Items.Count <= 1)
        {
            if (compact) DecorateLauncherMenu(popup);
            return popup;
        }
        if (join.HasItems || !focused) popup.Items.Add(new Separator());
        popup.Items.Add(Identify(Item("칸 비우기…", () => ShowRemove(at, group, null)),
            "QuickLauncherClearGroup-" + group.Id, group.Name + " 칸 비우기"));
        if (compact) DecorateLauncherMenu(popup);
        return popup;
    }

    private void Merge(At at, string from, string into)
    {
        var target = state?.Groups.FirstOrDefault(g => g.Id == into);
        if (target == null) return;
        expanded.Add(into);
        Save(at, () => store.Merge(at.Revision, from, into), $"‘{target.Name}’에 두 그룹을 합쳤습니다.", into);
    }

    private void BeginForm(string heading, string? groupId)
    {
        if (compact && ManagerWindow == null)
        {
            sheetGroup = null; standaloneForm = true; EnsureSheet();
        }
        CloseForm(false);
        formGroup = groupId;
        formFrame.Visibility = Visibility.Visible;
        var label = Label(heading, 13);
        label.TextWrapping = TextWrapping.Wrap;
        label.FontWeight = FontWeights.SemiBold;
        if (compact && ManagerWindow != null)
        {
            label.Margin = new(12, 10, 46, 0);
            label.MinHeight = 30;
            label.MaxHeight = 56;
            label.ToolTip = heading;
            sheetHeader.Child = label;
            LayoutSheet();
        }
        else form.Children.Add(label);
        scroll.ScrollToHome();
    }

    private void CloseForm(bool returnToParent = true)
    {
        sheetHistory.Content = null;
        var wasForm = formFrame.Visibility == Visibility.Visible;
        removalCancel = null;
        showingConfiguration = false;
        profileActionPending = false;
        profileDraftField = null;
        sheetHeader.Child = null;
        placementActions.Content = null;
        form.Children.Clear();
        StopImport();
        formFrame.Visibility = Visibility.Collapsed;
        input = null;
        formGroup = null;
        if (!compact) return;
        if (returnToParent && wasForm && standaloneForm && ManagerWindow != null) { ManagerWindow.Close(); return; }
        LayoutSheet();
    }

    private TextBox Field(string name, string text = "", bool multiline = false)
    {
        var field = Identify(new TextBox { Text = text, AcceptsReturn = multiline, MaxLength = multiline ? 32_780 : GeuttunDeckTargets.LabelLimit,
            MinHeight = multiline ? 43 : 30, MaxHeight = multiline ? 76 : 34, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0, 5, 0, 1) }, "QuickLauncherInput", name);
        field.SetResourceReference(BackgroundProperty, "GeuttunBrushSurface");
        field.SetResourceReference(ForegroundProperty, "HabitText");
        field.SetResourceReference(BorderBrushProperty, "HabitControlLine");
        field.SetResourceReference(TextBox.CaretBrushProperty, "HabitText");
        if (compact) field.SetResourceReference(StyleProperty, "QuickSheetField");
        field.GotKeyboardFocus += (_, _) => input = field;
        form.Children.Add(compact ? field : WidgetPresentation.WithInputFocusOutline(field));
        input = field;
        field.Focus();
        return field;
    }

    private WrapPanel FormActions()
    {
        var panel = new WrapPanel { Margin = new Thickness(-2, 6, -2, 0), HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Stretch };
        form.Children.Add(panel);
        return panel;
    }

    private static void AddTo(WrapPanel panel, Button button)
    {
        button.Margin = new Thickness(2);
        panel.Children.Add(button);
    }

    private Button AddCancel(WrapPanel panel)
    {
        var button = Command("취소", "QuickLauncherCancel", "취소", () =>
        {
            var target = formGroup;
            CloseForm();
            FocusGroup(target);
        });
        AddTo(panel, button);
        return button;
    }

    private void ShowInput(At at, string? groupId, int? emptySlot = null)
    {
        if (busy || !Valid(at)) return;
        var target = state!.Groups.FirstOrDefault(g => g.Id == groupId);
        BeginForm(target == null ? (emptySlot is {} slot ? $"{slot+1}번 칸에 바로가기 추가" : "새 바로가기") : $"‘{target.Name}’에 추가", groupId);
        var sources = new UniformGrid { Columns = 2, Margin = new(-3,1,-3,6) };
        form.Children.Add(sources);
        var heading = Label("웹 주소 또는 경로", 12, "HabitMuted");
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        form.Children.Add(heading);
        var field = Field("파일 경로 또는 웹 주소", multiline: true);
        field.ToolTip = "웹 주소나 이 PC의 파일·폴더 경로를 한 줄에 하나씩 입력하세요.";
        void Source(string label, string id, string glyph, string help, Action choose)
        {
            var b = Command(label, id, help, () =>
            {
                if (!busy && Valid(at) && form.IsAncestorOf(field)) choose();
            });
            sources.Children.Add(GeuttunQuickAdd.Tile(b, label, glyph, dock: compact));
        }
        Source("앱 · 파일", "QuickLauncherFiles", "\uE71D", "프로그램이나 파일 선택", () => Pick(at, groupId, false, field));
        bool webInput = false;
        Source("웹사이트", "QuickLauncherWeb", "\uE774", "웹 주소 입력", () =>
        {
            webInput = true;
            heading.Text = GeuttunQuickAdd.AddressHint(field.Text);
            field.Focus();
            field.SelectAll();
        });
        field.TextChanged += (_, _) =>
        {
            var value = field.Text.Trim();
            if (!value.Contains('\n') && (webInput ||
                GeuttunDeckDropTargets.Web(GeuttunQuickAdd.WebAddress(value)) != null))
                heading.Text = GeuttunQuickAdd.AddressHint(value);
            else heading.Text = "웹 주소 또는 경로";
        };
        Source("폴더", "QuickLauncherFolder", "\uE8B7", "폴더 선택", () => Pick(at, groupId, true, field));
        var nameLabel = Label("이름  ·  비워 두면 자동으로 지정", 12, "HabitMuted");
        nameLabel.Margin = new(0,7,0,0);
        form.Children.Add(nameLabel);
        var title = Field("이름을 비워 두면 자동으로 정합니다.");
        title.MaxHeight = title.MinHeight = 40;
        Source("붙여넣기", "QuickLauncherPasteHere", "\uE77F", "복사한 버튼·파일·링크 붙여넣기", () =>
        {
            if (emptySlot is {} destination && field.Text.Length == 0 && title.Text.Length == 0)
                Paste(at, null, destination, slotOnly: true);
            else { field.Focus(); field.Paste(); }
        });
        Identify(title, "QuickLauncherOptionalName", "바로가기 이름 (선택)");
        title.ToolTip = groupId == null ? "비워 두면 파일 이름 또는 웹 주소에서 가져옵니다." : "한 항목을 추가할 때 이름을 정할 수 있습니다.";
        var actions = FormActions();
        AddCancel(actions).MinWidth = 70;
        var save = Command("추가", "QuickLauncherSubmit", "입력한 항목 등록 (Ctrl+Enter)", Submit, true);
        save.MinWidth = 92;
        save.MinHeight = 42;
        AddTo(actions, save);
        if (groupId == null)
        {
            var more = new UniformGrid { Columns = 2, Margin = new(-2,6,-2,0) };
            form.Children.Add(more);
            more.Children.Add(Command("빈 그룹 만들기", "QuickLauncherNewGroup", "빈 실행 그룹 만들기", () => ShowGroupName(at, null, emptySlot)));
            more.Children.Add(Command("작업 환경 저장", "QuickLauncherWorkspaceHere", "열려 있는 창과 위치를 그룹으로 저장", () => _ = SaveWorkspace(at,null,emptySlot)));
            foreach (Button option in more.Children)
            {
                option.Margin = new(2);
                option.MinHeight = 40;
            }
        }
        void Submit()
        {
            if (busy || !Valid(at) || !form.IsAncestorOf(field)) return;
            var name = title.Text.Trim();
            if (name.Length > 0 && !GeuttunDeckTargets.ValidLabel(name))
            { Say("이름은 1~48자로 입력해 주세요.", true); title.Focus(); return; }
            try
            {
                var value = field.Text.Trim();
                if (!value.Contains('\n') && !value.Contains('\r') &&
                    GeuttunDeckDropTargets.Web(GeuttunQuickAdd.WebAddress(value)) is { } website)
                    value = website.AbsoluteUri;
                var entries = GeuttunDeckDropData.Capture(new DataObject(DataFormats.UnicodeText, value));
                if (groupId != null && entries.Length > 1 && name.Length > 0)
                { Say("그룹에 여러 항목을 추가할 때는 개별 이름을 비워 주세요.", true); return; }
                _ = Register(at, groupId, entries, chosenName: name.Length == 0 ? null : name, emptySlot: emptySlot);
            }
            catch (Exception error) when (Expected(error)) { Report(at, error); }
        }
        title.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (!e.IsRepeat) Submit(); } };
        field.Focus();
        field.PreviewKeyDown += (_, e) =>
        {
            if (webInput && Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Enter && !field.Text.Contains('\n'))
            {
                e.Handled = true;
                if (!e.IsRepeat) Submit();
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if ((e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key) == Key.V &&
                emptySlot is { } slot && field.Text.Length == 0 && title.Text.Length == 0)
            {
                e.Handled = !e.IsRepeat && form.IsAncestorOf(field) && PasteIntoBlank(at, slot);
                return;
            }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (!e.IsRepeat) Submit();
        };
    }

    private void Pick(At at, string? groupId, bool folder, TextBox? field = null)
    {
        if (busy || !Valid(at) || (ManagerWindow ?? Window.GetWindow(this)) is not { } owner) return;
        try
        {
            string[] paths;
            if (folder)
            {
                var dialog = new OpenFolderDialog { Title = "바로가기에 넣을 폴더 선택", Multiselect = true };
                if (dialog.ShowDialog(owner) != true) return;
                paths = dialog.FolderNames;
            }
            else
            {
                var dialog = new OpenFileDialog { Title = "바로가기에 넣을 파일 선택", Multiselect = true, DereferenceLinks = false };
                if (dialog.ShowDialog(owner) != true) return;
                paths = dialog.FileNames;
            }
            if (!Valid(at)) return;
            if (field != null && form.IsAncestorOf(field)) { field.Text = string.Join(Environment.NewLine, paths); field.Focus(); }
            else if (field == null) _ = Register(at, groupId, paths.Select(p => new GeuttunDeckDropData.Entry(true, p)).ToArray());
        }
        catch (Exception error) when (Expected(error)) { Report(at, error); }
    }

    private void ShowGroupName(At at, LauncherGroup? group, int? emptySlot = null)
    {
        if (busy || !Valid(at)) return;
        BeginForm(group == null ? "빈 실행 그룹 만들기" : "실행 그룹 이름 변경", group?.Id);
        var field = Field("실행 그룹 이름", group?.Name ?? "");
        field.SelectAll();
        void Submit()
        {
            if (group == null) Save(at, () => emptySlot is {} slot ? store.AddAt(at.Revision, slot, field.Text, []) : store.Add(at.Revision, null, field.Text, []), "빈 그룹을 만들었습니다.",showCreated:true);
            else Save(at, () => store.Rename(at.Revision, group.Id, field.Text), "실행 그룹 이름을 변경했습니다.", group.Id);
        }
        var actions = FormActions();
        AddTo(actions, Command("저장", "QuickLauncherSubmit", "실행 그룹 이름 저장", Submit, true));
        AddCancel(actions);
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Submit(); }
        };
    }

    private Button? removalCancel;

    private void ShowRemove(At at, LauncherGroup group, int? index)
    {
        if (busy || !Valid(at)) return;
        var all = index == null;
        var last = !all && group.Items.Count == 1;
        BeginForm(all ? $"‘{group.Name}’ 칸을 비울까요?" :
            last ? $"‘{group.Name}’ 마지막 항목을 지울까요?" :
            $"‘{group.Items[index!.Value].Title}’ 항목을 그룹에서 제거할까요?", group.Id);
        if (all || last)
        {
            var hint = Label("이 칸에 연결된 그뚠뎃 키가 있다면 연결도 끊겨요.\n원본 파일은 그대로 남아요. Ctrl+Z로 되돌릴 수 있어요.", 12, "HabitMuted");
            hint.TextWrapping = TextWrapping.Wrap;
            hint.TextTrimming = TextTrimming.None;
            form.Children.Add(hint);
        }
        var actions = FormActions();
        void Remove(bool clearSlot)
        {
            if (!form.Children.Contains(actions)) return;
            Save(at, () => store.Remove(at.Revision, group.Id, clearSlot ? null : index),
                clearSlot ? $"{group.Slot + 1}번 칸을 비웠어요" : last ? "빈 실행 그룹을 남겼습니다." : "그룹에서 항목을 제거했습니다.",
                clearSlot ? null : group.Id, cleared: clearSlot ? group : null);
        }
        if (all || last)
            AddTo(actions, Command("칸 비우기", all ? "QuickLauncherConfirm" : "QuickLauncherClearSlot",
                "실행 그룹을 삭제하고 칸 비우기", () => Remove(true)));
        if (!all)
            AddTo(actions, Command(last ? "빈 그룹 유지" : "항목 제거", "QuickLauncherConfirm",
                last ? "마지막 항목만 제거하고 빈 실행 그룹 유지" : "실행 그룹에서 이 항목만 제거", () => Remove(false)));
        removalCancel = AddCancel(actions);
        removalCancel.Focus();
    }
}
