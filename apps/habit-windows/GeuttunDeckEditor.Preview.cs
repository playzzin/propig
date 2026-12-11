using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal static partial class GeuttunDeckEditor
{
    private sealed class KeyPreview : Border
    {
        private readonly Border key;
        private readonly ContentControl symbol = new() { HorizontalContentAlignment=HorizontalAlignment.Center, VerticalContentAlignment=VerticalAlignment.Center };
        private readonly TextBlock title, action, target, artworkHint;
        private readonly Button artOwner = new(); // Never attached or focused. Only the bundled still frame is reused.
        private string? lastImage;
        private GeuttunDeckArtwork.KeyImage? custom;
        private (string Icon, string? Brand, bool Back, string? Image, Brush? Ink)? face;

        internal KeyPreview(string slot, Button run)
        {
            Padding=new Thickness(7);Margin=new Thickness(0,3,0,5);CornerRadius=new CornerRadius(8);BorderThickness=new Thickness(1);
            SetResourceReference(BackgroundProperty,"GeuttunBrushSurfaceRaised");SetResourceReference(BorderBrushProperty,"HabitControlLine");
            AutomationProperties.SetName(this,"키 미리보기"); AutomationProperties.SetAutomationId(this,"XLKeyPreview");
            var row=new Grid();row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());
            row.RowDefinitions.Add(new() { Height = GridLength.Auto });
            row.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Child=row;
            key=new Border {Width=67,Height=64,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),Padding=new Thickness(3)};
            AutomationProperties.SetAutomationId(key,"XLKeyPreviewFace"); AutomationProperties.SetAutomationId(symbol,"XLKeyPreviewSymbol");
            key.SetResourceReference(BorderBrushProperty,"GeuttunBrushBorderStrong");
            var layout=new Grid();layout.RowDefinitions.Add(new());layout.RowDefinitions.Add(new(){Height=GridLength.Auto});key.Child=layout;
            layout.Children.Add(symbol);
            title=new TextBlock{FontSize=10.5,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,
                FontWeight=FontWeights.SemiBold,MaxHeight=16};
            AutomationProperties.SetAutomationId(title,"XLKeyPreviewTitle");
            Grid.SetRow(title,1);layout.Children.Add(title);row.Children.Add(key);
            var detail=new StackPanel{Margin=new Thickness(8,0,1,0),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(detail,1);row.Children.Add(detail);
            var heading=new TextBlock{Text=slot+" · 미리보기",FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis};
            heading.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");detail.Children.Add(heading);
            action=new TextBlock{FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,2,0,1),TextTrimming=TextTrimming.CharacterEllipsis};
            target=new TextBlock{FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.Wrap,MaxHeight=32};
            target.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
            AutomationProperties.SetAutomationId(action,"XLKeyPreviewAction");AutomationProperties.SetAutomationId(target,"XLKeyPreviewTarget");
            detail.Children.Add(action);detail.Children.Add(target);
            artworkHint = new TextBlock { Text = GeuttunDeckArtwork.MissingArtworkHint, FontSize = 11,
                TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            artworkHint.SetResourceReference(TextBlock.ForegroundProperty, "GeuttunBrushStatusAttention");
            AutomationProperties.SetAutomationId(artworkHint, "XLKeyPreviewArtworkHint");
            detail.Children.Add(artworkHint);
            run.HorizontalAlignment = HorizontalAlignment.Left;
            detail.Children.Add(run);
            SizeChanged += (_, _) =>
            {
                var compact = ActualWidth < 208;
                Grid.SetColumnSpan(key, compact ? 2 : 1);
                Grid.SetColumn(detail, compact ? 0 : 1);
                Grid.SetColumnSpan(detail, compact ? 2 : 1);
                Grid.SetRow(detail, compact ? 1 : 0);
                detail.Margin = compact ? new Thickness(0, 4, 0, 0) : new Thickness(8, 0, 1, 0);
                key.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            };
        }

        internal void Update(GeuttunDeckKey draft, string destination)
        {
            var raw=draft.Color;
            var color=raw is {Length:7} && raw[0]=='#' && raw.Skip(1).All(char.IsAsciiHexDigit) && !SystemParameters.HighContrast
                ? (SolidColorBrush)new BrushConverter().ConvertFromString(raw)! : null;
            var ink=color==null?null:OnColor(color);
            if(color!=null)key.Background=color;else key.SetResourceReference(BackgroundProperty,"GeuttunBrushSurfaceSunken");
            if(ink!=null)title.Foreground=ink;else title.SetResourceReference(TextBlock.ForegroundProperty,"HabitText");
            title.Text=string.IsNullOrWhiteSpace(draft.Title)?"키 이름":draft.Title;title.ToolTip=title.Text;
            action.Text=Kind(draft.Action).Name;
            target.Text = draft.Steps is { Count: > 0 } steps ? $"{steps.Count}단계" :
                string.IsNullOrWhiteSpace(destination) ? Kind(draft.Action).Example : destination;
            target.ToolTip = target.Text;
            var help = $"{title.Text} · {action.Text} · {target.Text}";
            if (draft.Hold is { } hold) help += $" · 길게 누르면 {Kind(hold.Action).Name}";
            if (draft.Double is { } twice) help += $" · 두 번 누르면 {Kind(twice.Action).Name}";
            if (lastImage != draft.Image)
            {
                lastImage = draft.Image;
                custom = GeuttunDeckArtwork.LoadKeyImage(lastImage);
            }
            bool missingArt = draft.Image != null && custom == null;
            artworkHint.Visibility = missingArt ? Visibility.Visible : Visibility.Collapsed;
            if (missingArt) help += " · " + GeuttunDeckArtwork.MissingArtworkHint;
            AutomationProperties.SetHelpText(this, help);

            var brand=draft.Image==null?GeuttunDeckBrandFace.Brand(draft):null;
            var next=(draft.Icon,brand,draft.Action=="previous-page",draft.Image,ink);
            if(face==next)return;
            face=next;
            if (custom != null) symbol.Content = custom.Create(36);
            else if (brand != null && GeuttunDeckBrandFace.Create(draft, artOwner) is { } bundled)
            {
                var image=new Image{Source=bundled.Source,Width=36,Height=36,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);symbol.Content=image;
            }
            else symbol.Content=Graphic(draft.Icon,27,ink,draft.Action=="previous-page");
        }
    }
}
