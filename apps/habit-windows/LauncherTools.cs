using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class LauncherPreferences
{
    public int Version { get; set; } = 1;
    public bool Resume { get; set; }
    public string? Last { get; set; }
    public string? Signature { get; set; }

    internal static LauncherPreferences For(QuickLauncherStore store,Action<LauncherPreferences>? update=null)
    {
        var path=Path.Combine(Path.GetDirectoryName(store.FilePath)!,"tools.json");
        if (new FileInfo(path) is { Exists:true,Length:>262144 }) throw new InvalidDataException();
        return new WidgetSettingsFile<LauncherPreferences>(path).ReadOrUpdate(()=>new(),update,
            inspect:value=> { if (value.Version!=1) throw new InvalidDataException(); });
    }
}

internal static class LauncherTools
{
    internal static ProPigWindow Dialog(string title,double width,double height,Window? owner=null)
    {
        owner ??= Application.Current?.Windows.OfType<ProPigWindow>().FirstOrDefault(w=>w.IsVisible && w.IsActive);
        var area=SystemParameters.WorkArea;
        if(owner is { IsLoaded:true } && PresentationSource.FromVisual(owner)?.CompositionTarget is {} target)
        {
            var screen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(owner).Handle);
            area=Rect.Transform(new Rect(0,0,screen.WorkingArea.Width,screen.WorkingArea.Height),target.TransformFromDevice);
        }
        return new ProPigWindow(title,Math.Min(width,area.Width),Math.Min(height,area.Height),title) { Owner=owner, ShowInTaskbar=owner==null,
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner };
    }

    internal static TextBlock Text(string value,bool muted=false,double size=13)
    {
        var label=new TextBlock { Text=value, TextWrapping=TextWrapping.Wrap, FontSize=size,
            VerticalAlignment=VerticalAlignment.Center,Margin=new(3,4,3,4) };
        label.SetResourceReference(TextBlock.ForegroundProperty,muted?"HabitMuted":"HabitText");
        return label;
    }
    internal static Button Action(string title, Action click,bool primary=false)
    {
        var b=new Button { Content=title, Margin=new(3), Padding=new(10,6,10,6), MinHeight=31 };
        b.SetResourceReference(FrameworkElement.StyleProperty,primary?"HabitPrimaryButton":"HabitButton");
        AutomationProperties.SetName(b,title);
        b.Click+=(_,_)=>Safe(click);
        return b;
    }
    internal static void Safe(Action action)
    {
        try { action(); }
        catch(Exception e) when (WorkspaceRestore.Recoverable(e))
        {
            MessageBox.Show(e is ArgumentException or InvalidOperationException or InvalidDataException ? e.Message :
                "목록을 확인할 수 없습니다. 저장 위치와 권한을 확인해 주세요.","그뚠뎃");
        }
    }
    internal static WrapPanel Row(params UIElement[] controls)
    {
        var row=new WrapPanel();
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }
    internal static TextBox Input(string label,string value="",int length=64)
    {
        var input=new TextBox { Text=value, MaxLength=length, ToolTip=label, Padding=new(6),Margin=new(3),MinWidth=96 };
        input.SetResourceReference(FrameworkElement.StyleProperty,"WidgetManagerSearch");
        AutomationProperties.SetName(input,label);
        return input;
    }
    internal static ComboBox Pick(string name,IEnumerable<string> labels,int index=0)
    {
        var box=new ComboBox { ItemsSource=labels.ToArray(),SelectedIndex=index,ToolTip=name,MinWidth=90,MaxWidth=290,Margin=new(3) };
        box.SetResourceReference(FrameworkElement.StyleProperty,"WidgetAppearancePicker");
        AutomationProperties.SetName(box,name);
        return box;
    }
    internal static CheckBox Check(string title,bool enabled=false)
    {
        var check=new CheckBox { Content=title,IsChecked=enabled,Margin=new(3),Padding=new(5),VerticalAlignment=VerticalAlignment.Center };
        check.SetResourceReference(FrameworkElement.StyleProperty,"HabitOption");
        return check;
    }
    internal static Border Card(UIElement content)
    {
        var box=new Border { Child=content, Padding=new(8), Margin=new(2,4,2,4), CornerRadius=new(9),
            BorderThickness=new(1) };
        box.SetResourceReference(Border.BorderBrushProperty,"HabitLine");
        box.SetResourceReference(Border.BackgroundProperty,"HabitWidgetSurface");
        return box;
    }
    internal static TextBlock Heading(string title)
    {
        var text=Text(title,false,15);
        text.FontWeight=FontWeights.SemiBold;
        text.Margin=new(4,10,4,5);
        return text;
    }
    internal static StackPanel Body(Window dialog,FrameworkElement? footer=null)
    {
        var dock=new DockPanel { Margin=new(15,10,15,12) };
        if (footer!=null) { DockPanel.SetDock(footer,Dock.Bottom); dock.Children.Add(footer); }
        var body=new StackPanel();
        dock.Children.Add(new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        dialog.Content=dock;
        return body;
    }
}
