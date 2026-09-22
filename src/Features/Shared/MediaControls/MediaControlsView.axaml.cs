using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI;
using Rehearse.Models;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaControlsView : ReactiveUserControl<MediaControlsViewModel>
{
    private const string _dragPayloadKey = "loopItem";

    private bool _rowHovering = false;
    private ILoopItem? _draggedItem;
    private ILoopItem? _indicatedItem; // section/group whose IsDropBefore/After is set
    private LoopSectionGroup? _indicatedDropIntoGroup; // group with IsDropInto highlight
    private Point _pressPoint;
    private const double _dragThreshold = 4.0;

    private DispatcherTimer? _dragAutoScrollTimer;
    private double _dragCursorY = double.NaN;
    private int _dragCursorUpdatedTick;
    private const double _autoScrollEdgeSize = 32.0;
    private const double _autoScrollMaxStep = 12.0;
    private const int _autoScrollStaleMs = 120;

    public MediaControlsView()
    {
        InitializeComponent();

        var timeline = this.FindControl<VideoTimelineControl>("Timeline")!;
        timeline.SeekRequested += (_, time) => ViewModel?.Seek(time);
        timeline.LoopSectionClicked += (_, section) => ViewModel?.SeekToLoopSection(section);
        timeline.PreviewedSectionsChanged += (_, sections) =>
        {
            if (sections == null && _rowHovering) return;
            if (ViewModel is { } vm)
                vm.LoopingManager.PreviewedLoopSections = BuildPreviewList(vm, sections);
        };
        timeline.StartTimeWheelRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm) await vm.AdjustActiveLoopStartTime(delta);
        };
        timeline.EndTimeWheelRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm) await vm.AdjustActiveLoopEndTime(delta);
        };
        timeline.StartTimeDragMoved += (_, time) =>
        {
            if (ViewModel?.IsLocked == true) return;
            if (ViewModel?.LoopingManager.SelectedLoopSections.Count != 1) return;
            var section = ViewModel.LoopingManager.SelectedLoopSections[0];
            if (section.EndTime.HasValue)
                time = TimeSpan.FromSeconds(Math.Min(time.TotalSeconds, section.EndTime.Value.TotalSeconds - 0.5));
            section.StartTime = time;
            ViewModel.RequestBoundaryAudioPreview(section, BoundaryEdge.Start);
        };
        timeline.EndTimeDragMoved += (_, time) =>
        {
            if (ViewModel?.IsLocked == true) return;
            if (ViewModel?.LoopingManager.SelectedLoopSections.Count != 1) return;
            var section = ViewModel.LoopingManager.SelectedLoopSections[0];
            if (section.StartTime.HasValue)
                time = TimeSpan.FromSeconds(Math.Max(time.TotalSeconds, section.StartTime.Value.TotalSeconds + 0.5));
            section.EndTime = time;
            ViewModel.RequestBoundaryAudioPreview(section, BoundaryEdge.End);
        };
        timeline.MarkerDragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm) await vm.SaveLoopSectionTimeAsync();
        };

        this.WhenActivated(d =>
        {
            bool initialized = false;
            this.WhenAnyValue(x => x.ViewModel)
                .Subscribe(vm =>
                {
                    if (vm is null || initialized) return;
                    initialized = true;

                    vm.ZoomToSelectedLoopCommand
                        .Subscribe(_ => timeline.ToggleZoomToSelection())
                        .DisposeWith(d);

                    bool svInitialized = false;
                    bool suppress = false;

                    vm.AutoTrackSelectionWrapper = action =>
                    {
                        // On first call, find the ScrollViewer and intercept RequestBringIntoView so
                        // programmatic selection during playback doesn't auto-scroll the list.
                        if (!svInitialized)
                        {
                            svInitialized = true;
                            var sv = this.FindControl<ScrollViewer>("LoopItemsScrollViewer");
                            sv?.AddHandler(
                                RequestBringIntoViewEvent,
                                (_, e) => { if (suppress) e.Handled = true; },
                                RoutingStrategies.Bubble);
                        }

                        suppress = true;
                        action();
                        Dispatcher.UIThread.Post(() => suppress = false, DispatcherPriority.Background);
                    };

                    d.Add(Disposable.Create(() => vm.AutoTrackSelectionWrapper = null));
                })
                .DisposeWith(d);
        });
    }

    // ---------- Hover preview (for timeline highlight) ----------

    private static IReadOnlyList<LoopSection>? BuildPreviewList(MediaControlsViewModel vm, IReadOnlyList<LoopSection>? incoming)
    {
        if (incoming == null) return null;
        if (!vm.LoopingManager.MultiLoopSectionModeActive) return incoming;
        return [.. vm.LoopingManager.SelectedLoopSections.Concat(incoming).Distinct()];
    }

    // ---------- Section row interactions ----------

    private void OnLoopSectionItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } viewModel) return;
        if (sender is not Control { DataContext: LoopSection section } control) return;
        if (section.IsRenaming) return;
        var point = e.GetCurrentPoint(control);
        if (!point.Properties.IsLeftButtonPressed) return;

        // Don't intercept clicks on the checkbox or hover buttons — let those propagate.
        if (e.Source is Visual src && IsClickOnInteractiveDescendant(src, control))
            return;

        _draggedItem = section;
        _pressPoint = e.GetPosition(this);

        // Selection
        var multi = viewModel.LoopingManager.MultiLoopSectionModeActive;
        var selected = viewModel.LoopingManager.SelectedLoopSections;
        if (multi)
        {
            if (selected.Contains(section))
                selected.Remove(section);
            else
                selected.Add(section);
        }
        else
        {
            var alreadyOnly = selected.Count == 1 && selected[0] == section;
            if (alreadyOnly)
            {
                viewModel.SeekToLoopSection(section);
            }
            else
            {
                selected.Clear();
                selected.Add(section);
            }
        }
    }

    private static bool IsClickOnInteractiveDescendant(Visual source, Control row)
    {
        // Walk up from the source toward the row; if we hit a Button or CheckBox first, the
        // click is targeted at that control and the row selection should not fire.
        Visual? v = source;
        while (v != null && v != row)
        {
            if (v is Button or CheckBox)
                return true;
            v = v.GetVisualParent();
        }
        return false;
    }

    private async void OnLoopSectionItemPointerMoved(object? sender, PointerEventArgs e)
        => await TryStartDrag(e);

    private void OnSectionCheckBoxClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: LoopSection section }) return;
        if (ViewModel is not { } vm) return;

        var selected = vm.LoopingManager.SelectedLoopSections;
        if (selected.Contains(section))
            selected.Remove(section);
        else
            selected.Add(section);
    }

    // ---------- Group row interactions ----------

    private void OnGroupHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSectionGroup group } control) return;
        if (group.IsRenaming) return;
        var point = e.GetCurrentPoint(control);
        if (!point.Properties.IsLeftButtonPressed) return;

        if (e.Source is Visual src && IsClickOnInteractiveDescendant(src, control))
            return;

        _draggedItem = group;
        _pressPoint = e.GetPosition(this);
    }

    private async void OnGroupHeaderPointerMoved(object? sender, PointerEventArgs e)
        => await TryStartDrag(e);

    private void OnGroupCheckBoxClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: LoopSectionGroup group }) return;
        if (ViewModel is not { } vm) return;

        var selected = vm.LoopingManager.SelectedLoopSections;
        // If currently any group sections are selected, deselect all; else select all.
        bool anySelected = group.Sections.Any(s => selected.Contains(s));
        if (anySelected)
        {
            foreach (var s in group.Sections.ToList())
                selected.Remove(s);
        }
        else
        {
            foreach (var s in group.Sections)
                if (!selected.Contains(s))
                    selected.Add(s);
        }
    }

    // ---------- Drag start ----------

    private async Task TryStartDrag(PointerEventArgs e)
    {
        if (_draggedItem == null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _draggedItem = null;
            return;
        }

        var current = e.GetPosition(this);
        var dx = current.X - _pressPoint.X;
        var dy = current.Y - _pressPoint.Y;
        if (dx * dx + dy * dy < _dragThreshold * _dragThreshold)
            return;

        var item = _draggedItem;
        _draggedItem = null;

        var data = new DataObject();
        data.Set(_dragPayloadKey, item);
        StartDragAutoScroll();
        try
        {
            await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
        }
        finally
        {
            StopDragAutoScroll();
            ClearDropIndicators();
        }
    }

    // ---------- Drag over / drop handlers ----------

    // Section row: before/after based on cursor Y within the row.
    private void OnLoopSectionDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSection targetSection } control
            || !e.Data.Contains(_dragPayloadKey)
            || e.Data.Get(_dragPayloadKey) is not ILoopItem source
            || ReferenceEquals(source, targetSection))
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        // Groups can only land at the top level. If the target section is nested inside a
        // group, refuse to indicate that location for a group source.
        if (source is LoopSectionGroup && targetSection.Group != null)
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        UpdateDragCursorPosition(e);

        var insertBefore = e.GetPosition(control).Y < control.Bounds.Height / 2;
        SetInsertIndicator(targetSection, insertBefore);

        // Stop the event from bubbling to the enclosing group's body handler, which would
        // otherwise overwrite this section-level indicator with a drop-into-group indicator.
        e.Handled = true;
    }

    private async void OnLoopSectionDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSection targetSection } control
            || !e.Data.Contains(_dragPayloadKey)
            || e.Data.Get(_dragPayloadKey) is not ILoopItem source
            || ReferenceEquals(source, targetSection)
            || ViewModel is not { } vm)
            return;

        // Mark handled so the outer ItemsControl Drop doesn't fire a duplicate reorder/save.
        e.Handled = true;
        var insertBefore = e.GetPosition(control).Y < control.Bounds.Height / 2;
        var kind = insertBefore ? MediaControlsViewModel.DropKind.Before : MediaControlsViewModel.DropKind.After;
        await vm.ReorderItemAsync(source, targetSection, kind);
    }

    // Group header: top quarter = before group, bottom quarter = after group, middle = into-group-top.
    private void OnGroupHeaderDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSectionGroup targetGroup } control
            || !e.Data.Contains(_dragPayloadKey)
            || e.Data.Get(_dragPayloadKey) is not ILoopItem source
            || ReferenceEquals(source, targetGroup))
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        UpdateDragCursorPosition(e);

        var y = e.GetPosition(control).Y;
        var h = control.Bounds.Height;
        var thirdTop = h * 0.30;
        var thirdBottom = h * 0.70;

        ClearDropIndicators();
        if (source is LoopSectionGroup)
        {
            // Group → group: only before/after (no into).
            var before = y < h / 2;
            SetInsertIndicator(targetGroup, before);
            return;
        }

        if (y < thirdTop)
        {
            SetInsertIndicator(targetGroup, insertBefore: true);
        }
        else if (y > thirdBottom)
        {
            // Drop after the group header still means: append into group (since header is
            // followed visually by group body). Prefer into-bottom of group.
            SetDropIntoGroup(targetGroup);
        }
        else
        {
            SetDropIntoGroup(targetGroup);
        }
    }

    private async void OnGroupHeaderDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSectionGroup targetGroup } control
            || !e.Data.Contains(_dragPayloadKey)
            || e.Data.Get(_dragPayloadKey) is not ILoopItem source
            || ReferenceEquals(source, targetGroup)
            || ViewModel is not { } vm)
            return;

        e.Handled = true;
        var y = e.GetPosition(control).Y;
        var h = control.Bounds.Height;
        var thirdTop = h * 0.30;

        if (source is LoopSectionGroup)
        {
            var before = y < h / 2;
            var kind = before ? MediaControlsViewModel.DropKind.Before : MediaControlsViewModel.DropKind.After;
            await vm.ReorderItemAsync(source, targetGroup, kind);
            return;
        }

        if (y < thirdTop)
            await vm.ReorderItemAsync(source, targetGroup, MediaControlsViewModel.DropKind.Before);
        else
            await vm.ReorderItemAsync(source, targetGroup, MediaControlsViewModel.DropKind.IntoBottom);
    }

    // Group body (the inner ItemsControl): append-into-group (or no-op if a child section
    // row already accepted the drop).
    private void OnGroupBodyDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control { Tag: LoopSectionGroup group }
            || !e.Data.Contains(_dragPayloadKey)
            || e.Data.Get(_dragPayloadKey) is not ILoopItem source
            || ReferenceEquals(source, group))
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        // Groups can't drop into groups.
        if (source is LoopSectionGroup)
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        UpdateDragCursorPosition(e);
        SetDropIntoGroup(group);
    }

    private async void OnGroupBodyDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control { Tag: LoopSectionGroup group }
            || !e.Data.Contains(_dragPayloadKey)
            || e.Data.Get(_dragPayloadKey) is not ILoopItem source
            || source is LoopSectionGroup
            || ReferenceEquals(source, group)
            || ViewModel is not { } vm)
            return;

        e.Handled = true;
        await vm.ReorderItemAsync(source, group, MediaControlsViewModel.DropKind.IntoBottom);
    }

    // ListBox-level handlers — catch cursor in empty space; clears indicators.
    private void OnLoopListDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(_dragPayloadKey) ? DragDropEffects.Move : DragDropEffects.None;
        if (e.DragEffects == DragDropEffects.Move)
            UpdateDragCursorPosition(e);
    }

    private async void OnLoopListDrop(object? sender, DragEventArgs e)
    {
        // Only handled if no inner row took the drop and we have an indicator.
        if (ViewModel is not { } vm) return;
        if (!e.Data.Contains(_dragPayloadKey)) return;
        if (e.Data.Get(_dragPayloadKey) is not ILoopItem source) return;

        if (_indicatedDropIntoGroup is { } intoGroup && source is not LoopSectionGroup)
        {
            await vm.ReorderItemAsync(source, intoGroup, MediaControlsViewModel.DropKind.IntoBottom);
            return;
        }

        if (_indicatedItem is LoopSection sec)
        {
            var kind = sec.IsDropBefore ? MediaControlsViewModel.DropKind.Before : MediaControlsViewModel.DropKind.After;
            await vm.ReorderItemAsync(source, sec, kind);
            return;
        }
        if (_indicatedItem is LoopSectionGroup grp)
        {
            var kind = grp.IsDropBefore ? MediaControlsViewModel.DropKind.Before : MediaControlsViewModel.DropKind.After;
            await vm.ReorderItemAsync(source, grp, kind);
            return;
        }
    }

    // ---------- Drop indicator management ----------

    private void SetInsertIndicator(ILoopItem item, bool insertBefore)
    {
        if (ReferenceEquals(_indicatedItem, item))
        {
            ApplyIndicatorFlags(item, insertBefore);
            ClearDropIntoIndicator();
            return;
        }

        ClearDropIndicators();
        _indicatedItem = item;
        ApplyIndicatorFlags(item, insertBefore);
    }

    private static void ApplyIndicatorFlags(ILoopItem item, bool insertBefore)
    {
        if (item is LoopSection s)
        {
            s.IsDropBefore = insertBefore;
            s.IsDropAfter = !insertBefore;
        }
        else if (item is LoopSectionGroup g)
        {
            g.IsDropBefore = insertBefore;
            g.IsDropAfter = !insertBefore;
        }
    }

    private void SetDropIntoGroup(LoopSectionGroup group)
    {
        if (ReferenceEquals(_indicatedDropIntoGroup, group))
        {
            ClearInsertIndicator();
            return;
        }
        ClearDropIndicators();
        _indicatedDropIntoGroup = group;
        group.IsDropInto = true;
    }

    private void ClearDropIndicators()
    {
        ClearInsertIndicator();
        ClearDropIntoIndicator();
    }

    private void ClearInsertIndicator()
    {
        if (_indicatedItem is LoopSection s)
        {
            s.IsDropBefore = false;
            s.IsDropAfter = false;
        }
        else if (_indicatedItem is LoopSectionGroup g)
        {
            g.IsDropBefore = false;
            g.IsDropAfter = false;
        }
        _indicatedItem = null;
    }

    private void ClearDropIntoIndicator()
    {
        if (_indicatedDropIntoGroup != null)
            _indicatedDropIntoGroup.IsDropInto = false;
        _indicatedDropIntoGroup = null;
    }

    // ---------- Auto-scroll while dragging ----------

    private void UpdateDragCursorPosition(DragEventArgs e)
    {
        var sv = this.FindControl<ScrollViewer>("LoopItemsScrollViewer");
        if (sv == null) return;
        _dragCursorY = e.GetPosition(sv).Y;
        _dragCursorUpdatedTick = Environment.TickCount;
    }

    private void StartDragAutoScroll()
    {
        if (_dragAutoScrollTimer != null) return;
        _dragCursorY = double.NaN;
        _dragAutoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _dragAutoScrollTimer.Tick += OnDragAutoScrollTick;
        _dragAutoScrollTimer.Start();
    }

    private void StopDragAutoScroll()
    {
        if (_dragAutoScrollTimer == null) return;
        _dragAutoScrollTimer.Stop();
        _dragAutoScrollTimer.Tick -= OnDragAutoScrollTick;
        _dragAutoScrollTimer = null;
        _dragCursorY = double.NaN;
    }

    private void OnDragAutoScrollTick(object? sender, EventArgs e)
    {
        if (double.IsNaN(_dragCursorY)) return;
        if (Environment.TickCount - _dragCursorUpdatedTick > _autoScrollStaleMs) return;

        var sv = this.FindControl<ScrollViewer>("LoopItemsScrollViewer");
        if (sv == null) return;

        var height = sv.Bounds.Height;
        var y = _dragCursorY;
        double step = 0;

        if (y < _autoScrollEdgeSize)
        {
            var intensity = Math.Clamp((_autoScrollEdgeSize - y) / _autoScrollEdgeSize, 0, 1);
            step = -intensity * _autoScrollMaxStep;
        }
        else if (y > height - _autoScrollEdgeSize)
        {
            var intensity = Math.Clamp((y - (height - _autoScrollEdgeSize)) / _autoScrollEdgeSize, 0, 1);
            step = intensity * _autoScrollMaxStep;
        }

        if (step == 0) return;

        var maxOffset = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
        var newOffsetY = Math.Clamp(sv.Offset.Y + step, 0, maxOffset);
        if (newOffsetY != sv.Offset.Y)
            sv.Offset = new Vector(sv.Offset.X, newOffsetY);
    }

    // ---------- Wheel handlers (kept from previous version) ----------

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel) return;
        var delta = 0.05;
        if (e.Delta.Y > 0) viewModel.AdjustPlaybackRate(delta);
        else if (e.Delta.Y < 0) viewModel.AdjustPlaybackRate(-delta);
    }

    private void OnNumLoopIntroTicksWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel) return;
        if (e.Delta.Y > 0) viewModel.LoopingManager.IncreaseNumLoopIntroTicks();
        else if (e.Delta.Y < 0) viewModel.LoopingManager.DecreaseNumLoopIntroTicks();
    }

    private void OnVolumeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel) return;
        var changeAmnt = 3;
        var delta = e.Delta.Y > 0 ? changeAmnt : -changeAmnt;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            delta /= 5;
        viewModel.AdjustVolume(delta);
        e.Handled = true;
    }
}
