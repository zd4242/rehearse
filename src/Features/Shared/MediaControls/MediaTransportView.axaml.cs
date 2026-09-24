using Avalonia.Input;
using Avalonia.ReactiveUI;
using ReactiveUI;
using Rehearse.Models;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaTransportView : ReactiveUserControl<MediaControlsViewModel>
{
    public MediaTransportView()
    {
        InitializeComponent();

        var timeline = this.FindControl<VideoTimelineControl>("Timeline")!;
        timeline.SeekRequested += (_, time) => ViewModel?.Seek(time);
        timeline.LoopSectionClicked += (_, section) => ViewModel?.SeekToLoopSection(section);
        timeline.PreviewedSectionsChanged += (_, sections) =>
        {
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
                time = TimeSpan.FromSeconds(Math.Min(time.TotalSeconds, (section.EndTime.Value - LoopSection.MinDuration).TotalSeconds));
            section.StartTime = time;
            ViewModel.RequestBoundaryAudioPreview(section, BoundaryEdge.Start);
        };
        timeline.EndTimeDragMoved += (_, time) =>
        {
            if (ViewModel?.IsLocked == true) return;
            if (ViewModel?.LoopingManager.SelectedLoopSections.Count != 1) return;
            var section = ViewModel.LoopingManager.SelectedLoopSections[0];
            if (section.StartTime.HasValue)
                time = TimeSpan.FromSeconds(Math.Max(time.TotalSeconds, (section.StartTime.Value + LoopSection.MinDuration).TotalSeconds));
            section.EndTime = time;
            ViewModel.RequestBoundaryAudioPreview(section, BoundaryEdge.End);
        };
        timeline.MarkerDragCompleted += async (_, _) =>
        {
            if (ViewModel is { IsLocked: false } vm) await vm.SaveLoopSectionTimeAsync();
        };

        this.WhenActivated(d =>
        {
            this.WhenAnyValue(x => x.ViewModel)
                .WhereNotNull()
                .Take(1)
                .Subscribe(vm => vm.ZoomToSelectedLoopCommand
                    .Subscribe(_ => timeline.ToggleZoomToSelection())
                    .DisposeWith(d))
                .DisposeWith(d);
        });
    }

    private static IReadOnlyList<LoopSection>? BuildPreviewList(MediaControlsViewModel vm, IReadOnlyList<LoopSection>? incoming)
    {
        if (incoming == null) return null;
        if (!vm.LoopingManager.MultiLoopSectionModeActive) return incoming;
        return [.. vm.LoopingManager.SelectedLoopSections.Concat(incoming).Distinct()];
    }

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } viewModel) return;
        var delta = 0.05;
        if (e.Delta.Y > 0) viewModel.AdjustPlaybackRate(delta);
        else if (e.Delta.Y < 0) viewModel.AdjustPlaybackRate(-delta);
    }

    private void OnVolumeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } viewModel) return;
        var changeAmnt = 3;
        var delta = e.Delta.Y > 0 ? changeAmnt : -changeAmnt;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            delta /= 5;
        viewModel.AdjustVolume(delta);
        e.Handled = true;
    }
}
