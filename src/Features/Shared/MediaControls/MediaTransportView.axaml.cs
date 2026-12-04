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
        _timeline.LoopSectionClicked += (_, section) => ViewModel?.SeekToLoopSection(section);
        _timeline.SectionDoubleClicked += (_, section) => ViewModel?.SelectAndSeekToLoopSection(section);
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
        _timeline.StartTimeDragMoved += async (_, time) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.SetActiveLoopStartTimeAsync(time, save: false);
        };
        _timeline.EndTimeDragMoved += async (_, time) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.SetActiveLoopEndTimeAsync(time, save: false);
        };
        _timeline.MarkerDragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.SaveLoopSectionTimeAsync();
        };

        // Stationary footer loop boundary timecodes
        startTimecode.WheelDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopStartTime(delta, save: true);
        };
        startTimecode.DragDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopStartTime(delta, save: false);
        };
        startTimecode.DragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.SaveLoopSectionTimeAsync();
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
        endTimecode.DragDeltaRequested += async (_, delta) =>
        {
            if (ViewModel is { } vm)
                await vm.AdjustActiveLoopEndTime(delta, save: false);
        };
        endTimecode.DragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm)
                await vm.SaveLoopSectionTimeAsync();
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
