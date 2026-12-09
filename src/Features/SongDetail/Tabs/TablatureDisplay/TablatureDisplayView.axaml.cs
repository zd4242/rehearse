using System.ComponentModel;
using System.Reactive.Disposables;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using ReactiveUI;
using Rehearse.Features.Shared.MediaControls.Timeline;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public partial class TablatureDisplayView : ReactiveUserControl<TablatureDisplayViewModel>
{
    private readonly TablatureCarouselControl _carousel;
    private Point _lastContextMenuPoint;
    private double? _contextSeekSeconds;

    public TablatureDisplayView()
    {
        InitializeComponent();

        _carousel = this.FindControl<TablatureCarouselControl>("Carousel")!;
        _carousel.ReorderRequested += async (_, args) =>
        {
            if (ViewModel is { } viewModel)
                await viewModel.MoveImageAsync(args.OldIndex, args.NewIndex);
        };

        _carousel.UserScrolledManually += (_, _) =>
        {
            ViewModel?.NotifyManualScroll();
        };

        _carousel.PageDoubleClicked += (_, args) =>
        {
            ViewModel?.SeekToLine(args.PageIndex, args.NormalizedY);
        };

        _carousel.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_carousel).Properties.IsRightButtonPressed)
                _lastContextMenuPoint = e.GetPosition(_carousel);
        };

        SeekToLineMenuItem.Click += (_, _) =>
        {
            if (_contextSeekSeconds is { } seconds)
                ViewModel?.SeekToTimestamp(seconds);
        };

        CarouselContextMenu.Opening += OnCarouselContextMenuOpening;

        ZoomStepper.PointerWheelChanged += OnZoomStepperWheel;

        // Any wheel input that bubbles up through the tab unclaimed — the surround, the
        // navigation bar — zooms or pans the carousel around the viewport centre.
        // Scoped to this view rather than the window so it can't steal the wheel from the
        // media controls, which use it for playback rate, volume and loop times.
        AddHandler(PointerWheelChangedEvent, OnTabWheelChanged, RoutingStrategies.Bubble);

        this.WhenActivated(d =>
        {
            if (ViewModel is { } vm)
            {
                vm.FollowScrollRequested
                    .Subscribe(req => _carousel.ScrollToLineIfNeeded(
                        req.PageIndex,
                        req.NormalizedTopY,
                        req.NormalizedBottomY,
                        req.ForceAlign,
                        req.IsJump))
                    .DisposeWith(d);
            }
        });
    }

    private void OnCarouselContextMenuOpening(object? sender, CancelEventArgs e)
    {
        _contextSeekSeconds = null;
        SeekToLineMenuItem.IsVisible = false;
        SeekOccurrencesMenuItem.IsVisible = false;
        SeekOccurrencesMenuItem.Items.Clear();
        SeekMenuSeparator.IsVisible = false;

        if (ViewModel is not { HasSyncMetadata: true, HasSyncedVideo: true } vm)
            return;

        if (!_carousel.TryHitTestPagePoint(_lastContextMenuPoint, out var pageIndex, out _, out var normY))
            return;

        var hit = vm.GetLineHitAt(pageIndex, normY);
        if (hit == null)
            return;

        _contextSeekSeconds = hit.PrimarySeekSeconds;
        var primaryLabel = TimecodeParser.FormatCompact(TimeSpan.FromSeconds(Math.Max(0, hit.PrimarySeekSeconds)));
        SeekToLineMenuItem.Header = $"Seek Video to This Line ({primaryLabel})";
        SeekToLineMenuItem.IsVisible = true;
        SeekMenuSeparator.IsVisible = true;

        if (hit.AllSeekTimestamps.Count > 1)
        {
            for (var i = 0; i < hit.AllSeekTimestamps.Count; i++)
            {
                var ts = hit.AllSeekTimestamps[i];
                var formatted = TimecodeParser.FormatCompact(TimeSpan.FromSeconds(Math.Max(0, ts)));
                var item = new MenuItem { Header = $"Occurrence {i + 1} ({formatted})" };
                item.Click += (_, _) => vm.SeekToTimestamp(ts);
                SeekOccurrencesMenuItem.Items.Add(item);
            }

            SeekOccurrencesMenuItem.IsVisible = true;
        }
    }

    /// <summary>Over the carousel's zoom stepper, the wheel steps tablature zoom in fixed increments.</summary>
    private void OnZoomStepperWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        if (e.Delta.Y > 0 && viewModel.ZoomInCommand.CanExecute(null))
            viewModel.ZoomInCommand.Execute(null);
        else if (e.Delta.Y < 0 && viewModel.ZoomOutCommand.CanExecute(null))
            viewModel.ZoomOutCommand.Execute(null);

        e.Handled = true;
    }

    private void OnTabWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_carousel.HandleWheel(e.Delta, e.KeyModifiers))
            e.Handled = true;
    }
}
