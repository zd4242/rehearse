using Avalonia.Input;
using Avalonia.ReactiveUI;
using Avalonia.VisualTree;
using ReactiveUI;
using Rehearse.Models;
using System.Reactive.Disposables;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaControlsView : ReactiveUserControl<MediaControlsViewModel>
{
    public MediaControlsView()
    {
        InitializeComponent();

        this.WhenActivated(d =>
        {
            if (ViewModel == null) return;
            ViewModel.AutoTrackSelectionWrapper = action =>
            {
                var sv = this.FindControl<ListBox>("LoopSectionsListBox")
                    ?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                if (sv == null) { action(); return; }
                var saved = sv.Offset;
                action();
                sv.Offset = saved;
            };
            Disposable.Create(() => ViewModel.AutoTrackSelectionWrapper = null).DisposeWith(d);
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

    private void OnLoopSectionItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;
        if (sender is not Control { DataContext: LoopSection section })
            return;

        if (!viewModel.LoopingManager.MultiLoopSectionModeActive
            && viewModel.LoopingManager.SelectedLoopSections.Contains(section))
        {
            viewModel.SeekToLoopSection(section);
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
