using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

internal sealed partial class GeuttunShelfPanel
{
    private void Fit()
    {
        Back.Content = pick != null ? "‹ 취소" : ActualWidth < 510 ? "‹ 키" : "‹  키 페이지";
        ImageTabLabel.Visibility = ClipTabLabel.Visibility = Show(ActualWidth >= 448 || (selecting && ActualWidth >= 376));
        Mode.Content = copyOnly ? "복사만" : ActualWidth < 490 ? "붙이기" : "바로 붙여넣기";
        Mode.Padding = new Thickness(ActualWidth < 490 ? 5 : 10, 6, ActualWidth < 490 ? 5 : 10, 6);
        Mode.Visibility = Show(ActualWidth >= 320 && pick == null && !selecting);
        SelectCards.Visibility = Show(pick == null);
        SyncSelectionTools();
        PickTarget.Visibility = Show(pick != null);
        PickTarget.Text = ActualWidth < 480 ? $"{pickSlot + 1}번에 연결" : $"{pickSlot + 1}번 키에 연결할 항목 선택";
        Placeholder.Text = ActualWidth < 465 ? "검색" : "문구 · 링크 · #분류   Ctrl+F";
        ImportClipboard.Content = ActualWidth < 520 ? "Ctrl+V" : "붙여넣어 저장";
        ImportFile.Content = ActualWidth < 520 ? "＋ 추가" : "＋ 파일 추가";
        GalleryHeading.Visibility = Show(ActualWidth >= 690);
        ImageHint.Text = ActualWidth < 360 ? "검색" : "이미지 · #분류";
        Exclusions.Visibility = Show(ActualWidth >= 344);
        var touch = ActualWidth > 1450 && ActualWidth > 2.65 * ActualHeight;
        var zoom = touch ? Math.Clamp(Math.Min(ActualHeight / 475, ActualWidth / 1480), 1, 1.5) : 1;
        if (Math.Abs(Surface.LayoutTransform.Value.M11 - zoom) > .01)
            Surface.LayoutTransform = zoom == 1 ? Transform.Identity : new ScaleTransform(zoom, zoom);
        SizeCards();
    }

    private void SizeCards()
    {
        var width = Math.Max(1, Scroller.ViewportWidth - 5);
        Gallery.ItemWidth = Math.Floor(width / Math.Clamp((int)(width / (width < 354 ? 158 : 177)), 1, 8));
        Pinned.ItemWidth = Math.Floor(width / Math.Clamp((int)(width / 315), 1, 4));
    }

    private void RefreshList()
    {
        pageSize = 20;
        Scroller.ScrollToTop();
        Render();
    }

    private void Render()
    {
        CancelSort();
        marks.Clear();
        pending = 0;
        Pending.Visibility = Visibility.Collapsed;
        Privacy.Visibility = Show(!Images && ready && !Recording && !selecting && Search.Text.Length == 0);
        Exclusions.IsEnabled = ready;
        Exclusions.SetResourceReference(ForegroundProperty, state.ExcludedApps == null ? "HabitText" : "HabitMint");
        Record.Content = !ready ? "다시 열기" : Recording ? "● 기록 끄기" : "기록 켜기";
        Record.ToolTip = Recording ? "누르면 기록을 끕니다. 기존 문구는 남아요." : "수집 범위를 확인하고 기록 시작";
        Record.SetResourceReference(ForegroundProperty, Recording ? "HabitMint" : "HabitText");
        NewPhrase.IsEnabled = ready;
        ImportFile.IsEnabled = ImportClipboard.IsEnabled = ready && !importing;
        More.Visibility = PinnedGroup.Visibility = Empty.Visibility = Visibility.Collapsed;
        if (!ready)
        {
            EmptyState(storageError == null ? "보관함을 열고 있어요" : "보관함을 열 수 없어요", storageError ?? "");
            return;
        }
        if (Images) DrawPictures();
        else DrawTexts();
        if (requestedItem != null)
        {
            requestedItem = null;
            Say("항목이 바뀌었어요. 다시 검색해 주세요.");
        }
        SyncSelectionTools();
        SizeCards();
    }

    private void EmptyState(string title, string detail)
    {
        Empty.Visibility = Visibility.Visible;
        EmptyTitle.Text = title;
        EmptyBody.Text = detail;
        Mascot.Source = QuickLauncherCompanion.Portrait(Images ? "geuttun-wave" : "geuttun-think");
    }

    private int galleryVersion;

    private Guid? requestedItem;

    internal void RevealItem(Guid id)
    {
        if (!Here || Busy) return;
        ImageSearch.Clear();
        Search.Clear();
        requestedItem = id;
        RefreshList();
    }

    private ShelfPicture[] FilterPictures() =>
        state.Pictures.Where(p => ShelfState.Matches(p.Name, p.Category, ImageSearch.Text.Trim())).ToArray();

    private void DrawPictures()
    {
        var pictures = selectionItems?.Cast<ShelfPicture>().ToArray() ?? FilterPictures();
        var count = pictures.Length;
        ImageCount.Text = $"{count}장  ·  ★ {state.Pictures.Count(p => p.Favorite)}  ·  {state.Pictures.Sum(p => (long)p.Bytes) / 1048576d:0.#} MB";
        Gallery.Children.Clear();
        var at = ++galleryVersion;
        if (count == 0)
        {
            if (ImageSearch.Text.Trim().Length > 0) EmptyState("일치하는 이미지가 없어요", "이름이나 #분류로 다시 검색해 보세요.");
            else EmptyState("자주 쓰는 그림을 여기에 놓으세요", "파일을 끌어 놓거나 캡처한 뒤 Ctrl+V를 누르세요.\nPNG · JPG · BMP   /   한 장에 최대 16MB");
            return;
        }
        var visible = new List<(ShelfPicture Item, Button Button, Image Art)>();
        foreach (var p in pictures)
        {
            var art = new Image { Height = 123, Stretch = Stretch.Uniform, Margin = new Thickness(4) };
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            var image = CardButton(p, p.Name, art);
            image.Padding = new Thickness(4);
            GeuttunQuickAdd.Motion(image, art);
            image.ClipToBounds = true;
            var footer = new DockPanel { Margin = new Thickness(6, 1, 2, 1), MinHeight = 34 };
            DockPanel.SetDock(footer, Dock.Bottom);
            if (!selecting) AddTools(footer, p);
            footer.Children.Add(Label(p.Category == null ? p.Name : $"#{p.Category}  {p.Name}", 13));
            var card = new DockPanel();
            card.Children.Add(footer);
            var preview = new Grid();
            preview.Children.Add(image);
            if (!selecting)
            {
                var remove = DeleteButton(p);
                remove.HorizontalAlignment = HorizontalAlignment.Right;
                remove.VerticalAlignment = VerticalAlignment.Top;
                remove.Margin = new(0, 4, 4, 0);
                preview.Children.Add(remove);
            }
            var star = selecting ? SelectButton(p) : StarButton(p);
            star.HorizontalAlignment = HorizontalAlignment.Left;
            star.VerticalAlignment = VerticalAlignment.Top;
            star.Margin = new(4, 4, 0, 0);
            preview.Children.Add(star);
            card.Children.Add(preview);
            var tile = Frame(card, Marked(p));
            if (!SystemParameters.HighContrast && !Marked(p))
                tile.Background = new LinearGradientBrush(Color.FromArgb(55, 139, 111, 235), Color.FromArgb(26, 119, 147, 226), 78);
            BindCard(tile, p, image, star);
            Gallery.Children.Add(tile);
            visible.Add((p, image, art));
        }
        if (state.Pictures.Length < ShelfState.MaxPictures && !selecting && ImageSearch.Text.Length == 0)
        {
            var add = new Button { Content = "＋  이미지 추가", Height = 178, Margin = new Thickness(2, 3, 4, 3),
                Background = Brushes.Transparent, FontWeight = FontWeights.Medium };
            add.SetResourceReference(ForegroundProperty, "HabitMint");
            add.Click += (_, _) => ChooseFiles();
            Gallery.Children.Add(add);
        }
        _ = LoadThumbnails(at, visible);
    }

    private async Task LoadThumbnails(int at, List<(ShelfPicture Item, Button Button, Image Art)> visible)
    {
        bool Valid() => !disposed && open && Images && galleryVersion == at;
        foreach (var (p, button, art) in visible)
        {
            if (!Valid()) return;
            try
            {
                if (!thumbnails.TryGetValue(p.Id, out var thumb))
                {
                    thumb = await Task.Run(() => GeuttunShelfImages.Decode(store.ReadPicture(p), 320));
                    if (!Valid()) return;
                    thumbnails[p.Id] = thumb;
                }
                art.Source = thumb;
                button.ToolTip = new ToolTip { Content = new Image { Source = thumb, MaxHeight = 280, MaxWidth = 320 } };
            }
            catch (Exception error) when (Recoverable(error))
            {
                button.Content = Label("이미지 확인 필요", 12);
                button.ToolTip = "원본을 열 수 없어요. 휴지통으로 보관함에서 지울 수 있어요.";
                button.IsEnabled = false;
            }
        }
    }

    private ShelfText[] FilterTexts()
    {
        var query = Search.Text.Trim();
        return state.Texts.Where(t => ShelfState.Matches(t.Text, t.Category, query)).ToArray();
    }

    private void DrawTexts()
    {
        var query = Search.Text.Trim();
        var terms = selectionItems?.Cast<ShelfText>().ToArray() ?? FilterTexts();
        var pins = terms.Where(t => t.Pinned).ToArray();
        var recent = terms.Where(t => !t.Pinned).ToArray();
        PinTitle.Text = $"★ 즐겨찾기    {pins.Length}";
        RecentTitle.Text = query.Length > 0 ? $"최근 기록 검색 결과   {recent.Length}" : $"최근 복사   {recent.Length}";
        PinnedGroup.Visibility = Show(pins.Length > 0);
        ClearHistory.Visibility = Show(recent.Length > 0 && query.Length == 0 && !selecting);
        Pinned.Children.Clear();
        Recents.Children.Clear();
        foreach (var t in pins) Pinned.Children.Add(TextRow(t));
        foreach (var t in recent.Take(selecting ? recent.Length : pageSize)) Recents.Children.Add(TextRow(t));
        More.Visibility = Show(!selecting && recent.Length > pageSize);
        if (terms.Length == 0)
        {
            var searching = query.Length > 0;
            EmptyState(searching ? "일치하는 문구가 없어요" : Recording ? "다음에 복사한 글부터 여기에 모여요" : "자주 쓰는 문구부터 추가해 보세요",
                searching ? "다른 단어를 검색해 보세요." : Recording ? "별을 눌러 자주 쓰는 문구를 맨 위에 고정하세요." : "기록을 켜지 않아도 ＋ 문구로 직접 보관할 수 있어요.");
        }
    }

    private static string Kind(string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return "링크";
        if (!value.Any(char.IsWhiteSpace) && value.IndexOf('@') > 0 && value.LastIndexOf('.') > value.IndexOf('@')) return "메일";
        if (value.Contains(" => ") || value.Contains("();")) return "코드";
        return "텍스트";
    }

    private Border TextRow(ShelfText text)
    {
        var row = new DockPanel { Margin = new Thickness(2, 1, 3, 1) };
        var check = selecting ? SelectButton(text) : null;
        if (check != null) row.Children.Add(check);
        else AddTools(row, text);
        var content = new StackPanel();
        var summary = text.Text.Length <= 180 ? text.Text : text.Text[..180] + "…";
        content.Children.Add(Label(summary.ReplaceLineEndings("  ").Trim(), 14));
        var description = text.Pinned ? "즐겨찾기" : Kind(text.Text) + "  ·  " + text.At.ToLocalTime().ToString("MM.dd  HH:mm");
        var info = Label($"{(text.Category != null ? $"#{text.Category}  ·  " : "")}{description}  ·  {text.Text.Length:N0}자", 11);
        info.Margin = new Thickness(0, 2, 0, 0);
        info.SetResourceReference(TextBlock.ForegroundProperty, text.Pinned ? "HabitMint" : "HabitMuted");
        content.Children.Add(info);
        var action = CardButton(text, summary, content);
        action.ToolTip = selecting ? "선택 또는 해제" : pick == null ? "클릭해서 사용 · 끌어서 정렬 · 오른쪽 클릭으로 편집" : "눌러서 키에 연결";
        if (text.Pinned && !selecting && pick == null && (text.Text.Length > 28 || text.Text.Contains('\n')))
            action.ToolTip = new ToolTip { MaxWidth = 400, Content = new TextBlock { Text = text.Text,
                TextWrapping = TextWrapping.Wrap, MaxHeight = 240, TextTrimming = TextTrimming.CharacterEllipsis } };
        row.Children.Add(action);
        var card = Frame(row, Marked(text));
        BindCard(card, text, action, check);
        return card;
    }

    private static TextBlock Label(string text, double size) => new()
    {
        Text = text, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = size,
        VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium
    };

    private static Border Frame(UIElement child, bool pinned)
    {
        var frame = new Border { Child = child, CornerRadius = new CornerRadius(12), Margin = new Thickness(2, 3, 4, 3),
            BorderThickness = new Thickness(1), ClipToBounds = true };
        frame.SetResourceReference(Border.BackgroundProperty, pinned ? "DeckLauncherSelected" : "DeckLauncherSlot");
        frame.SetResourceReference(Border.BorderBrushProperty, pinned ? "HabitMint" : "DeckLauncherEdge");
        return frame;
    }

    private void AddTools(DockPanel parent, object item)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tools, Dock.Right);
        Button Tool(string label, string glyph, Action use)
        {
            var b = new Button { Tag = item, Content = new TextBlock { Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15 },
                Padding = new Thickness(3), Width = 33, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, ToolTip = label };
            AutomationProperties.SetName(b, label);
            b.Click += (_, _) => use();
            tools.Children.Add(b);
            return b;
        }
        Tool("복사만 하기", "\uE8C8", () => _ = Use(item, true));
        if (item is ShelfText) tools.Children.Add(StarButton(item));
        Tool("전체 보기 · 편집 · 삭제", "\uE712", () => Details(item));
        if (item is ShelfText) tools.Children.Add(DeleteButton(item));
        parent.Children.Add(tools);
    }

    private Button DeleteButton(object item)
    {
        var label = item switch { ShelfPicture => "이미지 삭제", ShelfText { Pinned: true } => "고정 문구 삭제", _ => "최근 기록 삭제" };
        var button = new Button
        {
            Tag = item, Width = 36, Height = 36, Padding = new(0),
            Content = new TextBlock { Text = "\uE74D", FontSize = 16,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") },
            ToolTip = label + " (Delete) · 보관함에서만 삭제"
        };
        if (item is ShelfText) button.Background = button.BorderBrush = Brushes.Transparent;
        button.SetResourceReference(ForegroundProperty, "HabitMuted");
        button.MouseEnter += (_, _) => button.SetResourceReference(ForegroundProperty, "GeuttunBrushStatusError");
        button.MouseLeave += (_, _) => button.SetResourceReference(ForegroundProperty, "HabitMuted");
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, "ShelfDelete");
        AutomationProperties.SetAcceleratorKey(button, "Delete");
        // After the first click the next row may already occupy this position.
        button.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount > 1) e.Handled = true; };
        button.Click += (_, _) => { if (button.IsVisible) RequestDelete(item); };
        return button;
    }

    private Button CardButton(object item, string title, UIElement content)
    {
        var button = new Button { Tag = item, Content = content, Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, title);
        if (requestedItem == ShelfState.IdOf(item))
        {
            requestedItem = null;
            var at = revision;
            Dispatcher.InvokeAsync(() =>
            {
                if (!Here || revision != at || !button.IsVisible || Busy) return;
                button.BringIntoView();
                button.Focus();
                Say("찾은 항목이에요. 누르면 사용할 수 있어요.");
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        button.Click += (_, _) => ActivateCard(item);
        button.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; if (!selecting) Details(item); };
        return button;
    }
}
