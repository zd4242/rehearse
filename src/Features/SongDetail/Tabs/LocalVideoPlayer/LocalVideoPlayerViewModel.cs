using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Features.Shared;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Models.Media;
using Rehearse.Platform.Mpv;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public class LocalVideoPlayerViewModel : VideoPlayerViewModelBase<LocalVideoMedia>
{
    private readonly IMpvLibraryService _mpvLibraryService;
    private readonly IVideoStorageService _videoStorageService;
    private readonly IVideoStoryboardService _storyboardService;
    private readonly IVideoWaveformService _waveformService;
    private readonly IVideoThumbnailService _thumbnailService;
    private readonly ILoggingService _loggingService;
    private CancellationTokenSource? _storyboardCts;
    private CancellationTokenSource? _waveformCts;
    private CancellationTokenSource? _thumbnailCts;
    private Guid? _loadedMediaVideoId;
    private string? _loadedVideoPath;
    private TimeSpan _initialTargetStart;
    private bool _hasLoadedDurationAssets;
    private bool _isAtEof;
    private bool _isDisposed;

    private readonly Subject<Unit> _switchToYouTubeRequestedSubject = new();
    public IObservable<Unit> SwitchToYouTubeRequested => _switchToYouTubeRequestedSubject.AsObservable();

    [Reactive] public MpvPlayer? Player { get; private set; }
    [Reactive] public Bitmap? Thumbnail { get; private set; }
    [Reactive] public bool HasStartedPlayback { get; private set; }
    [Reactive] public string? LoadErrorMessage { get; private set; }

    [ObservableAsProperty] public bool CanShowPlayer { get; }
    [ObservableAsProperty] public bool ShowVideoView { get; }
    [ObservableAsProperty] public bool ShowPausedOverlay { get; }
    [ObservableAsProperty] public bool HasLoadError { get; }
    [ObservableAsProperty] public bool CanFallbackToYouTube { get; }

    public ReactiveCommand<Unit, Unit> PlayFromOverlayCommand { get; }
    public ReactiveCommand<Unit, Unit> RequestSwitchToYouTubeCommand { get; }

    /// <summary>
    /// Completes once libmpv has stopped and released the video file. Disposal hands the player off
    /// to a background thread, so await this before touching the file.
    /// </summary>
    public Task PlayerReleased { get; private set; } = Task.CompletedTask;

    public LocalVideoPlayerViewModel(
        ISongDataService songDataService,
        ISettingsService settingsService,
        ISongStateService songStateService,
        IMpvLibraryService mpvLibraryService,
        IVideoStorageService videoStorageService,
        IVideoStoryboardService storyboardService,
        IVideoWaveformService waveformService,
        IVideoThumbnailService thumbnailService,
        ILoggingService loggingService,
        MediaControlsFactory mediaControlsFactory)
        : base(songDataService, settingsService, songStateService, mediaControlsFactory)
    {
        _mpvLibraryService = mpvLibraryService;
        _videoStorageService = videoStorageService;
        _storyboardService = storyboardService;
        _waveformService = waveformService;
        _thumbnailService = thumbnailService;
        _loggingService = loggingService;

        PlayFromOverlayCommand = ReactiveCommand.Create(
                TogglePlayPause,
                this.WhenAnyValue(x => x.InternalIsReady))
            .DisposeWith(Disposables);

        var hasYouTubeSource = this.WhenAnyValue(x => x.Media)
            .Select(m => m != null
                ? m.WhenAnyValue(x => x.SourceYouTubeUrl).Select(url => !string.IsNullOrWhiteSpace(url))
                : Observable.Return(false))
            .Switch();

        hasYouTubeSource
            .ToPropertyEx(this, x => x.CanFallbackToYouTube)
            .DisposeWith(Disposables);

        RequestSwitchToYouTubeCommand = ReactiveCommand.Create(
                () => _switchToYouTubeRequestedSubject.OnNext(Unit.Default),
                hasYouTubeSource)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.LoadErrorMessage)
            .Select(msg => !string.IsNullOrWhiteSpace(msg))
            .ToPropertyEx(this, x => x.HasLoadError)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Media, x => x.HasConfiguredState)
            .Where(tuple => tuple.Item1 != null && tuple.Item2)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple => _ = InitializeMediaAsync(tuple.Item1!))
            .DisposeWith(Disposables);

        Observable.CombineLatest(
                this.WhenAnyValue(x => x.Media),
                this.WhenAnyValue(x => x.Player),
                (media, player) => media != null && player != null)
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToPropertyEx(this, x => x.CanShowPlayer)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CanShowPlayer, x => x.HasStartedPlayback,
                (canShow, started) => canShow && started)
            .ToPropertyEx(this, x => x.ShowVideoView)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CanShowPlayer, x => x.HasStartedPlayback,
                (canShow, started) => canShow && !started)
            .ToPropertyEx(this, x => x.ShowPausedOverlay)
            .DisposeWith(Disposables);
    }

    private async Task InitializeMediaAsync(LocalVideoMedia media)
    {
        var videoPath = _videoStorageService.GetVideoPath(media.VideoId);
        if (!File.Exists(videoPath))
        {
            InternalStatusText = "File not found";
            LoadErrorMessage = "The local video file could not be found on disk.";
            InternalIsReady = false;
            return;
        }

        LoadErrorMessage = null;

        try
        {
            var player = Player;
            if (player == null)
            {
                await _mpvLibraryService.EnsureLoadedAsync();
                if (_isDisposed)
                    return;

                player = await Task.Run(() => MpvPlayer.Create(_loggingService));
                if (_isDisposed)
                {
                    _ = player.ReleaseAsync();
                    return;
                }

                SetupMpvEvents(player);
                Player = player;
            }

            HasStartedPlayback = false;
            _isAtEof = false;
            _hasLoadedDurationAssets = false;
            _loadedMediaVideoId = media.VideoId;
            _loadedVideoPath = videoPath;

            CancelStoryboardLoad();
            CancelWaveformLoad();
            CancelThumbnailLoad();
            SetThumbnail(null);

            var targetStart = InitialRestorePlan?.ResolveStartPosition(TimeSpan.Zero) ?? TimeSpan.Zero;
            _initialTargetStart = targetStart;
            var autoplay = InitialRestorePlan?.Autoplay == true;

            IsRestoringState = true;
            try
            {
                InternalCurrentTime = targetStart;
                InternalIsReady = true;
                InternalStatusText = autoplay ? "Playing" : "Ready";
            }
            finally
            {
                IsRestoringState = false;
            }

            if (autoplay)
                HasStartedPlayback = true;
            else
                _ = LoadThumbnailAsync(media.VideoId, videoPath, targetStart);

            player.LoadFile(
                videoPath,
                targetStart,
                startPaused: !autoplay,
                volume: InternalVolume,
                speed: InternalPlaybackRate);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to initialize local video {videoPath}", ex);
            if (!_isDisposed)
            {
                InternalStatusText = $"Player Error: {ex.Message}";
                LoadErrorMessage = $"Failed to load the local video player: {ex.Message}";
                InternalIsReady = false;
            }
        }
    }

    private void SetupMpvEvents(MpvPlayer player)
    {
        player.TimePositionChanged += time =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDisposed)
                    return;

                InternalCurrentTime = time;
            });

        player.DurationChanged += duration =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDisposed)
                    return;

                InternalDuration = duration;

                if (!_hasLoadedDurationAssets && duration > TimeSpan.Zero && _loadedMediaVideoId is { } videoId && _loadedVideoPath is { } path)
                {
                    _hasLoadedDurationAssets = true;
                    _ = LoadStoryboardAsync(videoId, path, duration);
                    _ = LoadWaveformAsync(videoId, path, duration);

                    var resolvedStart = InitialRestorePlan?.ResolveStartPosition(duration) ?? TimeSpan.Zero;
                    if (resolvedStart == TimeSpan.Zero && _initialTargetStart > TimeSpan.Zero)
                    {
                        _initialTargetStart = TimeSpan.Zero;
                        IsRestoringState = true;
                        try
                        {
                            Player?.SeekExact(TimeSpan.Zero);
                            InternalCurrentTime = TimeSpan.Zero;
                        }
                        finally
                        {
                            IsRestoringState = false;
                        }

                        if (!HasStartedPlayback)
                            _ = LoadThumbnailAsync(videoId, path, TimeSpan.Zero);
                    }
                }
            });

        player.PausedChanged += paused =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDisposed)
                    return;

                if (!paused && !HasStartedPlayback)
                    HasStartedPlayback = true;

                if (_isAtEof && paused)
                {
                    UpdateState(false, "Ended");
                    return;
                }

                UpdateState(!paused, paused ? "Paused" : "Playing");
            });

        player.EofReachedChanged += eof =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDisposed)
                    return;

                _isAtEof = eof;
                if (eof)
                    UpdateState(false, "Ended");
            });

        player.FileLoaded += () =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDisposed)
                    return;

                InternalIsReady = true;
                MediaControlsViewModel.SuppressAutoTrackSelection = false;
            });

        player.PlaybackError += message =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDisposed)
                    return;

                _loggingService.Error($"libmpv playback error: {message}");
                InternalStatusText = "Error loading file";
                InternalIsReady = false;
            });
    }

    private void UpdateState(bool playing, string status)
    {
        InternalIsPlaying = playing;
        InternalStatusText = status;
    }

    private async Task LoadStoryboardAsync(Guid videoId, string videoPath, TimeSpan duration)
    {
        CancelStoryboardLoad();
        if (_isDisposed)
            return;

        var cts = new CancellationTokenSource();
        _storyboardCts = cts;
        var storyboard = await _storyboardService.GetLocalStoryboardAsync(videoId, videoPath, duration, cts.Token);

        if (_isDisposed || cts.IsCancellationRequested)
        {
            storyboard?.Dispose();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_isDisposed || cts.IsCancellationRequested)
            {
                storyboard?.Dispose();
                return;
            }

            MediaControlsViewModel.SetStoryboard(storyboard);
        });
    }

    private void CancelStoryboardLoad()
    {
        var cts = _storyboardCts;
        _storyboardCts = null;
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task LoadWaveformAsync(Guid videoId, string videoPath, TimeSpan duration)
    {
        CancelWaveformLoad();
        if (_isDisposed)
            return;

        var cts = new CancellationTokenSource();
        _waveformCts = cts;
        var waveform = await _waveformService.GetLocalWaveformAsync(videoId, videoPath, duration, cts.Token);

        if (_isDisposed || cts.IsCancellationRequested)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_isDisposed || cts.IsCancellationRequested)
                return;

            MediaControlsViewModel.SetWaveform(waveform);
        });
    }

    private void CancelWaveformLoad()
    {
        var cts = _waveformCts;
        _waveformCts = null;
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task LoadThumbnailAsync(Guid videoId, string videoPath, TimeSpan position)
    {
        CancelThumbnailLoad();
        if (_isDisposed || HasStartedPlayback)
            return;

        var cts = new CancellationTokenSource();
        _thumbnailCts = cts;
        var thumbnail = await _thumbnailService.GetLocalThumbnailAsync(videoId, videoPath, position, cts.Token);

        if (_isDisposed || cts.IsCancellationRequested)
        {
            thumbnail?.Dispose();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_isDisposed || cts.IsCancellationRequested || HasStartedPlayback)
            {
                thumbnail?.Dispose();
                return;
            }

            SetThumbnail(thumbnail);
        });
    }

    private void CancelThumbnailLoad()
    {
        var cts = _thumbnailCts;
        _thumbnailCts = null;
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void SetThumbnail(Bitmap? next)
    {
        var previous = Thumbnail;
        Thumbnail = next;
        previous?.Dispose();
    }

    // --- IMediaPlayerAdapter Methods ---
    public override bool SupportsFinePlaybackRate => true;
    public override bool SupportsLiveScrubSeek => true;
    public override bool UsesLinearVolumeSlider => true;
    public override double MaxVolume => PlaybackDefaults.BoostedMaxVolume;
    public override double MaxPlaybackRate => PlaybackDefaults.BoostedMaxPlaybackRate;

    public override void Play()
    {
        if (Player == null)
            return;

        if (!HasStartedPlayback)
        {
            HasStartedPlayback = true;
            CancelThumbnailLoad();
        }

        if (_isAtEof)
        {
            _isAtEof = false;
            Player.SeekExact(TimeSpan.Zero);
            InternalCurrentTime = TimeSpan.Zero;
        }

        Player.Play();
    }

    public override void Pause() => Player?.Pause();

    public void TogglePlayPause()
    {
        if (!InternalIsReady)
            return;

        MediaControlsViewModel.PlayPauseCommand.Execute().Subscribe();
    }

    public override void SeekTo(TimeSpan time)
    {
        var clamped = MpvOptions.ClampPosition(time, InternalDuration);
        _isAtEof = false;
        Player?.SeekExact(clamped);
        InternalCurrentTime = clamped;
        PersistPositionNow(clamped);
    }

    public override void SeekPausedTo(TimeSpan time)
    {
        var clamped = MpvOptions.ClampPosition(time, InternalDuration);
        _isAtEof = false;
        if (!HasStartedPlayback)
        {
            HasStartedPlayback = true;
            CancelThumbnailLoad();
        }

        Player?.SeekPausedExact(clamped);
        InternalCurrentTime = clamped;
    }

    public override void SetPlaybackRate(double rate)
    {
        var clamped = MpvOptions.ClampPlaybackRate(rate);
        InternalPlaybackRate = clamped;
        Player?.SetSpeed(clamped);
    }

    public override void SetVolume(double volume)
    {
        var clampedVolume = MpvOptions.ClampVolume(volume);

        // Recorded even before the player exists; InitializeMediaAsync applies it once media loads.
        base.SetVolume(clampedVolume);
        Player?.SetVolume(clampedVolume);
    }

    protected override void Dispose(bool disposing)
    {
        if (_isDisposed)
            return;

        if (disposing)
        {
            CancelStoryboardLoad();
            CancelWaveformLoad();
            CancelThumbnailLoad();
            SetThumbnail(null);

            var playerToDispose = Player;
            Player = null;

            if (playerToDispose != null)
                PlayerReleased = playerToDispose.ReleaseAsync();

            _switchToYouTubeRequestedSubject.Dispose();
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}
