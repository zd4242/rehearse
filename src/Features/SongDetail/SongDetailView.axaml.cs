using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.VisualTree;
using Rehearse.Enums;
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

        AddHandler(PointerPressedEvent, OnContentPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    // The handle sits on the sidebar's left edge, so dragging left widens it.
    private void OnSidebarResizerDragDelta(object? sender, VectorEventArgs e)
    {
        ViewModel?.ResizeSidebar(-e.Vector.X);
    }

    private void OnSidebarResizerDragCompleted(object? sender, VectorEventArgs e)
    {
        ViewModel?.CommitSidebarWidth();
    }

    private void OnSplitPaneResizerDragDelta(object? sender, VectorEventArgs e)
    {
        ViewModel?.ResizeSplitPane(-e.Vector.X);
    }

    private void OnSplitPaneResizerDragCompleted(object? sender, VectorEventArgs e)
    {
        ViewModel?.CommitSplitPaneWidth();
    }

    // The home tab has no media, so none of the tab actions apply to it.
    private void OnTabContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is ContextMenu { DataContext: SongTabViewModel { Media: null } })
            e.Cancel = true;
    }

    // Tunnels so it runs before any child handles the press. Clicks on the native video surface
    // never reach Avalonia, but anything else outside the split pane returns focus to the primary.
    private void OnContentPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { IsSplitActive: true } viewModel || e.Source is not Visual source)
            return;

        var splitPaneHost = this.FindControl<Grid>("SplitPaneHost");
        viewModel.ActivePane = splitPaneHost != null && splitPaneHost.IsVisualAncestorOf(source)
            ? SplitPane.Secondary
            : SplitPane.Primary;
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
        UpdateInsertIndicator(targetTab, insertBefore, sourceTab, control);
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

    // Normalises the indicator to a canonical position so the same insertion point always
    // resolves to one anchor: the RIGHT edge of the tab immediately to the LEFT of the
    // insertion point. The only exception is inserting before the very first media tab,
    // where there is no left-side tab and the indicator falls on the LEFT edge of the first
    // tab instead. The visual line itself is a single overlay positioned in code so it can
    // sit centred on the actual gap, not pinned inside any one tab's content bounds.
    private void UpdateInsertIndicator(SongTabViewModel targetTab, bool insertBefore, SongTabViewModel sourceTab, Control targetControl)
    {
        SongTabViewModel indicatorTab;
        Control indicatorControl;
        bool showAfter;

        if (insertBefore)
        {
            var prevTab = GetPreviousMediaTab(targetTab, sourceTab);
            if (prevTab != null)
            {
                indicatorTab = prevTab;
                indicatorControl = FindTabContainer(prevTab) ?? targetControl;
                showAfter = true;
            }
            else
            {
                // No eligible predecessor — left edge of the first media tab.
                indicatorTab = targetTab;
                indicatorControl = targetControl;
                showAfter = false;
            }
        }
        else
        {
            indicatorTab = targetTab;
            indicatorControl = targetControl;
            showAfter = true;
        }

        // Skip redundant updates to avoid unnecessary reactive notifications.
        if (_indicatedTab == indicatorTab && indicatorTab.IsDropAfter == showAfter)
        {
            // Still reposition — the underlying tab may have moved if the list scrolled.
            PositionTabDropIndicator(indicatorControl, showAfter);
            return;
        }

        ClearDropIndicators();
        _indicatedTab = indicatorTab;
        if (showAfter)
            indicatorTab.IsDropAfter = true;
        else
            indicatorTab.IsDropBefore = true;

        PositionTabDropIndicator(indicatorControl, showAfter);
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
        if (_indicatedTab != null)
        {
            _indicatedTab.IsDropBefore = false;
            _indicatedTab.IsDropAfter = false;
            _indicatedTab = null;
        }
        var indicator = this.FindControl<Border>("TabDropIndicator");
        if (indicator != null)
            indicator.IsVisible = false;
    }

    // Locates the TabStripItem (the realised container) for a tab view model.
    private TabStripItem? FindTabContainer(SongTabViewModel tab)
    {
        var strip = this.FindControl<TabStrip>("SongTabsStrip");
        if (strip == null)
            return null;
        return strip.GetVisualDescendants().OfType<TabStripItem>()
            .FirstOrDefault(item => item.DataContext == tab);
    }

    // Positions the single overlay drop indicator so it visually straddles the gap between
    // the indicator-carrying tab and its neighbour (or sits on the leading edge of the first
    // tab when there is no predecessor). The indicator is 2px wide, so a left margin of
    // (gap-centre - 1) centres it exactly on the boundary.
    private void PositionTabDropIndicator(Control anchorControl, bool showAfter)
    {
        var indicator = this.FindControl<Border>("TabDropIndicator");
        if (indicator?.Parent is not Control overlayHost)
            return;

        var topLeft = anchorControl.TranslatePoint(new Point(0, 0), overlayHost);
        if (topLeft == null)
            return;

        // TabStripItem.Margin is "0,0,4,0", so the visible gap to the right of each tab
        // is 4px. Half of that (2px) is the gap centre relative to the tab's right edge.
        const double GapHalf = 2.0;
        const double IndicatorHalfWidth = 1.0;

        double centreX = showAfter
            ? topLeft.Value.X + anchorControl.Bounds.Width + GapHalf
            : topLeft.Value.X; // leading edge of the first tab
        indicator.Margin = new Thickness(centreX - IndicatorHalfWidth, 0, 0, 0);
        indicator.IsVisible = true;
    }
}
