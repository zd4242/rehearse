using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI;
using Rehearse.Models;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaControlsView : ReactiveUserControl<MediaControlsViewModel>
{
    private bool _listboxItemHovering = false;
    private LoopSection? _draggedSection;
    private LoopSection? _indicatedSection;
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
            if (sections == null && _listboxItemHovering) return;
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

        var listBox = this.FindControl<ListBox>("LoopSectionsListBox")!;
        listBox.ContainerPrepared += (_, e) =>
        {
            if (e.Container is not ListBoxItem item) return;
            item.PointerEntered += OnListboxItemPointerEntered;
            item.PointerExited += OnListboxItemPointerExited;
        };
        listBox.ContainerClearing += (_, e) =>
        {
            if (e.Container is not ListBoxItem item) return;
            item.PointerEntered -= OnListboxItemPointerEntered;
            item.PointerExited -= OnListboxItemPointerExited;
        };

        this.WhenActivated(d =>
        {
            bool initialized = false;
            this.WhenAnyValue(x => x.ViewModel)
                .Subscribe(vm =>
                {
                    if (vm is null || initialized) return;
                    initialized = true;

                    bool svInitialized = false;
                    bool suppress = false;

                    vm.AutoTrackSelectionWrapper = action =>
                    {
                        // Lazy-find the ItemsPresenter on first call (visual tree is ready by then).
                        // Add a RequestBringIntoView handler that cancels the scroll while suppressed.
                        // This intercepts the event before ScrollContentPresenter can act on it,
                        // preventing any scroll or flicker — unlike offset-restoration which races
                        // against Avalonia's layout pass.
                        if (!svInitialized)
                        {
                            svInitialized = true;
                            var listBox = this.FindControl<ListBox>("LoopSectionsListBox");
                            var itemsPresenter = listBox?.GetVisualDescendants()
                                .OfType<ItemsPresenter>().FirstOrDefault();

                            itemsPresenter?.AddHandler(
                                RequestBringIntoViewEvent,
                                (_, e) => { if (suppress) e.Handled = true; },
                                RoutingStrategies.Bubble
                            );
                        }

                        suppress = true;
                        action();
                        // Safety net: clear flag if the item was already visible (event never fired).
                        Dispatcher.UIThread.Post(() => suppress = false, DispatcherPriority.Background);
                    };

                    d.Add(Disposable.Create(() => vm.AutoTrackSelectionWrapper = null));

                })
                .DisposeWith(d);
        });
    }

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        var delta = 0.05;

        switch (e.Delta.Y)
        {
            case > 0:
                viewModel?.AdjustPlaybackRate(delta);
                break;

            case < 0:
                viewModel.AdjustPlaybackRate(-delta);
                break;
        }
    }

    private void OnNumLoopIntroTicksWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                viewModel.LoopingManager.IncreaseNumLoopIntroTicks();
                break;

            case < 0:
                viewModel.LoopingManager.DecreaseNumLoopIntroTicks();
                break;
        }
    }

    private void OnListboxItemPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is not ListBoxItem item || item.DataContext is not LoopSection section || ViewModel is not { } vm)
            return;
        _listboxItemHovering = true;
        vm.LoopingManager.PreviewedLoopSections = BuildPreviewList(vm, [section]);
    }

    private static IReadOnlyList<LoopSection>? BuildPreviewList(MediaControlsViewModel vm, IReadOnlyList<LoopSection>? incoming)
    {
        if (incoming == null) return null;
        if (!vm.LoopingManager.MultiLoopSectionModeActive) return incoming;
        return [.. vm.LoopingManager.SelectedLoopSections.Concat(incoming).Distinct()];
    }

    private void OnListboxItemPointerExited(object? sender, PointerEventArgs e)
    {
        _listboxItemHovering = false;
        if (ViewModel is { } vm)
            vm.LoopingManager.PreviewedLoopSections = null;
    }

    private void OnLoopSectionItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;
        if (sender is not Control { DataContext: LoopSection section } control)
            return;
        if (section.IsRenaming)
            return;
        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
            return;

        _draggedSection = section;
        _pressPoint = e.GetPosition(this);

        if (!viewModel.LoopingManager.MultiLoopSectionModeActive
            && viewModel.LoopingManager.SelectedLoopSections.Contains(section))
        {
            viewModel.SeekToLoopSection(section);
        }
    }

    private async void OnLoopSectionItemPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_draggedSection == null)
            return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _draggedSection = null;
            return;
        }

        var current = e.GetPosition(this);
        var dx = current.X - _pressPoint.X;
        var dy = current.Y - _pressPoint.Y;
        if (dx * dx + dy * dy < _dragThreshold * _dragThreshold)
            return;

        var section = _draggedSection;
        _draggedSection = null;

        var data = new DataObject();
        data.Set("loopSection", section);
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

    private void OnLoopSectionDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSection targetSection } control
            || !e.Data.Contains("loopSection"))
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicators();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        UpdateDragCursorPosition(e);

        if (e.Data.Get("loopSection") is not LoopSection sourceSection || sourceSection == targetSection)
        {
            ClearDropIndicators();
            return;
        }

        var insertBefore = e.GetPosition(control).Y < control.Bounds.Height / 2;
        UpdateInsertIndicator(targetSection, insertBefore, sourceSection);
    }

    private async void OnLoopSectionDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control { DataContext: LoopSection targetSection } control
            || !e.Data.Contains("loopSection")
            || e.Data.Get("loopSection") is not LoopSection sourceSection
            || sourceSection == targetSection
            || ViewModel is not { } vm)
            return;

        var insertBefore = e.GetPosition(control).Y < control.Bounds.Height / 2;
        await vm.ReorderLoopSectionAsync(sourceSection, targetSection, insertBefore);
    }

    // ListBox-level handlers — catch the cursor in the empty space between/around items.
    private void OnLoopListDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains("loopSection") ? DragDropEffects.Move : DragDropEffects.None;
        if (e.DragEffects == DragDropEffects.Move)
            UpdateDragCursorPosition(e);
    }

    private async void OnLoopListDrop(object? sender, DragEventArgs e)
    {
        if (_indicatedSection == null
            || !e.Data.Contains("loopSection")
            || e.Data.Get("loopSection") is not LoopSection sourceSection
            || ViewModel is not { } vm)
            return;

        var insertBefore = _indicatedSection.IsDropBefore;
        await vm.ReorderLoopSectionAsync(sourceSection, _indicatedSection, insertBefore);
    }

    // Normalises the indicator to a canonical position so only one edge is shown at a time.
    // The indicator always lives on the BOTTOM edge of the section immediately above the
    // insertion point. The only exception is when inserting before the very first section,
    // where there is no predecessor: the indicator falls on the TOP edge of the first section.
    private void UpdateInsertIndicator(LoopSection targetSection, bool insertBefore, LoopSection sourceSection)
    {
        LoopSection indicatorSection;
        bool showAfter;

        if (insertBefore)
        {
            var prevSection = GetPreviousSection(targetSection, sourceSection);
            if (prevSection != null)
            {
                indicatorSection = prevSection;
                showAfter = true;
            }
            else
            {
                indicatorSection = targetSection;
                showAfter = false;
            }
        }
        else
        {
            indicatorSection = targetSection;
            showAfter = true;
        }

        if (_indicatedSection == indicatorSection
            && indicatorSection.IsDropAfter == showAfter
            && indicatorSection.IsDropBefore == !showAfter)
            return;

        ClearDropIndicators();
        _indicatedSection = indicatorSection;
        if (showAfter)
            indicatorSection.IsDropAfter = true;
        else
            indicatorSection.IsDropBefore = true;
    }

    private LoopSection? GetPreviousSection(LoopSection section, LoopSection source)
    {
        var sections = ViewModel?.LoopingManager.LoopSections;
        if (sections == null)
            return null;
        var idx = sections.IndexOf(section);
        for (var i = idx - 1; i >= 0; i--)
        {
            if (sections[i] != source)
                return sections[i];
        }
        return null;
    }

    private void ClearDropIndicators()
    {
        if (_indicatedSection == null)
            return;
        _indicatedSection.IsDropBefore = false;
        _indicatedSection.IsDropAfter = false;
        _indicatedSection = null;
    }

    private void UpdateDragCursorPosition(DragEventArgs e)
    {
        var listBox = this.FindControl<ListBox>("LoopSectionsListBox");
        if (listBox == null)
            return;
        _dragCursorY = e.GetPosition(listBox).Y;
        _dragCursorUpdatedTick = Environment.TickCount;
    }

    private void StartDragAutoScroll()
    {
        if (_dragAutoScrollTimer != null)
            return;
        _dragCursorY = double.NaN;
        _dragAutoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _dragAutoScrollTimer.Tick += OnDragAutoScrollTick;
        _dragAutoScrollTimer.Start();
    }

    private void StopDragAutoScroll()
    {
        if (_dragAutoScrollTimer == null)
            return;
        _dragAutoScrollTimer.Stop();
        _dragAutoScrollTimer.Tick -= OnDragAutoScrollTick;
        _dragAutoScrollTimer = null;
        _dragCursorY = double.NaN;
    }

    private void OnDragAutoScrollTick(object? sender, EventArgs e)
    {
        if (double.IsNaN(_dragCursorY))
            return;
        // Stop scrolling if DragOver hasn't fired recently — cursor likely left the listbox.
        if (Environment.TickCount - _dragCursorUpdatedTick > _autoScrollStaleMs)
            return;

        var listBox = this.FindControl<ListBox>("LoopSectionsListBox");
        var scrollViewer = listBox?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (listBox == null || scrollViewer == null)
            return;

        var height = listBox.Bounds.Height;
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

        if (step == 0)
            return;

        var maxOffset = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        var newOffsetY = Math.Clamp(scrollViewer.Offset.Y + step, 0, maxOffset);
        if (newOffsetY != scrollViewer.Offset.Y)
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, newOffsetY);
    }

    private void OnVolumeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        var changeAmnt = 3;
        var delta = e.Delta.Y > 0 ? changeAmnt : -changeAmnt;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            delta /= 5;

        viewModel.AdjustVolume(delta);

        // Mark as handled to prevent page scrolling if applicable
        e.Handled = true;
    }
}
