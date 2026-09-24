using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public partial class TablatureDisplayView : ReactiveUserControl<TablatureDisplayViewModel>
{
    private readonly TablatureCarouselControl _carousel;

    public TablatureDisplayView()
    {
        InitializeComponent();

        _carousel = this.FindControl<TablatureCarouselControl>("Carousel")!;
        _carousel.ReorderRequested += async (_, args) =>
        {
            if (ViewModel is { } viewModel)
                await viewModel.MoveImageAsync(args.OldIndex, args.NewIndex);
        };

        // Turning a page shouldn't require aiming at it, so any wheel input that bubbles up
        // through the tab unclaimed — the surround, the navigation bar — pages the carousel.
        // Scoped to this view rather than the window so it can't steal the wheel from the
        // media controls, which use it for playback rate, volume and loop times.
        AddHandler(PointerWheelChangedEvent, OnTabWheelChanged, RoutingStrategies.Bubble);
    }

    private void OnTabWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_carousel.ScrollByWheelDelta(e.Delta.Y))
            e.Handled = true;
    }
}
