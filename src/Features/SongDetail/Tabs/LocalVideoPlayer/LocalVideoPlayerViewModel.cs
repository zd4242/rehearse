using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Features.Shared;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public class LocalVideoPlayerViewModel : VideoPlayerViewModelBase<LocalVideoMedia>
{
    private readonly IVlcInitializationService _vlcInitializationService;
    private readonly IVideoStorageService _videoStorageService;
    private readonly IVideoStoryboardService _storyboardService;
    private readonly IVideoWaveformService _waveformService;
    private readonly IVideoThumbnailService _thumbnailService;
    private readonly ILoggingService _loggingService;
    private LibVLC? _libVlc;
    private CancellationTokenSource? _storyboardCts;
    private CancellationTokenSource? _waveformCts;
    private CancellationTokenSource? _thumbnailCts;
    private TimeSpan? _pendingStartSeek;
    private bool _hasAppliedInitialPlaybackSettings;
    private bool _awaitingSeekSettleForRateRestore;
    private int _seekGeneration;

    private bool _isDisposed;

    [Reactive] public MediaPlayer? MediaPlayer { get; set; }
    [Reactive] public Bitmap? Thumbnail { get; private set; }
    [Reactive] public bool HasStartedPlayback { get; private set; }

    [ObservableAsProperty] public bool CanShowPlayer { get; }
    [ObservableAsProperty] public bool ShowVideoView { get; }
    [ObservableAsProperty] public bool ShowPausedOverlay { get; }

    public ReactiveCommand<Unit, Unit> PlayFromOverlayCommand { get; }

    /// <summary>
    /// Completes once VLC has stopped and released the video file. Disposal hands the player off
    /// to a background thread, so await this before touching the file.
    /// </summary>
    public Task PlayerReleased { get; private set; } = Task.CompletedTask;

    public LocalVideoPlayerViewModel(
        ISongDataService songDataService,
        ISettingsService settingsService,
        ISongStateService songStateService,
        IVlcInitializationService vlcInitializationService,
        IVideoStorageService videoStorageService,
        IVideoStoryboardService storyboardService,
        IVideoWaveformService waveformService,
        IVideoThumbnailService thumbnailService,
        ILoggingService loggingService,
        MediaControlsFactory mediaControlsFactory)
        : base(songDataService, settingsService, songStateService, mediaControlsFactory)
    {
        _vlcInitializationService = vlcInitializationService;
        _videoStorageService = videoStorageService;
        _storyboardService = storyboardService;
        _waveformService = waveformService;
        _thumbnailService = thumbnailService;
        _loggingService = loggingService;

        PlayFromOverlayCommand = ReactiveCommand.Create(
                TogglePlayPause,
                this.WhenAnyValue(x => x.InternalIsReady))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Media, x => x.MediaPlayer, x => x.HasConfiguredState)
            .Where(tuple => tuple.Item1 != null && tuple.Item2 != null && tuple.Item3)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializeMedia(tuple.Item1!))
            .DisposeWith(Disposables);

        Observable.CombineLatest(
                this.WhenAnyValue(x => x.Media),
                this.WhenAnyValue(x => x.MediaPlayer),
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

        RxApp.MainThreadScheduler.Schedule(InitializeAsync);
    }

    private async void InitializeAsync()
    {
        try
        {
            // LibVLC is a shared singleton pre-created at app startup — cheap to await.
            // Only MediaPlayer needs to be created per instance.
            var libVlc = await _vlcInitializationService.GetLibVlcAsync();
            var player = await Task.Run(() => new MediaPlayer(libVlc)
            {
                EnableMouseInput = false,
                EnableKeyInput = false,
            });

            if (_isDisposed)
            {
                player.Dispose();
                return;
            }

            _libVlc = libVlc;
            MediaPlayer = player;

            SetupVlcEvents(player);
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to initialize the VLC media player", ex);
            if (!_isDisposed)
            {
                InternalStatusText = $"VLC Error: {ex.Message}";
            }
        }
    }

    /// <summary>
    /// LibVLC raises these on its own event thread, where calling back into the player can deadlock,
    /// so each one is applied on the UI thread before anything downstream reacts to it.
    /// </summary>
    private void SetupVlcEvents(MediaPlayer player)
    {
        player.TimeChanged += (_, e) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_pendingStartSeek != null)
                    return;

                RestorePlaybackRateIfPending();
                InternalCurrentTime = TimeSpan.FromMilliseconds(e.Time);
            });

        player.LengthChanged += (_, e) =>
            Dispatcher.UIThread.Post(() => InternalDuration = TimeSpan.FromMilliseconds(e.Length));

        player.Playing += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!HasStartedPlayback)
                HasStartedPlayback = true;

            UpdateState(true, "Playing");
            ApplyPendingPlaybackSettings();
        });
        player.SeekableChanged += (_, e) => Dispatcher.UIThread.Post(() =>
        {
            if (e.Seekable != 0)
                ApplyPendingStartSeekIfPossible();
        });
        player.Paused += (_, _) => Dispatcher.UIThread.Post(() => UpdateState(false, "Paused"));
        player.Stopped += (_, _) => Dispatcher.UIThread.Post(() => UpdateState(false, "Stopped"));
        player.EndReached += (_, _) => Dispatcher.UIThread.Post(() => UpdateState(false, "Ended"));

        player.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            InternalStatusText = "Error loading file";
            InternalIsReady = false;
        });
    }

    private void ApplyPendingPlaybackSettings()
    {
        if (MediaPlayer == null)
            return;

        if (!_hasAppliedInitialPlaybackSettings)
        {
            _hasAppliedInitialPlaybackSettings = true;
            MediaPlayer.Volume = (int)Math.Round(Math.Clamp(InternalVolume, 0, MaxVolume));
            MediaPlayer.SetRate((float)InternalPlaybackRate);
        }

        ApplyPendingStartSeekIfPossible();
    }

    private void ApplyPendingStartSeekIfPossible()
    {
        if (_pendingStartSeek is not { } pending || MediaPlayer == null || !MediaPlayer.IsSeekable)
            return;

        _pendingStartSeek = null;
        SeekPlayerAtUnityRate(pending);
    }

    private void UpdateState(bool playing, string status)
    {
        InternalIsPlaying = playing;
        InternalStatusText = status;
    }

    private async void InitializeMedia(LocalVideoMedia media)
    {
        if (MediaPlayer == null || _libVlc == null)
            return;

        var videoPath = _videoStorageService.GetVideoPath(media.VideoId);

        if (!File.Exists(videoPath))
        {
            InternalStatusText = "File not found";
            return;
        }

        try
        {
            _hasAppliedInitialPlaybackSettings = false;
            _awaitingSeekSettleForRateRestore = false;
            _seekGeneration++;
            HasStartedPlayback = false;
            CancelThumbnailLoad();
            SetThumbnail(null);

            using var vlcMedia = new Media(_libVlc, videoPath);
            MediaPlayer.Media = vlcMedia;

            InternalIsReady = true;
            InternalStatusText = "Ready";

            // Initial volume and playback rate sync
            MediaPlayer.Volume = (int)Math.Round(Math.Clamp(InternalVolume, 0, MaxVolume));
            MediaPlayer.SetRate((float)InternalPlaybackRate);

            // Parse asynchronously so Duration is known without starting playback,
            // making loop section markers and restored start position accurate immediately.
            await vlcMedia.Parse(MediaParseOptions.ParseLocal);
            if (_isDisposed)
                return;

            var duration = vlcMedia.Duration >= 0
                ? TimeSpan.FromMilliseconds(vlcMedia.Duration)
                : TimeSpan.Zero;

            if (duration > TimeSpan.Zero)
            {
                InternalDuration = duration;
                _ = LoadStoryboardAsync(media.VideoId, videoPath, duration);
                _ = LoadWaveformAsync(media.VideoId, videoPath, duration);
            }

            var targetStart = InitialRestorePlan?.ResolveStartPosition(duration) ?? TimeSpan.Zero;
            IsRestoringState = true;
            try
            {
                InternalCurrentTime = targetStart;
                _pendingStartSeek = targetStart > TimeSpan.Zero ? targetStart : null;
                MediaControlsViewModel.SuppressAutoTrackSelection = false;
            }
            finally
            {
                IsRestoringState = false;
            }

            if (InitialRestorePlan?.Autoplay == true)
            {
                HasStartedPlayback = true;
                MediaPlayer.Play();
            }
            else
            {
                _ = LoadThumbnailAsync(media.VideoId, videoPath, targetStart);
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to load local video {videoPath}", ex);
        }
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

    public override void Play()
    {
        if (MediaPlayer == null)
            return;

        if (!HasStartedPlayback)
        {
            HasStartedPlayback = true;
            CancelThumbnailLoad();
        }

        MediaPlayer.Play();
    }

    public override void Pause() => MediaPlayer?.Pause();

    public void TogglePlayPause()
    {
        if (!InternalIsReady)
            return;

        MediaControlsViewModel.PlayPauseCommand.Execute().Subscribe();
    }

    public override void SeekTo(TimeSpan time)
    {
        var clamped = ClampToDuration(time);
        ApplySeek(clamped);
        PersistPositionNow(clamped);
    }

    public override void SeekPausedTo(TimeSpan time)
    {
        var clamped = ClampToDuration(time);
        if (MediaPlayer != null && MediaPlayer.IsPlaying)
            MediaPlayer.Pause();

        ApplySeek(clamped);
    }

    private TimeSpan ClampToDuration(TimeSpan time)
    {
        var clamped = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        if (InternalDuration > TimeSpan.Zero && clamped > InternalDuration)
            clamped = InternalDuration;

        return clamped;
    }

    private void ApplySeek(TimeSpan clamped)
    {
        if (MediaPlayer != null && MediaPlayer.IsSeekable)
        {
            _pendingStartSeek = null;
            SeekPlayerAtUnityRate(clamped);
            InternalCurrentTime = clamped;
        }
        else
        {
            _pendingStartSeek = clamped;
            InternalCurrentTime = clamped;
        }
    }

    // LibVLC 3.x mis-scales post-keyframe preroll offsets by the active playback rate, causing
    // multi-second forward jumps (>1x) or freezes (<1x). Seeking at 1.0x and restoring the rate
    // on the first post-seek TimeChanged avoids the preroll clock error.
    private void SeekPlayerAtUnityRate(TimeSpan target)
    {
        if (MediaPlayer == null)
            return;

        var targetMs = (long)target.TotalMilliseconds;
        var restoreRate = Math.Abs(InternalPlaybackRate - 1.0) > 0.001;

        _awaitingSeekSettleForRateRestore = false;
        var seekGen = ++_seekGeneration;

        if (restoreRate)
            MediaPlayer.SetRate(1.0f);

        MediaPlayer.Time = targetMs;

        if (restoreRate)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_seekGeneration == seekGen)
                    _awaitingSeekSettleForRateRestore = true;
            });
        }
    }

    private void RestorePlaybackRateIfPending()
    {
        if (!_awaitingSeekSettleForRateRestore)
            return;

        _awaitingSeekSettleForRateRestore = false;
        MediaPlayer?.SetRate((float)InternalPlaybackRate);
    }

    public override void SetPlaybackRate(double rate)
    {
        var clamped = Math.Clamp(rate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.MaxPlaybackRate);
        InternalPlaybackRate = clamped;
        if (!_awaitingSeekSettleForRateRestore)
            MediaPlayer?.SetRate((float)clamped);
    }

    public override void SetVolume(double volume)
    {
        var clampedVolume = Math.Clamp(volume, 0, MaxVolume);

        // Recorded even before the player exists; InitializeMedia applies it once media loads.
        base.SetVolume(clampedVolume);

        if (MediaPlayer != null)
            MediaPlayer.Volume = (int)Math.Round(clampedVolume);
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
            var playerToDispose = MediaPlayer;
            MediaPlayer = null;

            if (playerToDispose != null)
            {
                // Stop and dispose on a background thread — VLC's Stop() can block
                // for hundreds of milliseconds while flushing decoder threads.
                PlayerReleased = Task.Run(() =>
                {
                    try
                    {
                        if (playerToDispose.IsPlaying)
                            playerToDispose.Stop();

                        playerToDispose.Media?.Dispose();
                        playerToDispose.Media = null;
                        playerToDispose.Dispose();
                    }
                    catch (Exception ex)
                    {
                        _loggingService.Error("Failed to release the VLC media player", ex);
                    }
                });
            }

            // _libVlc is owned by IVlcInitializationService — do not dispose here.
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}