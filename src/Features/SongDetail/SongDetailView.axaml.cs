using System.Windows.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.VisualTree;
using Rehearse.Enums;

namespace Rehearse.Features.SongDetail;

public partial class SongDetailView : ReactiveUserControl<SongDetailViewModel>
{
    public SongDetailView()
    {
        InitializeComponent();

        AddHandler(PointerPressedEvent, OnContentPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.FindControl<Thumb>("SidebarResizer")?
            .AddHandler(PointerMovedEvent, OnSidebarResizerPointerMoved, handledEventsToo: true);
        this.FindControl<Thumb>("TransportResizer")?
            .AddHandler(PointerMovedEvent, OnTransportResizerPointerMoved, handledEventsToo: true);

        var tabStrip = this.FindControl<TabStrip>("SongTabsStrip");
        var tabScrollViewer = this.FindControl<ScrollViewer>("SongTabsScrollViewer");
        if (tabStrip != null && tabScrollViewer != null)
        {
            _ = new TabStripDragReorderController(
                tabStrip,
                tabScrollViewer,
                isDraggable: tab => tab.Media != null && !tab.IsRenaming,
                onCommitMove: (tab, targetIndex) => ViewModel?.MoveTab(tab, targetIndex),
                onDoubleClickTab: tab => ((ICommand)tab.BeginRenameCommand).Execute(null));
        }
    }

    private void OnSidebarResizerDragStarted(object? sender, VectorEventArgs e)
    {
        ViewModel?.BeginSidebarResize();
    }

    // Track pointer position relative to the stationary MainContentGrid so collapsing and
    // reopening the sidebar mid-drag never feeds back through the moving Thumb's local coords.
    private void OnSidebarResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is not { IsDraggingSidebar: true } viewModel)
            return;

        var contentGrid = this.FindControl<Grid>("MainContentGrid");
        if (contentGrid == null)
            return;

        var resizerHalfWidth = sender is Control resizer ? resizer.Bounds.Width / 2 : 0;
        var desiredWidth = contentGrid.Bounds.Width - e.GetPosition(contentGrid).X - resizerHalfWidth;
        viewModel.UpdateSidebarDragWidth(desiredWidth);
    }

    private void OnSidebarResizerDragCompleted(object? sender, VectorEventArgs e)
    {
        ViewModel?.EndSidebarResize();
    }

    private void OnTransportResizerDragStarted(object? sender, VectorEventArgs e)
    {
        var transportBar = this.FindControl<Border>("TransportBarBorder");
        ViewModel?.BeginTransportBarDrag(transportBar?.Bounds.Height ?? 0);
    }

    // Track pointer position relative to the stationary RootLayoutGrid so collapsing and
    // reopening the transport bar mid-drag never feeds back through the moving Thumb's local coords.
    private void OnTransportResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is not { IsDraggingTransportBar: true } viewModel)
            return;

        var rootGrid = this.FindControl<Grid>("RootLayoutGrid");
        if (rootGrid == null)
            return;

        var resizerHalfHeight = sender is Control resizer ? resizer.Bounds.Height / 2 : 0;
        var desiredHeight = rootGrid.Bounds.Height - e.GetPosition(rootGrid).Y - resizerHalfHeight;
        viewModel.UpdateTransportBarDragHeight(desiredHeight);
    }

    private void OnTransportResizerDragCompleted(object? sender, VectorEventArgs e)
    {
        ViewModel?.EndTransportBarDrag();
    }

    private void OnSplitPaneResizerDragDelta(object? sender, VectorEventArgs e)
    {
        ViewModel?.ResizeSplitPane(-e.Vector.X);
    }

    private void OnSplitPaneResizerDragCompleted(object? sender, VectorEventArgs e)
    {
        ViewModel?.CommitSplitPaneWidth();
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
}
