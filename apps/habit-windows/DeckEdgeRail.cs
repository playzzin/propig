using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed record DeckTab(string ProfileId, string Id, string Name, bool Active, int Count);

// A separate, non-activating HWND keeps the edge reachable when the deck is minimized.
// Only the thin strip occupies desktop input space until the pointer enters it.
internal sealed class DeckEdgeRail : Window
{
    private readonly UniformGrid strip = new() { Columns = 1 };
    private readonly DispatcherTimer leave = new() { Interval = TimeSpan.FromMilliseconds(165) };
    private readonly Action<DeckTab, (int X, int Y)> open;
    private readonly bool right;
    private WidgetMonitor? screen;
    private DeckAppearance look = new();
    private DeckTab[] tabs = [];
    private bool expanded;
    private nint handle;

    internal DeckEdgeRail(bool right, Action<DeckTab, (int X, int Y)> open)
    {
        this.right = right;
        this.open = open;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = Topmost = true;
        ShowActivated = ShowInTaskbar = Focusable = false;
        SizeToContent = SizeToContent.Manual;
        UseLayoutRounding = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Content = strip;
        AutomationProperties.SetName(this, right ? "오른쪽 페이지 탭" : "왼쪽 페이지 탭");
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(KeepFocus);
            Position();
        };
        Closed += (_, _) => { leave.Stop(); handle = 0; };
        MouseEnter += (_, _) => { leave.Stop(); Expand(true); };
        MouseLeave += (_, _) => { leave.Stop(); leave.Start(); };
        leave.Tick += (_, _) => { leave.Stop(); if (!IsMouseOver) Expand(false); };
    }

    private static nint KeepFocus(nint hwnd, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg != 0x21) return 0; // WM_MOUSEACTIVATE
        handled = true;
        return 3; // MA_NOACTIVATE, deliver the click without deactivating a visit
    }

    internal static Rect Bounds(Rect work, int count, bool right, bool expanded, DeckAppearance look)
    {
        var w = Math.Min(work.Width, expanded ? 182 : look.Invisible ? 2 : 7);
        var h = Math.Min(work.Height, Math.Min(Math.Max(1, count) * 43, Math.Max(43, work.Height - 32)));
        var pad = Math.Min(16, (work.Height - h) / 2);
        var y = look.Align switch { "top" => work.Top + pad, "bottom" => work.Bottom - pad - h, _ => work.Top + (work.Height - h) / 2 };
        return new(right ? work.Right - w : work.Left, y, w, h);
    }

    internal void Present(WidgetMonitor monitor, DeckAppearance appearance, DeckTab[] pages)
    {
        if (screen == monitor && look == appearance && tabs.SequenceEqual(pages)) return;
        screen = monitor;
        look = appearance;
        tabs = pages;
        RenderTabs();
        Position();
        if (!IsVisible) { Show(); Position(); }
    }

    internal void Expand(bool value)
    {
        if (expanded == value || screen == null) return;
        expanded = value;
        Position();
        RenderTabs();
    }

    private void Position()
    {
        if (screen == null) return;
        var b = Bounds(screen.Work, tabs.Length, right, expanded, look);
        Width = b.Width;
        Height = b.Height;
        if (handle == 0) { Left = b.X; Top = b.Y; return; }
        int Px(double dip) => (int)Math.Round(dip * screen.Scale);
        SetWindowPos(handle, -1, Px(b.Left), Px(b.Top), Px(b.Right) - Px(b.Left), Px(b.Bottom) - Px(b.Top), 0x10);
    }

    private void RenderTabs()
    {
        strip.Children.Clear();
        var radius = right ? new CornerRadius(10,0,0,10) : new CornerRadius(0,10,10,0);
        foreach (var tab in tabs)
        {
            var n = strip.Children.Count + 1;
            var line = new Border { CornerRadius = radius, Width = expanded ? 3 : double.NaN,
                Opacity = expanded || tab.Active || SystemParameters.HighContrast ? 1 : .50 };
            line.SetResourceReference(Border.BackgroundProperty, tab.Active ? "GeuttunBrushAccent" : "HabitMuted");
            var card = new Border { Margin = new Thickness(0,1,0,1), CornerRadius = radius, Child = line,
                Opacity = !expanded && look.Invisible ? 0 : 1 };
            if (expanded)
            {
                var row = new DockPanel();
                card.Child = row;
                DockPanel.SetDock(line, right ? Dock.Right : Dock.Left);
                row.Children.Add(line);
                var index = new TextBlock { Text = tab.Active ? "✓" : n.ToString("00"), FontSize = 11,
                    Width = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10,0,3,0) };
                index.SetResourceReference(TextBlock.ForegroundProperty, tab.Active ? "GeuttunBrushAccent" : "HabitMuted");
                row.Children.Add(index);
                var amount = new TextBlock { Text = tab.Count.ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold,
                    FontFamily = new FontFamily("Segoe UI"), TextAlignment = TextAlignment.Center };
                amount.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
                var badge = new Border { Child = amount, CornerRadius = new(8), Padding = new(6,1,6,2), MinWidth = 24,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new(3,0,9,0) };
                badge.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken");
                DockPanel.SetDock(badge, Dock.Right);
                row.Children.Add(badge);
                var name = new TextBlock { Text = tab.Name, FontWeight = FontWeights.SemiBold, FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,0,8,0) };
                name.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
                row.Children.Add(name);
                void Shade(bool hover) => card.SetResourceReference(Border.BackgroundProperty, hover || tab.Active
                    ? "GeuttunBrushChromeChoiceSelected" : "GeuttunBrushSurface");
                Shade(false);
                card.MouseEnter += (_, _) => Shade(true);
                card.MouseLeave += (_, _) => Shade(false);
            }
            var button = new Button { Content = card, ToolTip = expanded ? $"{tab.Name} · 키 {tab.Count}개" : null,
                Focusable = false, Cursor = Cursors.Hand, Template = TabTemplate };
            AutomationProperties.SetAutomationId(button, "DeckTab-" + tab.Id);
            AutomationProperties.SetName(button, tab.Name + " 페이지 열기");
            AutomationProperties.SetHelpText(button, $"이 페이지에서 보이는 키 {tab.Count}개");
            AutomationProperties.SetItemStatus(button, tab.Active ? "선택됨" : "");
            button.Click += (_, _) =>
            {
                if (handle == 0 || !IsVisible || button.Parent != strip || !tabs.Contains(tab)) return;
                var p = button.PointToScreen(new Point(right ? button.ActualWidth - 1 : 1, button.ActualHeight / 2));
                Expand(false);
                open(tab, ((int)p.X, (int)p.Y));
            };
            strip.Children.Add(button);
        }
    }

    private readonly ControlTemplate TabTemplate = new(typeof(Button))
    {
        VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
    };

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int w, int h, uint flags);
}
