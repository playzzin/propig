using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace ProPig.Habits;

internal sealed class WidgetTray : IDisposable
{
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Icon icon;
    private readonly Forms.NotifyIcon notification;

    internal WidgetTray(string title, Action dashboard, Action manage, Func<IEnumerable<WidgetEntry>> available,
        Func<WidgetEntry, bool> isOpen, Func<WidgetEntry, bool> isHidden, Action<WidgetEntry> findOrOpen,
        Func<(string Label, bool Enabled)> groupFoldAction,
        Action toggleGroupFold, Func<(string Label, bool Enabled)> groupVisibilityAction, Action toggleVisibility,
        Action editWidgets, Action exit, bool compact = false,
        (Func<bool> Visible, Action Toggle)? pet = null)
    {
        using var stream = Application.GetResourceStream(ProPigWindow.IconResource).Stream;
        using var source = new Icon(stream);
        icon = (Icon)source.Clone();
        menu.Items.Add(compact ? "내 프로그램" : "위젯 관리", null, (_, _) => manage());
        menu.Items.Add(compact ? "배치 편집…" : "위젯 편집…", null, (_, _) => editWidgets());
        if (!compact) menu.Items.Add("대시보드", null, (_, _) => dashboard());
        var widgets = compact ? null : new Forms.ToolStripMenuItem("위젯");
        if (widgets != null) menu.Items.Add(widgets);
        var direct = new List<Forms.ToolStripMenuItem>();
        Forms.ToolStripMenuItem? companion = null;
        if (compact && pet is { } controls)
        {
            companion = new Forms.ToolStripMenuItem("바탕화면 그뚠이");
            companion.Click += (_, _) => controls.Toggle();
            menu.Items.Add(companion);
        }
        var collapseAll = menu.Items.Add("열린 위젯 모두 접기", null, (_, _) => toggleGroupFold());
        var toggleAll = menu.Items.Add("열린 위젯 모두 숨기기", null, (_, _) => toggleVisibility());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("그뚠뎃 종료", null, (_, _) => exit());
        menu.Opening += (_, _) =>
        {
            if (companion != null && pet is { } control) companion.Checked = control.Visible();
            (collapseAll.Text, collapseAll.Enabled) = groupFoldAction();
            (toggleAll.Text, toggleAll.Enabled) = groupVisibilityAction();
            while (widgets is { DropDownItems.Count: > 0 }) widgets.DropDownItems[0].Dispose();
            foreach (var item in direct) item.Dispose();
            direct.Clear();
            foreach (var entry in available())
            {
                var open = isOpen(entry);
                var option = new Forms.ToolStripMenuItem(entry.OpenActionLabel(open, isHidden(entry))) { Checked = open };
                option.Click += (_, _) => findOrOpen(entry);
                if (widgets == null)
                {
                    menu.Items.Insert(direct.Count, option);
                    direct.Add(option);
                }
                else widgets.DropDownItems.Add(option);
            }
            if (widgets != null) widgets.Enabled = widgets.DropDownItems.Count != 0;
        };
        notification = new Forms.NotifyIcon { Icon = icon, Text = title + (compact ? " · 내 프로그램" : " · 위젯 관리"), ContextMenuStrip = menu, Visible = true };
        void OpenManager(object? sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left) manage();
        }
        notification.MouseClick += OpenManager;
        notification.MouseDoubleClick += OpenManager;
    }

    public void Dispose()
    {
        notification.Visible = false;
        notification.Dispose();
        menu.Dispose();
        icon.Dispose();
    }
}
