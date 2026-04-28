using Avalonia.Input;
using Avalonia.ReactiveUI;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaControlsView : ReactiveUserControl<MediaControlsViewModel>
{
    public MediaControlsView()
    {
        InitializeComponent();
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

    private async void OnActiveLoopStartTimeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                await viewModel.AdjustActiveLoopStartTime(.05);
                break;

            case < 0:
                await viewModel.AdjustActiveLoopStartTime(-.05);
                break;
        }
    }

    private async void OnActiveLoopEndTimeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                await viewModel.AdjustActiveLoopEndTime(.05);
                break;

            case < 0:
                await viewModel.AdjustActiveLoopEndTime(-.05);
                break;
        }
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