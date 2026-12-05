using System.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Rehearse.Features.SongDetail.Tabs;

namespace Rehearse.Features.SongDetail;

/// <summary>
/// Drives Chromium-style horizontal tab drag reordering on a <see cref="TabStrip"/> using direct
/// pointer capture and animated <see cref="TranslateTransform"/> offsets, committing the collection
/// move only after the tabs settle into their final slots.
/// </summary>
internal sealed class TabStripDragReorderController : IDisposable
{
    private enum DragPhase
    {
        None,
        Dragging,
        Settling
    }

    private const double _dragThresholdPx = 5.0;
    private const double _neighborEaseTimeConstantMs = 45.0;
    private const double _settleEaseTimeConstantMs = 35.0;
    private const double _firstFrameMs = 16.0;
    private const double _maxFrameStepMs = 64.0;
    private const double _settleEpsilonPx = 0.5;
    private const double _autoScrollEdgePx = 36.0;
    private const double _maxAutoScrollPxPerSec = 420.0;
    private const int _draggedTabZIndex = 100;
    private const string _draggingClass = "dragging";

    private readonly TabStrip _tabStrip;
    private readonly ScrollViewer _scrollViewer;
    private readonly Func<SongTabViewModel, bool> _isDraggable;
    private readonly Action<SongTabViewModel, int> _onCommitMove;
    private readonly Action<SongTabViewModel> _onDoubleClickTab;

    private DragPhase _phase;
    private SongTabViewModel? _pendingTab;
    private double _pressContentX;
    private double _lastViewportX;
    private IPointer? _capturedPointer;
    private TopLevel? _hookedTopLevel;

    private TabDragReorderLayout? _layout;
    private SongTabViewModel? _draggedTab;
    private int _firstDraggableCollectionIndex;
    private TabStripItem[] _containers = [];
    private TranslateTransform[] _transforms = [];
    private double[] _currentOffsets = [];
    private bool _commitOnSettle;

    private bool _isFrameScheduled;
    private double _lastFrameMs;

    private static double NowMs => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    public TabStripDragReorderController(
        TabStrip tabStrip,
        ScrollViewer scrollViewer,
        Func<SongTabViewModel, bool> isDraggable,
        Action<SongTabViewModel, int> onCommitMove,
        Action<SongTabViewModel> onDoubleClickTab)
    {
        _tabStrip = tabStrip;
        _scrollViewer = scrollViewer;
        _isDraggable = isDraggable;
        _onCommitMove = onCommitMove;
        _onDoubleClickTab = onDoubleClickTab;

        _tabStrip.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        _tabStrip.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        _tabStrip.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        _tabStrip.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
        _tabStrip.Unloaded += OnTabStripUnloaded;
    }

    public void Dispose()
    {
        CancelImmediately();

        _tabStrip.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        _tabStrip.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
        _tabStrip.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
        _tabStrip.RemoveHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost);
        _tabStrip.Unloaded -= OnTabStripUnloaded;
    }

    private void OnTabStripUnloaded(object? sender, RoutedEventArgs e)
    {
        CancelImmediately();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_scrollViewer).Properties.IsLeftButtonPressed)
            return;

        var tabItem = FindTabStripItem(e.Source as Visual);
        if (tabItem?.DataContext is not SongTabViewModel tab)
            return;

        if (e.ClickCount == 2 && _isDraggable(tab))
        {
            e.Handled = true;
            _pendingTab = null;
            _onDoubleClickTab(tab);
            return;
        }

        if (e.ClickCount != 1 || !_isDraggable(tab))
            return;

        if (_phase == DragPhase.Settling)
            CompleteSettleImmediately();

        _pendingTab = tab;
        _pressContentX = GetContentX(e);
        _lastViewportX = e.GetPosition(_scrollViewer).X;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_phase == DragPhase.None)
        {
            if (_pendingTab == null)
                return;

            if (!e.GetCurrentPoint(_scrollViewer).Properties.IsLeftButtonPressed)
            {
                _pendingTab = null;
                return;
            }

            var currentContentX = GetContentX(e);
            if (Math.Abs(currentContentX - _pressContentX) < _dragThresholdPx)
                return;

            var tab = _pendingTab;
            _pendingTab = null;

            if (!TryBeginDrag(tab, e.Pointer))
                return;

            _lastViewportX = e.GetPosition(_scrollViewer).X;
            ApplyDragPosition(currentContentX - _pressContentX);
            return;
        }

        if (_phase != DragPhase.Dragging)
            return;

        if (!e.GetCurrentPoint(_scrollViewer).Properties.IsLeftButtonPressed)
        {
            BeginSettle(commit: true);
            return;
        }

        _lastViewportX = e.GetPosition(_scrollViewer).X;
        ApplyDragPosition(GetContentX(e) - _pressContentX);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pendingTab = null;

        if (_phase == DragPhase.Dragging)
            BeginSettle(commit: true);
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _pendingTab = null;

        if (_phase == DragPhase.Dragging)
            BeginSettle(commit: false);
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_phase == DragPhase.Dragging && e.Key == Key.Escape)
        {
            e.Handled = true;
            BeginSettle(commit: false);
        }
    }

    private bool TryBeginDrag(SongTabViewModel draggedTab, IPointer pointer)
    {
        var containers = new List<TabStripItem>();
        var slots = new List<TabDragReorderLayout.TabSlot>();
        var firstCollectionIndex = -1;
        var draggedLocalIndex = -1;

        for (var i = 0; i < _tabStrip.ItemCount; i++)
        {
            if (_tabStrip.ContainerFromIndex(i) is not TabStripItem item
                || item.DataContext is not SongTabViewModel tab
                || !_isDraggable(tab))
                continue;

            var topLeft = item.TranslatePoint(new Point(0, 0), _tabStrip);
            if (topLeft == null)
                continue;

            if (firstCollectionIndex < 0)
                firstCollectionIndex = i;

            if (tab == draggedTab)
                draggedLocalIndex = containers.Count;

            containers.Add(item);
            slots.Add(new TabDragReorderLayout.TabSlot(topLeft.Value.X, item.Bounds.Width));
        }

        if (draggedLocalIndex < 0 || containers.Count < 2)
            return false;

        _layout = new TabDragReorderLayout(slots, draggedLocalIndex);
        _draggedTab = draggedTab;
        _firstDraggableCollectionIndex = firstCollectionIndex;
        _containers = containers.ToArray();
        _transforms = new TranslateTransform[_containers.Length];
        _currentOffsets = new double[_containers.Length];

        for (var i = 0; i < _containers.Length; i++)
        {
            var transform = new TranslateTransform();
            _transforms[i] = transform;
            _containers[i].RenderTransform = transform;
        }

        var draggedContainer = _containers[draggedLocalIndex];
        draggedContainer.ZIndex = _draggedTabZIndex;
        draggedContainer.Classes.Add(_draggingClass);

        _phase = DragPhase.Dragging;
        _capturedPointer = pointer;
        pointer.Capture(_tabStrip);

        _hookedTopLevel = TopLevel.GetTopLevel(_tabStrip);
        _hookedTopLevel?.AddHandler(InputElement.KeyDownEvent, OnTopLevelKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);

        return true;
    }

    private void ApplyDragPosition(double rawDeltaX)
    {
        if (_layout == null)
            return;

        var targetChanged = _layout.UpdateDrag(rawDeltaX);
        var fromIdx = _layout.FromIndex;
        _currentOffsets[fromIdx] = _layout.DraggedOffsetX;
        _transforms[fromIdx].X = _layout.DraggedOffsetX;

        if (targetChanged || ComputeAutoScrollVelocity() != 0)
            EnsureFrameLoop(resetClock: true);
    }

    private void BeginSettle(bool commit)
    {
        if (_phase != DragPhase.Dragging || _layout == null)
            return;

        // Transition phase before releasing capture so PointerCaptureLost doesn't treat this as a cancel.
        _phase = DragPhase.Settling;
        _commitOnSettle = commit;

        if (!commit)
            _layout.ResetTarget();

        UnhookTopLevel();
        ReleasePointerCapture();

        if (TopLevel.GetTopLevel(_tabStrip) == null)
        {
            CompleteSettleImmediately();
            return;
        }

        EnsureFrameLoop(resetClock: true);
    }

    private void EnsureFrameLoop(bool resetClock)
    {
        if (_isFrameScheduled)
            return;

        var topLevel = TopLevel.GetTopLevel(_tabStrip);
        if (topLevel == null)
        {
            if (_phase == DragPhase.Settling)
                CompleteSettleImmediately();
            return;
        }

        _isFrameScheduled = true;
        if (resetClock)
            _lastFrameMs = 0;
        topLevel.RequestAnimationFrame(OnAnimationFrame);
    }

    private void OnAnimationFrame(TimeSpan _)
    {
        _isFrameScheduled = false;

        if (_phase == DragPhase.None || _layout == null)
            return;

        var nowMs = NowMs;
        var dtMs = _lastFrameMs == 0
            ? _firstFrameMs
            : Math.Clamp(nowMs - _lastFrameMs, 0, _maxFrameStepMs);
        _lastFrameMs = nowMs;

        var isAutoScrolling = false;
        if (_phase == DragPhase.Dragging)
        {
            var scrollVelocity = ComputeAutoScrollVelocity();
            if (scrollVelocity != 0)
            {
                var maxScrollX = Math.Max(0, _scrollViewer.Extent.Width - _scrollViewer.Viewport.Width);
                var nextOffsetX = Math.Clamp(_scrollViewer.Offset.X + scrollVelocity * (dtMs / 1000.0), 0, maxScrollX);
                if (Math.Abs(nextOffsetX - _scrollViewer.Offset.X) > 0.01)
                {
                    _scrollViewer.Offset = new Vector(nextOffsetX, _scrollViewer.Offset.Y);
                    var currentContentX = _lastViewportX + nextOffsetX;
                    _layout.UpdateDrag(currentContentX - _pressContentX);
                    var fromIdx = _layout.FromIndex;
                    _currentOffsets[fromIdx] = _layout.DraggedOffsetX;
                    _transforms[fromIdx].X = _layout.DraggedOffsetX;
                    isAutoScrolling = true;
                }
            }
        }

        var tauMs = _phase == DragPhase.Settling ? _settleEaseTimeConstantMs : _neighborEaseTimeConstantMs;
        var alpha = 1.0 - Math.Exp(-dtMs / tauMs);
        var anyMoving = false;

        for (var i = 0; i < _containers.Length; i++)
        {
            if (_phase == DragPhase.Dragging && i == _layout.FromIndex)
                continue;

            var targetX = _layout.GetSettledOffsetX(i);
            var diff = targetX - _currentOffsets[i];
            if (Math.Abs(diff) <= _settleEpsilonPx)
            {
                _currentOffsets[i] = targetX;
            }
            else
            {
                _currentOffsets[i] += diff * alpha;
                anyMoving = true;
            }

            _transforms[i].X = _currentOffsets[i];
        }

        if (_phase == DragPhase.Settling && !anyMoving)
        {
            CompleteSettleImmediately();
            return;
        }

        if (anyMoving || isAutoScrolling)
            EnsureFrameLoop(resetClock: false);
    }

    private void CompleteSettleImmediately()
    {
        var draggedTab = _draggedTab;
        var fromIndex = _layout?.FromIndex ?? -1;
        var targetIndex = _layout?.TargetIndex ?? -1;
        var targetCollectionIndex = _firstDraggableCollectionIndex + targetIndex;
        var shouldCommit = _commitOnSettle && draggedTab != null && targetIndex != fromIndex;

        ClearDragVisualsAndState();

        if (shouldCommit)
            _onCommitMove(draggedTab!, targetCollectionIndex);
    }

    public void CancelImmediately()
    {
        _pendingTab = null;
        UnhookTopLevel();
        ReleasePointerCapture();
        ClearDragVisualsAndState();
    }

    private void ClearDragVisualsAndState()
    {
        for (var i = 0; i < _containers.Length; i++)
        {
            _containers[i].RenderTransform = null;
            _containers[i].ZIndex = 0;
            _containers[i].Classes.Remove(_draggingClass);
        }

        _phase = DragPhase.None;
        _layout = null;
        _draggedTab = null;
        _containers = [];
        _transforms = [];
        _currentOffsets = [];
        _commitOnSettle = false;
        _isFrameScheduled = false;
    }

    private double ComputeAutoScrollVelocity()
    {
        var viewportWidth = _scrollViewer.Viewport.Width;
        var maxScrollX = _scrollViewer.Extent.Width - viewportWidth;
        if (maxScrollX <= 1 || viewportWidth <= 0)
            return 0;

        if (_lastViewportX < _autoScrollEdgePx && _scrollViewer.Offset.X > 0)
        {
            var intensity = Math.Clamp((_autoScrollEdgePx - _lastViewportX) / _autoScrollEdgePx, 0, 1);
            return -_maxAutoScrollPxPerSec * intensity;
        }

        if (_lastViewportX > viewportWidth - _autoScrollEdgePx && _scrollViewer.Offset.X < maxScrollX)
        {
            var intensity = Math.Clamp((_lastViewportX - (viewportWidth - _autoScrollEdgePx)) / _autoScrollEdgePx, 0, 1);
            return _maxAutoScrollPxPerSec * intensity;
        }

        return 0;
    }

    private double GetContentX(PointerEventArgs e)
    {
        return e.GetPosition(_scrollViewer).X + _scrollViewer.Offset.X;
    }

    private static TabStripItem? FindTabStripItem(Visual? source)
    {
        if (source is TabStripItem item)
            return item;

        return source?.FindAncestorOfType<TabStripItem>();
    }

    private void UnhookTopLevel()
    {
        if (_hookedTopLevel == null)
            return;

        _hookedTopLevel.RemoveHandler(InputElement.KeyDownEvent, OnTopLevelKeyDown);
        _hookedTopLevel = null;
    }

    private void ReleasePointerCapture()
    {
        var pointer = _capturedPointer;
        _capturedPointer = null;
        if (pointer?.Captured == _tabStrip)
            pointer.Capture(null);
    }
}
