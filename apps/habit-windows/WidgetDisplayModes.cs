namespace ProPig.Habits;

// Presets only own the listed content switches. They never change the window rectangle,
// custom scale, the editor's save indicator, the toolbar, or unknown future settings.
internal sealed record WidgetDisplayMode(string Label, string[] Hidden)
{
    internal static WidgetDisplayMode[] For(string id)
    {
        // System already has named views and a saved custom selection. Keep it independent.
        string[] compact = id switch
        {
            "clock" => ["date","adjacent-dates"],
            "usage" => ["history","credits"],
            "geuttun-xl" => ["page-name","key-labels"],
            "market" => ["indices","chart"],
            "todo-planner" => ["summary","progress"],
            "sticky-notes" => ["counts","shortcut"],
            "memo-note" => ["memo-editor-color"],
            "memo-workspace" => ["metadata"],
            "habit-daily" => ["metadata"],
            "quick-launcher" => ["drop-hint"],
            "calculator" => ["result"],
            "bookmarks" => ["view-switch"],
            _ => []
        };
        if (compact.Length == 0) return [];
        if (compact.Length == 1) return [new("간편형",compact),new("기본형",[])];
        return [new("간편형",compact),new("기본형",[compact[1]]),new("상세형",[])];
    }

    internal IEnumerable<WidgetPart> Managed(string id) =>
        WidgetPresentation.Parts(id).Where(p => p.Key != "memo-editor-status");
    internal bool Matches(string id, DesktopWidgetPlacement placement) =>
        Managed(id).All(p => placement.IsVisible(p.Key) != Hidden.Contains(p.Key));
    internal string Summary(string id)
    {
        var labels = Managed(id).Where(p => Hidden.Contains(p.Key)).Select(p => p.Label).ToArray();
        return labels.Length == 0 ? "표시 항목 모두 보기" : string.Join(" · ",labels) + " 숨기기";
    }
}
