using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Playback;

public class PlaybackSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;

    [Reactive] public VideoPlayerType DefaultVideoPlayer { get; set; }
    [Reactive] public bool AutoplayOnSongOpen { get; set; }
    [Reactive] public double DefaultPlaybackSpeed { get; set; }
    [Reactive] public double LoopBoundaryAudioPreviewSeconds { get; set; }
    [Reactive] public bool ShowTimelineSectionLabels { get; set; }
    [Reactive] public bool AlwaysShowTimelineGroupLabels { get; set; }

    public IReadOnlyList<VideoPlayerType> VideoPlayerOptions { get; } =
        [VideoPlayerType.YouTube, VideoPlayerType.Local];

    public IReadOnlyList<double> PlaybackSpeedOptions { get; } =
        [0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0];

    public PlaybackSettingsViewModel(ISettingsService settingsService)
    {
        _settingsService = settingsService;

        var current = settingsService.Current;
        DefaultVideoPlayer = current.DefaultVideoPlayer;
        AutoplayOnSongOpen = current.AutoplayOnSongOpen;
        DefaultPlaybackSpeed = current.DefaultPlaybackSpeed;
        LoopBoundaryAudioPreviewSeconds = current.LoopBoundaryAudioPreviewSeconds;
        ShowTimelineSectionLabels = current.ShowTimelineSectionLabels;
        AlwaysShowTimelineGroupLabels = current.AlwaysShowTimelineGroupLabels;

        this.WhenAnyValue(x => x.DefaultVideoPlayer)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.DefaultVideoPlayer = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.AutoplayOnSongOpen)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.AutoplayOnSongOpen = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.DefaultPlaybackSpeed)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.DefaultPlaybackSpeed = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.LoopBoundaryAudioPreviewSeconds)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.LoopBoundaryAudioPreviewSeconds = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ShowTimelineSectionLabels)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.ShowTimelineSectionLabels = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.AlwaysShowTimelineGroupLabels)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.AlwaysShowTimelineGroupLabels = v))
            .DisposeWith(Disposables);
    }
}
