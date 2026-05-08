using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.VisualTree;
using Rehearse.Features.SongDetail.Tabs;
using Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

namespace Rehearse.Features.SongDetail;

public partial class SongDetailView : ReactiveUserControl<SongDetailViewModel>
{
    private SongTabViewModel? _draggedTab;
    private SongTabViewModel? _indicatedTab;

    public SongDetailView()
    {
        InitializeComponent();
    }

    private void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: SongTabViewModel tab })
            return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2 && tab.Media != null && !tab.IsRenaming)
        {
            e.Handled = true;
            _draggedTab = null;
            ((ICommand)tab.BeginRenameCommand).Execute(null);
            return;
        }

        if (tab.Media == null || tab.IsRenaming)
            return;
        _draggedTab = tab;
    }

    private async void OnTabPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_draggedTab == null)
            return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
        {
            _draggedTab = null;
            return;
        }

        var tab = _draggedTab;
        _draggedTab = null;

        // Hide native video HWNDs before the Win32 DnD modal loop and the subsequent
        // ItemsControl visual-tree rearrangement. Both WebView2 and VLC stop repainting
        // correctly when their container is briefly detached from the visual tree.
        var ytViews = this.GetVisualDescendants().OfType<YouTubeVideoPlayerView>().ToList();
        var localViews = this.GetVisualDescendants().OfType<LocalVideoPlayerView>().ToList();
        foreach (var v in ytViews) v.SetWebViewSuppressed(true);
        foreach (var v in localViews) v.SetVideoSuppressed(true);

        var data = new DataObject();
        data.Set("tab", tab);
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);

        ClearDropIndicators();
        foreach (var v in ytViews) v.SetWebViewSuppressed(false);
        foreach (var v in localViews) v.SetVideoSuppressed(false);
    }

    // Per-tab handler — fires when cursor is directly over a tab's panel.
    private void OnTabDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: SongTabViewModel targetTab } control
            || targetTab.Media == null
            || !e.Data.Contains("tab"))
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        e.DragEffects = DragDropEffects.Move;

        if (e.Data.Get("tab") is not SongTabViewModel sourceTab || sourceTab == targetTab)
        {
            // Hovering over the dragged tab — keep cursor valid but show no indicator.
            ClearDropIndicators();
            return;
        }

        var insertBefore = e.GetPosition(control).X < control.Bounds.Width / 2;
        UpdateInsertIndicator(targetTab, insertBefore, sourceTab);
    }

    // Per-tab handler — fires when the cursor drops onto a specific tab panel.
    private void OnTabDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: SongTabViewModel targetTab } control
            || !e.Data.Contains("tab")
            || e.Data.Get("tab") is not SongTabViewModel sourceTab
            || sourceTab == targetTab
            || targetTab.Media == null)
            return;

        var insertBefore = e.GetPosition(control).X < control.Bounds.Width / 2;
        ViewModel?.ReorderTab(sourceTab, targetTab, insertBefore);
    }

    // ScrollViewer handler — catches cursor in the gaps between tabs.
    private void OnTabStripDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains("tab") ? DragDropEffects.Move : DragDropEffects.None;
    }

    // ScrollViewer handler — drop in a gap uses the last indicator state.
    private void OnTabStripDrop(object? sender, DragEventArgs e)
    {
        if (_indicatedTab == null
            || !e.Data.Contains("tab")
            || e.Data.Get("tab") is not SongTabViewModel sourceTab)
            return;

        var insertBefore = _indicatedTab.IsDropBefore;
        ViewModel?.ReorderTab(sourceTab, _indicatedTab, insertBefore);
    }

    // Normalises the indicator to a canonical position so there is never more than one
    // visible edge at a time. The indicator always lives on the RIGHT edge of the tab
    // immediately to the LEFT of the insertion point. The only exception is when inserting
    // before the very first media tab, where there is no left-side tab: the indicator
    // falls on the LEFT edge of the first tab instead.
    private void UpdateInsertIndicator(SongTabViewModel targetTab, bool insertBefore, SongTabViewModel sourceTab)
    {
        SongTabViewModel indicatorTab;
        bool showAfter;

        if (insertBefore)
        {
            var prevTab = GetPreviousMediaTab(targetTab, sourceTab);
            if (prevTab != null)
            {
                indicatorTab = prevTab;
                showAfter = true;
            }
            else
            {
                // No eligible predecessor — left edge of the first media tab.
                indicatorTab = targetTab;
                showAfter = false;
            }
        }
        else
        {
            indicatorTab = targetTab;
            showAfter = true;
        }

        // Skip redundant updates to avoid unnecessary reactive notifications.
        if (_indicatedTab == indicatorTab && indicatorTab.IsDropAfter == showAfter)
            return;

        ClearDropIndicators();
        _indicatedTab = indicatorTab;
        if (showAfter)
            indicatorTab.IsDropAfter = true;
        else
            indicatorTab.IsDropBefore = true;
    }

    // Returns the nearest media tab before `tab` that is not the tab being dragged.
    private SongTabViewModel? GetPreviousMediaTab(SongTabViewModel tab, SongTabViewModel source)
    {
        var tabs = ViewModel?.SongTabViewModels;
        if (tabs == null)
            return null;
        var idx = tabs.IndexOf(tab);
        for (var i = idx - 1; i >= 0; i--)
        {
            if (tabs[i].Media != null && tabs[i] != source)
                return tabs[i];
        }
        return null;
    }

    private void ClearDropIndicators()
    {
        if (_indicatedTab == null)
            return;
        _indicatedTab.IsDropBefore = false;
        _indicatedTab.IsDropAfter = false;
        _indicatedTab = null;
    }
}
