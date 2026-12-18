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
        Mode.Content = copyOnly ? "복사만" : ActualWidth < 425 ? "바로 붙이기" : "바로 붙여넣기";
        Mode.Padding = new Thickness(ActualWidth < 425 ? 5 : 10, 6, ActualWidth < 425 ? 5 : 10, 6);
        Mode.Visibility = Show(ActualWidth >= 345 && pick == null);
        PickTarget.Visibility = Show(pick != null);
        PickTarget.Text = ActualWidth < 480 ? $"{pickSlot + 1}번에 연결" : $"{pickSlot + 1}번 키에 연결할 항목 선택";
        Placeholder.Text = ActualWidth < 465 ? "검색" : "문구 · 링크 검색   Ctrl+F";
        ImportClipboard.Content = ActualWidth < 520 ? "Ctrl+V" : "붙여넣어 저장";
        ImportFile.Content = ActualWidth < 520 ? "＋ 추가" : "＋ 파일 추가";
        GalleryTitle.Text = ActualWidth < 475 ? "이미지" : "자주 쓰는 이미지";
        GalleryTitle.FontSize = ActualWidth < 440 ? 15 : 19;
        ImageCount.Visibility = Show(ActualWidth >= 395);
        var touch = ActualWidth > 1450 && ActualWidth > 2.65 * ActualHeight;
        var zoom = touch ? Math.Clamp(Math.Min(ActualHeight / 475, ActualWidth / 1480), 1, 1.5) : 1;
        if (Math.Abs(Surface.LayoutTransform.Value.M11 - zoom) > .01)
            Surface.LayoutTransform = zoom == 1 ? Transform.Identity : new ScaleTransform(zoom, zoom);
        SizeCards();
    }

    private void SizeCards()
    {
        var width = Math.Max(1, Scroller.ViewportWidth - 5);
        Gallery.ItemWidth = Math.Floor(width / Math.Clamp((int)(width / 177), 1, 8));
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
        pending = 0;
        Pending.Visibility = Visibility.Collapsed;
        Privacy.Visibility = Show(!Images && ready && !Recording);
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

    private void DrawPictures()
    {
        var count = state.Pictures.Length;
        ImageCount.Text = $"{count}장  ·  원본 {state.Pictures.Sum(p => (long)p.Bytes) / 1048576d:0.#} MB";
        Gallery.Children.Clear();
        var at = ++galleryVersion;
        if (count == 0)
        {
            EmptyState("자주 쓰는 그림을 여기에 놓으세요", "파일을 끌어 놓거나 캡처한 뒤 Ctrl+V를 누르세요.\nPNG · JPG · BMP   /   한 장에 최대 16MB");
            return;
        }
        var visible = new List<(ShelfPicture Item, Button Button, Image Art)>();
        foreach (var p in state.Pictures)
        {
            var art = new Image { Height = 123, Stretch = Stretch.Uniform, Margin = new Thickness(4) };
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            var image = CardButton(p, p.Name, art);
            image.Padding = new Thickness(4);
            var footer = new DockPanel { Margin = new Thickness(6, 1, 2, 1) };
            DockPanel.SetDock(footer, Dock.Bottom);
            AddTools(footer, p);
            footer.Children.Add(Label(p.Name, 13));
            var card = new DockPanel();
            card.Children.Add(footer);
            var preview = new Grid();
            preview.Children.Add(image);
            var remove = DeleteButton(p);
            remove.HorizontalAlignment = HorizontalAlignment.Right;
            remove.VerticalAlignment = VerticalAlignment.Top;
            remove.Margin = new(0, 4, 4, 0);
            preview.Children.Add(remove);
            card.Children.Add(preview);
            var tile = Frame(card, false);
            if (!SystemParameters.HighContrast)
                tile.Background = new LinearGradientBrush(Color.FromArgb(55, 139, 111, 235), Color.FromArgb(26, 119, 147, 226), 78);
            Gallery.Children.Add(tile);
            visible.Add((p, image, art));
        }
        if (count < ShelfState.MaxPictures)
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

    private void DrawTexts()
    {
        var query = Search.Text.Trim();
        var terms = state.Texts.Where(t => t.Text.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        var pins = terms.Where(t => t.Pinned).ToArray();
        var recent = terms.Where(t => !t.Pinned).ToArray();
        PinTitle.Text = $"고정 문구   {pins.Length}";
        RecentTitle.Text = query.Length > 0 ? $"최근 기록 검색 결과   {recent.Length}" : $"최근 복사   {recent.Length}";
        PinnedGroup.Visibility = Show(pins.Length > 0);
        ClearHistory.Visibility = Show(recent.Length > 0 && query.Length == 0);
        Pinned.Children.Clear();
        Recents.Children.Clear();
        foreach (var t in pins) Pinned.Children.Add(TextRow(t));
        foreach (var t in recent.Take(pageSize)) Recents.Children.Add(TextRow(t));
        More.Visibility = Show(recent.Length > pageSize);
        if (terms.Length == 0)
        {
            var searching = query.Length > 0;
            EmptyState(searching ? "일치하는 문구가 없어요" : Recording ? "다음에 복사한 글부터 여기에 모여요" : "자주 쓰는 문구부터 추가해 보세요",
                searching ? "다른 단어를 검색해 보세요." : Recording ? "핀을 눌러 자주 쓰는 문구를 맨 위에 고정하세요." : "기록을 켜지 않아도 ＋ 문구로 직접 보관할 수 있어요.");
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
        AddTools(row, text);
        var content = new StackPanel();
        var summary = text.Text.Length <= 180 ? text.Text : text.Text[..180] + "…";
        content.Children.Add(Label(summary.ReplaceLineEndings("  ").Trim(), 14));
        var description = text.Pinned ? "고정" : Kind(text.Text) + "  ·  " + text.At.ToLocalTime().ToString("MM.dd  HH:mm");
        var info = Label($"{description}  ·  {text.Text.Length:N0}자", 11);
        info.Margin = new Thickness(0, 2, 0, 0);
        info.SetResourceReference(TextBlock.ForegroundProperty, text.Pinned ? "HabitMint" : "HabitMuted");
        content.Children.Add(info);
        var action = CardButton(text, summary, content);
        action.ToolTip = pick == null ? "눌러서 사용 · 오른쪽 클릭으로 전체 내용 보기" : "눌러서 키에 연결";
        row.Children.Add(action);
        return Frame(row, text.Pinned);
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
        if (item is ShelfText text)
        {
            var pin = Tool(text.Pinned ? "고정 해제" : "문구 고정", text.Pinned ? "\uE77A" : "\uE718",
                () => _ = Change(s => s.TogglePin(text.Id, DateTimeOffset.UtcNow), text.Pinned ? "고정을 풀었어요." : "맨 위에 고정했어요."));
            if (text.Pinned) pin.SetResourceReference(ForegroundProperty, "HabitMint");
        }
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
        button.Click += (_, _) => _ = Use(item, false);
        button.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; Details(item); };
        return button;
    }
}
