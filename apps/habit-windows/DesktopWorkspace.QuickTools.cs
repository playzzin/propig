using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal sealed partial class DesktopWorkspace
{
    private WorkspaceQuickBar? quickTools;

    private void AddQuickTools(Action<MemoWindowTarget>? openNote)
    {
        if (surface is not (DesktopSurface.Bookmarks or DesktopSurface.StickyNotes)) return;
        CoreWebView2? CurrentDocument() =>
            !disposed && !failed && connected && IsLoaded && AccountUid != null && firebase.Uid == AccountUid &&
            web.CoreWebView2 is { } core && IsWorkspacePage(core.Source) ? core : null;
        quickTools = new WorkspaceQuickBar(CurrentDocument, surface == DesktopSurface.StickyNotes ? openNote : null);
        SetDock(quickTools,Dock.Top);
        Children.Add(quickTools);
    }
}

// Find only asks this WebView2 to highlight text. No page data or search terms go through the account bridge.
internal sealed class WorkspaceQuickBar : StackPanel, IDisposable
{
    private readonly Func<CoreWebView2?> document;
    private readonly DockPanel actions = new(), findRow = new() { Visibility=Visibility.Collapsed };
    private readonly TextBlock info = new() { VerticalAlignment=VerticalAlignment.Center, FontSize=11,
        TextWrapping=TextWrapping.NoWrap, TextTrimming=TextTrimming.CharacterEllipsis, Margin=new Thickness(4,0,2,0) };
    private readonly TextBox query = new() { MaxLength=150, MinWidth=34, Padding=new Thickness(3,1,3,1), VerticalContentAlignment=VerticalAlignment.Center };
    private readonly TextBlock match = new() { FontSize=11, TextWrapping=TextWrapping.Wrap, Visibility=Visibility.Collapsed, Margin=new Thickness(1,1,1,0) };
    private readonly Button open, next, previous;
    private readonly Button? newSticky;
    private readonly SemaphoreSlim searchLock = new(1,1);
    private CoreWebView2Find? active;
    private CoreWebView2? searched;
    private long serial;
    private bool ready, disposed;

    internal WorkspaceQuickBar(Func<CoreWebView2?> document, Action<MemoWindowTarget>? createNote)
    {
        this.document=document;
        Margin=new Thickness(5,2,5,2);
        AutomationProperties.SetAutomationId(this,"WorkspaceQuickBar");
        if (createNote!=null)
        {
            newSticky=QuickToolControls.Button("새 스티커","새 스티커 메모 쓰기","QuickNewSticky",() =>
            {
                if (!CanUseDocument()) return;
                createNote(new(Guid.NewGuid().ToString("D"),true));
            },true);
            newSticky.ToolTip="개별 메모 창에 쓰면 계정 동기화 후 스티커 보드에 표시됩니다.";
            DockPanel.SetDock(newSticky,Dock.Left);
            actions.Children.Add(newSticky);
        }
        open=QuickToolControls.Button("현재 화면에서 찾기","현재 화면에서 찾기","QuickFindOpen",ShowFind);
        open.ToolTip="현재 열린 화면에서 보이는 글자를 찾습니다.";
        ToolTipService.SetShowOnDisabled(open,true);
        DockPanel.SetDock(open,Dock.Left);actions.Children.Add(open);
        info.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
        AutomationProperties.SetAutomationId(info,"QuickToolsConnection");
        AutomationProperties.SetLiveSetting(info,AutomationLiveSetting.Polite);
        Children.Add(actions);
        Children.Add(info);
        var close=QuickToolControls.Button("×","찾기 닫기","QuickFindClose",() => CloseFind(true));
        next=QuickToolControls.Button("↓","다음 일치 항목","QuickFindNext",() => Move(true));
        previous=QuickToolControls.Button("↑","이전 일치 항목","QuickFindPrevious",() => Move(false));
        var submit=QuickToolControls.Button("찾기","현재 화면 검색","QuickFindSubmit",() => _=FindAsync());
        foreach (var b in new[]{close,next,previous,submit}) { DockPanel.SetDock(b,Dock.Right);findRow.Children.Add(b); }
        query.SetResourceReference(Control.BackgroundProperty,"GeuttunBrushSurfaceSunken");
        query.SetResourceReference(Control.ForegroundProperty,"HabitText");
        query.SetResourceReference(Control.BorderBrushProperty,"HabitControlLine");
        query.SetResourceReference(TextBox.CaretBrushProperty,"HabitText");
        AutomationProperties.SetAutomationId(query,"QuickFindInput");AutomationProperties.SetName(query,"현재 화면에서 찾을 글자");
        query.ToolTip="현재 화면의 텍스트만 찾습니다. 저장된 전체 목록의 필터는 웹 화면에서 사용할 수 있어요.";
        findRow.Children.Add(WidgetInputHint.Wrap(query,"찾을 글자"));
        Children.Add(findRow);
        match.SetResourceReference(TextBlock.ForegroundProperty,"HabitMuted");
        AutomationProperties.SetAutomationId(match,"QuickFindCount");AutomationProperties.SetLiveSetting(match,AutomationLiveSetting.Polite);
        Children.Add(match);
        query.TextChanged += (_,_)=> { Stop();ShowMatch(""); };
        query.PreviewKeyDown += (_,e) =>
        {
            if (e.Key==Key.Enter && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
            { e.Handled=true;if (active!=null) Move(Keyboard.Modifiers!=ModifierKeys.Shift);else _=FindAsync(); }
            else if (e.Key==Key.Escape) { e.Handled=true;CloseFind(true); }
        };
        Availability(false);
    }
    internal void Availability(bool usable, bool failure = false)
    {
        ready=usable && !disposed;
        if (!ready) CloseFind(false);
        open.IsEnabled=ready;
        if (newSticky!=null) newSticky.IsEnabled=ready;
        info.Text=ready ? "" : failure ? "계정과 화면 연결을 확인해 주세요." : "계정 화면이 연결되면 사용할 수 있어요.";
        info.ToolTip=ready ? null : "계정과 화면이 연결되면 사용할 수 있어요.";
        info.Visibility=ready ? Visibility.Collapsed : Visibility.Visible;
    }
    private bool CanUseDocument()
    {
        if (!disposed && ready && document()!=null) return true;
        Availability(false,true);return false;
    }
    private void ShowFind()
    {
        if (!CanUseDocument()) return;
        actions.Visibility=Visibility.Collapsed;findRow.Visibility=Visibility.Visible;
        ShowMatch("");query.Focus();
    }
    private void CloseFind(bool focus)
    {
        Stop();query.Clear();ShowMatch("");
        findRow.Visibility=Visibility.Collapsed;actions.Visibility=Visibility.Visible;
        if (focus && ready) open.Focus();
    }
    private void ShowMatch(string value)
    {
        match.Text=value;match.Visibility=value.Length>0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private async Task FindAsync()
    {
        Stop();
        if (!CanUseDocument() || findRow.Visibility!=Visibility.Visible) return;
        var term=query.Text.Trim();
        if (term.Length==0) { ShowMatch("찾을 글자를 입력하세요.");query.Focus();return; }
        var ticket=serial;
        await searchLock.WaitAsync();
        CoreWebView2Find? started=null;
        try
        {
            if (ticket!=serial || document() is not { } core) return;
            var options=core.Environment.CreateFindOptions();
            options.FindTerm=term;options.SuppressDefaultFindDialog=true;options.ShouldHighlightAllMatches=true;
            started=core.Find;searched=core;active=started;
            started.MatchCountChanged+=OnMatches;started.ActiveMatchIndexChanged+=OnMatches;
            ShowMatch("현재 화면에서 찾는 중…");
            await started.StartAsync(options);
            if (ticket==serial && ReferenceEquals(core,document())) UpdateMatches();
        }
        catch (Exception error) when (BrowserError(error))
        {
            if (ticket==serial) { Stop();ShowMatch("이 화면에서 찾기를 사용할 수 없어요. 페이지의 검색을 이용해 주세요."); }
        }
        finally
        {
            // A closed bar or old document must not leave highlights after its pending StartAsync returns.
            if (ticket!=serial && started!=null) try { started.Stop(); } catch(Exception error) when (BrowserError(error)) {}
            searchLock.Release();
        }
    }
    private void Move(bool forward)
    {
        if (!CanUseDocument() || !ReferenceEquals(document(),searched) || active==null) return;
        try { if (forward) active.FindNext();else active.FindPrevious(); }
        catch(Exception e) when (BrowserError(e)) { Stop();ShowMatch("화면이 바뀌었어요. 다시 찾아주세요."); }
    }
    private void OnMatches(object? sender,object args) => UpdateMatches();
    private void UpdateMatches()
    {
        if (active==null || disposed || !ReferenceEquals(document(),searched)) return;
        try
        {
            var count=active.MatchCount;
            previous.IsEnabled=next.IsEnabled=count>1;
            var index=active.ActiveMatchIndex;
            ShowMatch(count==0 ? "현재 화면에 일치하는 글자가 없어요." :
                index<1 || index>count ? $"일치 {count}개" : $"일치 {count}개 · {index}번째");
        }
        catch(Exception error) when (BrowserError(error)) { Stop();ShowMatch("다시 찾아주세요."); }
    }
    private static bool BrowserError(Exception error) => error is COMException or InvalidOperationException or NotSupportedException or NotImplementedException or ArgumentException;
    private void Stop()
    {
        serial++;
        var old=active;active=null;searched=null;
        previous.IsEnabled=next.IsEnabled=false;
        if (old==null) return;
        try { old.MatchCountChanged-=OnMatches;old.ActiveMatchIndexChanged-=OnMatches;old.Stop(); }
        catch(Exception error) when (BrowserError(error)) {}
    }
    public void Dispose() { disposed=true;Availability(false); }
}
