using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using ReactiveUI;
using Rehearse.Features.Shared.MediaControls.Timeline;
using Rehearse.Models;
using System.Globalization;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaTransportView : ReactiveUserControl<MediaControlsViewModel>
{
    private readonly VideoTimelineControl _timeline;
    private readonly TimelinePreviewPopup _previewPopup;
    private readonly TextBlock _footerCurrentTimeText;
    private readonly TextBlock _footerDurationText;
    private readonly Button _zoomResetButton;
    private readonly TextBlock _zoomResetLabel;
    private TimeSpan _lastDisplayedTime;
    private bool _isRightPressingLoopButton;

    public MediaTransportView()
    {
        InitializeComponent();

        _timeline = this.FindControl<VideoTimelineControl>("Timeline")!;
        _previewPopup = this.FindControl<TimelinePreviewPopup>("PreviewPopupHost")!;
        _footerCurrentTimeText = this.FindControl<TextBlock>("FooterCurrentTimeText")!;
        _footerDurationText = this.FindControl<TextBlock>("FooterDurationText")!;
        _zoomResetButton = this.FindControl<Button>("ZoomResetButton")!;
        _zoomResetLabel = this.FindControl<TextBlock>("ZoomResetLabel")!;
        var startTimecode = this.FindControl<ScrubbableTimecodeControl>("StartTimecode")!;
        var endTimecode = this.FindControl<ScrubbableTimecodeControl>("EndTimecode")!;
        var speedScrubControl = this.FindControl<ScrubbableSpeedControl>("SpeedScrubControl")!;

        speedScrubControl.RateChanged += (_, rate) => ViewModel?.SetPlaybackRate(rate);

        _previewPopup.AttachTo(_timeline);

        _timeline.SeekRequested += (_, time) => ViewModel?.Seek(time);
        _timeline.SectionSelected += (_, args) => ViewModel?.HandleSectionClicked(args.Section, args.Modifiers, seekIfSingle: true);
        _timeline.SectionDoubleClicked += (_, section) =>
        {
            if (ViewModel is { } vm)
            {
                vm.HandleSectionClicked(section, KeyModifiers.None, seekIfSingle: true);
                _timeline.ToggleZoomToSelection();
            }
        };
        _timeline.GroupBracketClicked += (_, args) =>
        {
            if (ViewModel is { } vm)
            {
                vm.SelectGroupSections(args.Group, seekToStart: true);
                if (args.IsDoubleClick)
                    _timeline.ToggleZoomToSelection();
            }
        };
        _timeline.PreviewedSectionsChanged += (_, sections) =>
        {
            if (ViewModel is { } vm)
                vm.LoopingManager.PreviewedLoopSections = BuildPreviewList(vm, sections);
        };
        _timeline.HoverPreviewChanged += (_, state) => _previewPopup.Update(state);
        _timeline.ZoomStateChanged += (_, zoomState) =>
        {
            _zoomResetButton.IsVisible = zoomState.IsZoomed;
            if (zoomState.IsZoomed)
                _zoomResetLabel.Text = $"{zoomState.ZoomFactor.ToString("0.0", CultureInfo.InvariantCulture)}×";
        };
        _timeline.DisplayTimeChanged += (_, time) =>
        {
            _lastDisplayedTime = time;
            UpdateFooterTimeText();
        };
        _timeline.EffectiveViewportChanged += (_, _) =>
        {
            if (!_timeline.IsEffectivelyVisible)
                _previewPopup.Hide();
        };

        _timeline.StartTimeWheelRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopStartTime(delta);
        };
        _timeline.EndTimeWheelRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopEndTime(delta);
        };
        _timeline.BoundaryDragStarted += (_, args) => ViewModel?.BeginBoundaryDrag(args.Section, args.Edge);
        _timeline.BoundaryDragMoved += (_, args) =>
            ViewModel?.UpdateBoundaryDrag(args.Section, args.Edge, args.EdgeTime, args.Start, args.End, args.Modifiers);
        _timeline.MarkerDragCompleted += async (_, _) =>
        {
            if (ViewModel is { } vm)
                await vm.CompleteBoundaryDragAsync();
        };
        _timeline.BodySlideStarted += (_, section) => ViewModel?.BeginBodySlide(section);
        _timeline.BodySlideMoved += (_, args) => ViewModel?.UpdateBodySlide(args.Section, args.Start, args.End);
        _timeline.BodySlideCompleted += async (_, _) =>
        {
            if (ViewModel is { } vm)
                await vm.CompleteBodySlideAsync();
        };
        _timeline.ContextMenuRequested += (_, args) => ShowTimelineContextMenu(args.Time, args.Section, args.Group);

        // Stationary footer loop boundary timecodes
        startTimecode.WheelDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopStartTime(delta, save: true);
        };
        startTimecode.DragStarted += (_, _) => ViewModel?.BeginTimecodeDrag();
        startTimecode.DragDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopStartTime(delta, save: false);
        };
        startTimecode.DragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.CompleteTimecodeDragAsync();
        };
        startTimecode.DirectTimeCommitted += async (_, time) =>
        {
            if (ViewModel is { } vm)
                await vm.SetActiveLoopStartTimeAsync(time, save: true);
        };

        endTimecode.WheelDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopEndTime(delta, save: true);
        };
        endTimecode.DragStarted += (_, _) => ViewModel?.BeginTimecodeDrag();
        endTimecode.DragDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopEndTime(delta, save: false);
        };
        endTimecode.DragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.CompleteTimecodeDragAsync();
        };
        endTimecode.DirectTimeCommitted += async (_, time) =>
        {
            if (ViewModel is { } vm)
                await vm.SetActiveLoopEndTimeAsync(time, save: true);
        };

        this.WhenActivated(d =>
        {
            var vmSubs = new SerialDisposable().DisposeWith(d);

            this.WhenAnyValue(x => x.ViewModel)
                .Subscribe(vm =>
                {
                    if (vm == null)
                    {
                        vmSubs.Disposable = null;
                        _previewPopup.SetStoryboard(null);
                        return;
                    }

                    var inner = new CompositeDisposable();
                    vmSubs.Disposable = inner;

                    vm.ZoomToSelectedLoopCommand
                        .Subscribe(_ => _timeline.ToggleZoomToSelection())
                        .DisposeWith(inner);

                    vm.WhenAnyValue(x => x.CurrentStoryboard)
                        .Subscribe(sb => _previewPopup.SetStoryboard(sb))
                        .DisposeWith(inner);

                    vm.WhenAnyValue(x => x.Duration)
                        .Subscribe(_ => UpdateFooterTimeText())
                        .DisposeWith(inner);

                    _lastDisplayedTime = vm.CurrentTime;
                    UpdateFooterTimeText();
                })
                .DisposeWith(d);
        });
    }

    private void UpdateFooterTimeText()
    {
        var dur = ViewModel?.Duration ?? TimeSpan.Zero;
        if (dur <= TimeSpan.Zero)
        {
            _footerCurrentTimeText.Text = "0:00";
            _footerDurationText.Text = "0:00";
            return;
        }

        _footerCurrentTimeText.Text = TimecodeParser.FormatCompact(_lastDisplayedTime);
        _footerDurationText.Text = TimecodeParser.FormatCompact(dur);
    }

    private async void OnBoundaryNudgePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { IsLocked: false } vm)
            return;

        if (sender is not Control { Tag: string tag })
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        double step = 0.05;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            step = 0.01;
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            step = 0.25;

        e.Handled = true;

        switch (tag)
        {
            case "StartMinus":
                await vm.AdjustActiveLoopStartTime(-step, save: true);
                break;
            case "StartPlus":
                await vm.AdjustActiveLoopStartTime(step, save: true);
                break;
            case "EndMinus":
                await vm.AdjustActiveLoopEndTime(-step, save: true);
                break;
            case "EndPlus":
                await vm.AdjustActiveLoopEndTime(step, save: true);
                break;
        }
    }

    private void ShowTimelineContextMenu(TimeSpan time, LoopSection? section, LoopSectionGroup? group)
    {
        if (ViewModel is not { } vm)
            return;

        var menu = new ContextMenu();
        var items = new List<object>();

        if (group != null)
        {
            var selectItem = new MenuItem { Header = $"Select group \"{group.Name}\"" };
            selectItem.Click += (_, _) => vm.SelectGroupSections(group, seekToStart: true);
            items.Add(selectItem);

            var frameItem = new MenuItem { Header = "Zoom to group" };
            frameItem.Click += (_, _) =>
            {
                vm.SelectGroupSections(group, seekToStart: false);
                _timeline.ToggleZoomToSelection();
            };
            items.Add(frameItem);

            if (!vm.IsLocked)
            {
                items.Add(new Separator());
                items.Add(new MenuItem { Header = "Rename group", Command = vm.BeginRenameGroupCommand, CommandParameter = group });
                items.Add(new MenuItem { Header = "Ungroup", Command = vm.UngroupCommand, CommandParameter = group });
                items.Add(new MenuItem { Header = "Delete group & sections", Command = vm.DeleteGroupAndSectionsCommand, CommandParameter = group });
            }
        }
        else if (section != null)
        {
            if (!vm.LoopingManager.SelectedLoopSections.Contains(section))
                vm.HandleSectionClicked(section, KeyModifiers.None, seekIfSingle: false);

            var zoomItem = new MenuItem { Header = "Zoom to section (Z)" };
            zoomItem.Click += (_, _) => _timeline.ToggleZoomToSelection();
            items.Add(zoomItem);

            if (!vm.IsLocked)
            {
                if (LoopSectionEditEngine.CanSplit(section, time, LoopSection.MinDuration))
                {
                    var splitItem = new MenuItem { Header = $"Split at {TimecodeParser.FormatPrecise(time)}" };
                    splitItem.Click += async (_, _) => await vm.SplitSectionAtTimeAsync(section, time);
                    items.Add(splitItem);
                }

                items.Add(new MenuItem { Header = "Rename (F2)", Command = vm.BeginRenameLoopSectionCommand, CommandParameter = section });

                if (vm.LoopingManager.SelectedLoopSections.Count >= 1)
                {
                    items.Add(new MenuItem { Header = "Group selected (Ctrl+G)", Command = vm.GroupSelectedSectionsCommand });
                }

                if (vm.LoopingManager.SelectedLoopSections.Count >= 2)
                {
                    items.Add(new MenuItem { Header = "Merge selected sections", Command = vm.MergeSelectedSectionsCommand });
                }

                items.Add(new Separator());

                if (section.EndTime.HasValue)
                    items.Add(BuildInsertGapSubmenu("Insert gap after section", section.EndTime.Value, GapDirection.PushFollowingForward, vm));

                if (section.StartTime.HasValue)
                    items.Add(BuildInsertGapSubmenu("Insert gap before section", section.StartTime.Value, GapDirection.PushPrecedingBackward, vm));

                items.Add(new Separator());
                items.Add(new MenuItem { Header = "Delete (Del)", Command = vm.DeleteLoopSectionCommand, CommandParameter = section });
                items.Add(new MenuItem { Header = "Delete from here to end", Command = vm.DeleteSectionsFromHereToEndCommand, CommandParameter = section });
            }
        }
        else if (!vm.IsLocked)
        {
            items.Add(BuildInsertGapSubmenu($"Insert gap at {TimecodeParser.FormatCompact(time)} (push forward)", time, GapDirection.PushFollowingForward, vm));
            items.Add(BuildInsertGapSubmenu($"Insert gap at {TimecodeParser.FormatCompact(time)} (push backward)", time, GapDirection.PushPrecedingBackward, vm));
        }

        if (items.Count == 0)
            return;

        menu.ItemsSource = items;
        menu.Open(_timeline);
    }

    private static MenuItem BuildInsertGapSubmenu(
        string header,
        TimeSpan pivotTime,
        GapDirection direction,
        MediaControlsViewModel vm)
    {
        var submenu = new MenuItem { Header = header };
        double[] presets = [0.5, 1.0, 2.0, 4.0, 8.0];
        var subItems = new List<object>();

        foreach (var sec in presets)
        {
            var gap = TimeSpan.FromSeconds(sec);
            var item = new MenuItem { Header = $"+{sec:0.#}s" };
            item.Click += async (_, _) => await vm.InsertGapAtTimeAsync(pivotTime, gap, direction);
            subItems.Add(item);
        }

        submenu.ItemsSource = subItems;
        return submenu;
    }

    private void OnZoomResetClick(object? sender, RoutedEventArgs e)
    {
        _timeline.ResetViewport();
    }

    private void OnLoopButtonPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || !e.GetCurrentPoint(control).Properties.IsRightButtonPressed)
            return;

        _isRightPressingLoopButton = true;
        e.Pointer.Capture(control);
        e.Handled = true;
    }

    private void OnLoopButtonPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isRightPressingLoopButton || e.InitialPressMouseButton != MouseButton.Right)
            return;

        _isRightPressingLoopButton = false;
        e.Handled = true;

        if (sender is not Control control)
            return;

        if (e.Pointer.Captured == control)
            e.Pointer.Capture(null);

        if (!new Rect(control.Bounds.Size).Contains(e.GetPosition(control)))
            return;

        if (ViewModel?.ToggleLoopSectionsPanelCommand is ICommand command && command.CanExecute(null))
            command.Execute(null);
    }

    private void OnLoopButtonPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _isRightPressingLoopButton = false;
    }

    private static IReadOnlyList<LoopSection>? BuildPreviewList(MediaControlsViewModel vm, IReadOnlyList<LoopSection>? incoming)
    {
        if (incoming == null)
            return null;

        if (!vm.LoopingManager.MultiLoopSectionModeActive)
            return incoming;

        return [.. vm.LoopingManager.SelectedLoopSections.Concat(incoming).Distinct()];
    }

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        var delta = 0.05;
        if (e.Delta.Y > 0)
            viewModel.AdjustPlaybackRate(delta);
        else if (e.Delta.Y < 0)
            viewModel.AdjustPlaybackRate(-delta);
    }

    private void OnVolumeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        var changeAmnt = 3;
        var delta = e.Delta.Y > 0 ? changeAmnt : -changeAmnt;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            delta /= 5;

        viewModel.AdjustVolume(delta);
        e.Handled = true;
    }
}
