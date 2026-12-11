using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static ProPig.Habits.QuickToolControls;

namespace ProPig.Habits;

internal sealed class CalculatorWidget : Grid, IDisposable
{
    private readonly Func<bool> current;
    private readonly Func<Action, FrameworkElement>? fullFactory;
    private readonly Action<string> copy;
    private readonly Grid quick = new() { Margin = new Thickness(6,3,6,4), MaxWidth = 400, MaxHeight = 340 };
    private readonly DockPanel full = new() { Visibility = Visibility.Collapsed };
    private readonly Grid webArea = new();
    private readonly TextBox field = new() { MaxLength=QuickCalculation.Limit, FontSize=16, VerticalContentAlignment=VerticalAlignment.Center,
        TextAlignment=TextAlignment.Right, Padding=new Thickness(4,1,4,1) };
    private readonly TextBlock receipt = new() { FontSize=11, VerticalAlignment=VerticalAlignment.Center, TextWrapping=TextWrapping.NoWrap,
        TextTrimming=TextTrimming.CharacterEllipsis, Margin=new Thickness(0,0,4,0) };
    private FrameworkElement? activeWeb;
    private bool calculated, showResult = true, error, disposed;

    internal CalculatorWidget(Func<bool> current, Func<Action,FrameworkElement>? fullFactory, Action<string>? writeClipboard = null)
    {
        this.current = current;
        this.fullFactory = fullFactory;
        copy = writeClipboard ?? Clipboard.SetText;
        AutomationProperties.SetAutomationId(this, "QuickCalculator");
        AutomationProperties.SetAutomationId(field,"QuickCalcInput");
        AutomationProperties.SetName(field, "계산식");
        AutomationProperties.SetHelpText(field,"괄호와 + − × ÷ 또는 + - * /를 사용할 수 있어요. Enter로 계산하고 Esc로 지웁니다.");
        field.ToolTip = "예시  (12 + 3) × 4";
        field.SetResourceReference(Control.ForegroundProperty,"HabitText");
        field.SetResourceReference(Control.BackgroundProperty,"GeuttunBrushSurfaceSunken");
        field.SetResourceReference(Control.BorderBrushProperty,"HabitControlLine");
        field.SetResourceReference(TextBox.CaretBrushProperty,"HabitText");
        receipt.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
        AutomationProperties.SetAutomationId(receipt,"QuickCalcStatus");
        AutomationProperties.SetLiveSetting(receipt, AutomationLiveSetting.Polite);
        foreach (var height in new[]{GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star)})
            quick.RowDefinitions.Add(new() { Height=height });
        var commands = new DockPanel();
        var entire = Button("전체","전체 계산기 열기","QuickCalcFull",ShowFull);
        entire.ToolTip = fullFactory == null ? "전체 계산기는 로그인 후 사용할 수 있어요." : "기존 계산 내역과 전체 기능 보기";
        var copyButton=Button("복사","계산 결과 복사","QuickCalcCopy",CopyResult);
        DockPanel.SetDock(entire,Dock.Right); DockPanel.SetDock(copyButton,Dock.Right);
        commands.Children.Add(entire);commands.Children.Add(copyButton);commands.Children.Add(receipt);quick.Children.Add(commands);
        var expression = new DockPanel { Margin=new Thickness(0,2,0,2) };
        var equals=Button("=","계산","QuickCalcEquals",() => Calculate(),true); equals.MinWidth=31;
        DockPanel.SetDock(equals,Dock.Right);
        expression.Children.Add(equals);expression.Children.Add(WidgetInputHint.Wrap(field,"계산식"));
        Grid.SetRow(expression,1);quick.Children.Add(expression);
        var keys=new UniformGrid { Rows=4,Columns=4 };
        foreach (var (symbol,id,label) in new[]{("7","7","7"),("8","8","8"),("9","9","9"),("÷","Divide","나누기"),
            ("4","4","4"),("5","5","5"),("6","6","6"),("×","Multiply","곱하기"),
            ("1","1","1"),("2","2","2"),("3","3","3"),("−","Minus","빼기"),
            ("C","Clear","계산식 지우기"),("0","0","0"),(".","Decimal","소수점"),("+","Plus","더하기")})
        {
            var key=Button(symbol,label,"QuickCalcKey"+id,()=>{ if (symbol=="C") Clear(); else Insert(symbol); });
            key.VerticalAlignment=VerticalAlignment.Stretch;
            key.MaxHeight=54;
            keys.Children.Add(key);
        }
        Grid.SetRow(keys,2);quick.Children.Add(keys);
        var back=Button("빠른 계산기로","오프라인 빠른 계산기로","QuickCalcBack",ShowQuick);
        back.HorizontalAlignment=HorizontalAlignment.Left;
        DockPanel.SetDock(back,Dock.Top);full.Children.Add(back);full.Children.Add(webArea);
        Children.Add(quick);Children.Add(full);
        field.PreviewKeyDown += (_,e) =>
        {
            if (e.Key is Key.Enter or Key.Return && Keyboard.Modifiers==ModifierKeys.None) { e.Handled=true;Calculate(); }
            else if (e.Key==Key.Escape && Keyboard.Modifiers==ModifierKeys.None) { e.Handled=true;Clear(); }
        };
        field.PreviewTextInput += (_,e) =>
        {
            if (calculated && e.Text is "+" or "-" or "−" or "*" or "×" or "/" or "÷") field.Select(field.Text.Length,0);
        };
        field.TextChanged += (_,_)=> { calculated=false; Status("이 PC에서 계산"); };
        Status("이 PC에서 계산");
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        var scale=WidgetPresentation.ValidScale(placement.ScalePercent)/100d;
        quick.LayoutTransform = scale==1 ? Transform.Identity : new ScaleTransform(scale,scale);
        showResult=placement.IsVisible("result"); receipt.Visibility=showResult || error ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool Available() => !disposed && current();
    private void Status(string text, bool problem=false)
    {
        error=problem;receipt.Text=text;receipt.ToolTip=text;
        receipt.TextWrapping=problem ? TextWrapping.Wrap : TextWrapping.NoWrap;
        receipt.SetResourceReference(TextBlock.ForegroundProperty,problem ? "GeuttunBrushStatusAttention" : "HabitMuted");
        receipt.Visibility=showResult || problem ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Insert(string symbol)
    {
        if (!Available()) return;
        if (calculated && symbol is "+" or "−" or "×" or "÷") field.Select(field.Text.Length,0);
        if (field.Text.Length - field.SelectionLength + symbol.Length>QuickCalculation.Limit) { Status("식은 128자까지 입력할 수 있어요.",true);return; }
        var end=field.SelectionStart+symbol.Length;
        field.SelectedText=symbol;field.Select(end,0);field.Focus();
    }
    private void Clear() { if (Available()) { field.Clear();Status("이 PC에서 계산");field.Focus(); } }
    private bool Calculate()
    {
        if (!Available()) return false;
        if (!QuickCalculation.Evaluate(field.Text,out var result,out var message)) { Status(message,true);field.Focus();return false; }
        field.Text=result;calculated=true;field.Focus();field.SelectAll();Status("계산 결과");return true;
    }
    private void CopyResult()
    {
        if (!Calculate()) return;
        try { copy(field.Text);Status("결과를 복사했어요."); }
        catch(ExternalException) { Status("결과를 선택했어요. Ctrl+C로 복사하세요.",true); }
    }
    private void ShowFull()
    {
        if (!Available()) return;
        if (fullFactory==null) { Status("전체 계산기는 로그인 후 열 수 있어요.",true);return; }
        quick.Visibility=Visibility.Collapsed;full.Visibility=Visibility.Visible;
        if (activeWeb==null) LoadFull();
    }
    private void ShowQuick()
    {
        if (!Available()) return;
        full.Visibility=Visibility.Collapsed;quick.Visibility=Visibility.Visible;field.Focus();
    }
    private void LoadFull()
    {
        if (!Available() || fullFactory==null) return;
        var old=activeWeb;activeWeb=null;webArea.Children.Clear();(old as IDisposable)?.Dispose();
        FrameworkElement? next=null;
        next=fullFactory(() => { if (Available() && ReferenceEquals(activeWeb,next) && full.IsVisible) LoadFull(); });
        activeWeb=next;webArea.Children.Add(next);
    }
    public void Dispose()
    {
        disposed=true;webArea.Children.Clear();(activeWeb as IDisposable)?.Dispose();activeWeb=null;field.Clear();
    }
}
