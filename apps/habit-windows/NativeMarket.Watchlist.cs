using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class NativeMarket
{
    private readonly Button refresh;
    private readonly TextBlock receipt = Label(""), detailName = Label(""), detailQuote = Label(""), detailTime = Label("");
    private readonly NativeInformationGroup detail = new();
    private readonly Dictionary<string, QuoteRow> rendered = new(StringComparer.Ordinal);
    private string? selectedCode;
    private bool detailOpen = true;

    private Border QuoteDetail()
    {
        detail.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
        detail.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
        detail.BorderThickness = new(1); detail.CornerRadius = new(8); detail.Padding = new(8, 5, 8, 6); detail.Margin = new(0, 5, 0, 0);
        detailName.FontWeight = FontWeights.SemiBold;
        detailQuote.Margin = new(0, 2, 0, 0);
        detailTime.FontSize = 11;
        detailTime.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        detail.Child = new StackPanel { Children = { detailName, detailQuote, detailTime } };
        AutomationProperties.SetName(detail, "선택한 종목의 시세");
        AutomationProperties.SetAutomationId(detail, "MarketSelectedQuote");
        AutomationProperties.SetAutomationId(detailName, "MarketSelectedName");
        AutomationProperties.SetAutomationId(detailTime, "MarketSelectedReceipt");
        return detail;
    }

    private static string Stamp(long value) =>
        DateTimeOffset.FromUnixTimeMilliseconds(value).ToOffset(TimeSpan.FromHours(9)).ToString("MM-dd HH:mm", Korean) + " KST";

    private static string Price(NativeMarketItem item, NativeMarketQuote? quote)
    {
        if (quote == null) return "시세 없음";
        string price = quote.Close.ToString("#,##0.##", Korean) + (item.Kind == "index" ? " p" : "원");
        return quote.Change is double change ? price + "   " + change.ToString("+0.##;-0.##;0", Korean) + "%" : price;
    }

    private void Choose(string code)
    {
        if (!IsCurrent() || !rendered.ContainsKey(code)) return;
        detailOpen = selectedCode != code || !detailOpen;
        selectedCode = code;
        Paint();
    }

    private void PaintQuotes(NativeMarketItem[] items, NativeMarketQuote[] quotes)
    {
        var byCode = quotes.ToDictionary(q => q.Code, StringComparer.Ordinal);
        receipt.Text = quotes.Length == 0 ? "마지막 수신 없음" : "마지막 수신 " + Stamp(quotes.Max(q => q.QuotedAt));
        var codes = items.Select(item => item.Code).ToHashSet(StringComparer.Ordinal);
        string? focused = rendered.Values.FirstOrDefault(row => row.Select.IsKeyboardFocusWithin)?.Code;

        foreach (var old in rendered.Keys.Where(code => !codes.Contains(code)).ToArray())
        {
            var row = rendered[old].Frame;
            if (row.Parent is Panel parent) parent.Children.Remove(row);
            rendered.Remove(old);
        }
        if (selectedCode == null || !codes.Contains(selectedCode))
        {
            selectedCode = (items.FirstOrDefault(item => byCode.ContainsKey(item.Code)) ?? items.FirstOrDefault())?.Code;
            detailOpen = true;
        }
        int index = 0, stock = 0;
        foreach (var item in items)
        {
            if (!rendered.TryGetValue(item.Code, out var row))
                rendered.Add(item.Code, row = new QuoteRow(item.Code, Choose));
            var parent = item.Kind == "index" ? indexRows : stockRows;
            int slot = item.Kind == "index" ? index++ : stock++;
            if (slot >= parent.Children.Count || !ReferenceEquals(parent.Children[slot], row.Frame))
            {
                if (row.Frame.Parent is Panel previous) previous.Children.Remove(row.Frame);
                parent.Children.Insert(slot, row.Frame);
            }
            var quote = byCode.GetValueOrDefault(item.Code);
            bool active = selectedCode == item.Code && detailOpen;
            row.Show(item, quote, active, quote != null && !receivedCodes.Contains(item.Code));
        }
        if (focused != null && IsVisible &&
            (rendered.GetValueOrDefault(focused) ?? (selectedCode == null ? null : rendered.GetValueOrDefault(selectedCode))) is { } focus &&
            !focus.Select.IsKeyboardFocusWithin) focus.Select.Focus();
        var choice = items.FirstOrDefault(item => item.Code == selectedCode);
        detail.Visibility = choice != null && detailOpen ? Visibility.Visible : Visibility.Collapsed;
        // Never expose a previously selected hidden index or a stale removed security in accessibility text.
        if (choice == null || !detailOpen) { detailName.Text = detailQuote.Text = detailTime.Text = ""; return; }
        detailName.Text = choice.Name + " · " + choice.Code;
        var selected = byCode.GetValueOrDefault(choice.Code);
        if (selected == null)
        {
            detailQuote.Text = "아직 받은 시세가 없습니다.";
            detailTime.Text = result == "unconnected" ? "시세 연결 설정에서 연결 상태를 확인해 주세요." :
                "연결 후 시세 새로고침을 누르면 확인할 수 있어요.";
        }
        else
        {
            detailQuote.Text = (choice.Kind == "index" ? "지수 " : "가격 ") + Price(choice, selected);
            var origin = receivedCodes.Contains(choice.Code) ? "최근 받은 값" : "저장된 값";
            detailTime.Text = $"{origin} · 기준 {selected.Date} · 수신 {Stamp(selected.QuotedAt)}";
        }
    }

    private sealed class QuoteRow
    {
        internal string Code { get; }
        internal Grid Frame { get; } = new() { Margin = new(0, 3, 0, 0) };
        internal Button Select { get; } = new() { Padding = new(0), MinHeight = 28, Focusable = true };
        private readonly TextBlock name = Label(""), price = Label("");

        internal QuoteRow(string code, Action<string> choose)
        {
            Code = code;
            Select.SetResourceReference(StyleProperty, "HabitButton");
            AutomationProperties.SetAutomationId(Select, "MarketQuote-" + code);
            Select.Click += (_, _) => choose(Code);
            name.FontWeight = FontWeights.SemiBold;
            name.TextTrimming = TextTrimming.CharacterEllipsis; name.TextWrapping = TextWrapping.NoWrap;
            price.FontSize = 12;
            var labels = new StackPanel { Margin = new(8, 3, 7, 4), IsHitTestVisible = false, Children = { name, price } };
            Frame.Children.Add(Select); Frame.Children.Add(labels);
        }

        internal void Show(NativeMarketItem item, NativeMarketQuote? quote, bool active, bool cached)
        {
            name.Text = item.Name + " (" + Code + ")";
            price.Text = Price(item, quote) + (cached ? "  ·  저장된 값" : "");
            price.SetResourceReference(TextBlock.ForegroundProperty, quote == null ? "HabitMuted" : "HabitText");
            Select.SetResourceReference(Control.BorderBrushProperty, active ? "HabitMint" : "HabitLine");
            Select.SetResourceReference(Control.BackgroundProperty, active ? "GeuttunBrushChromeControlFill" : "HabitWidgetSurface");
            string action = active ? "상세 접기" : "상세 보기";
            AutomationProperties.SetName(Select, name.Text + " " + action);
            AutomationProperties.SetItemStatus(Select, active ? "선택됨 · 펼침" : "");
            Select.ToolTip = name.Text + " · " + price.Text + " · " + action;
            AutomationProperties.SetHelpText(Select, price.Text);
        }
    }
}
