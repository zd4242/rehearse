using System.IO;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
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
    private LibVLC? _libVlc;

    private bool _isDisposed;

    [Reactive] public MediaPlayer? MediaPlayer { get; set; }

    [ObservableAsProperty] public bool CanShowPlayer { get; }

    public LocalVideoPlayerViewModel(
        ISongDataService songDataService,
        IModalService modalService,
        IVlcInitializationService vlcInitializationService,
        IVideoStorageService videoStorageService,
        MediaControlsFactory mediaControlsFactory)
        : base(songDataService, mediaControlsFactory)
    {
        _vlcInitializationService = vlcInitializationService;
        _videoStorageService = videoStorageService;

        this.WhenAnyValue(x => x.Media, x => x.MediaPlayer)
            .Where(tuple => tuple.Item1 != null && tuple.Item2 != null)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializeMedia(tuple.Item1!))
            .DisposeWith(Disposables);

        Observable.CombineLatest(
                this.WhenAnyValue(x => x.Media),
                this.WhenAnyValue(x => x.MediaPlayer),
                modalService.WhenAnyValue(x => x.IsModalOpen),
                (media, player, isModalOpen) =>
                    media != null &&
                    player != null &&
                    !isModalOpen
            )
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToPropertyEx(this, x => x.CanShowPlayer)
            .DisposeWith(Disposables);

        RxApp.MainThreadScheduler.Schedule(InitializeAsync);
    }

    private async void InitializeAsync()
    {
        try
        {
            // 1. Run HEAVY instantiation on a background thread.
            // We await the result, which prevents the UI thread from blocking 
            // while LibVLC loads plugins or initializes audio outputs.
            var (libVlc, player) = await Task.Run(async () =>
            {
                // Ensure the core library is loaded first
                await _vlcInitializationService.InitializeAsync();

                // Create instances here (background thread)
                var vlc = new LibVLC();
                var mp = new MediaPlayer(vlc);

                return (vlc, mp);
            });

            if (_isDisposed)
            {
                player.Dispose();
                libVlc.Dispose();
                return;
            }

            _libVlc = libVlc;
            MediaPlayer = player;

            SetupVlcEvents();
        }
        catch (Exception ex)
        {
            if (!_isDisposed)
            {
                InternalStatusText = $"VLC Error: {ex.Message}";
            }
        }
    }

    private void SetupVlcEvents()
    {
        if (MediaPlayer == null)
            return;

        MediaPlayer.TimeChanged += (_, e) =>
            InternalCurrentTime = TimeSpan.FromMilliseconds(e.Time);

        MediaPlayer.LengthChanged += (_, e) =>
            InternalDuration = TimeSpan.FromMilliseconds(e.Length);

        MediaPlayer.Playing += (_, _) => UpdateState(true, "Playing");
        MediaPlayer.Paused += (_, _) => UpdateState(false, "Paused");
        MediaPlayer.Stopped += (_, _) => UpdateState(false, "Stopped");
        MediaPlayer.EndReached += (_, _) => UpdateState(false, "Ended");

        MediaPlayer.EncounteredError += (_, _) =>
        {
            InternalStatusText = "Error loading file";
            InternalIsReady = false;
        };
    }

    private void UpdateState(bool playing, string status)
    {
        InternalIsPlaying = playing;
        InternalStatusText = status;
    }

    private void InitializeMedia(LocalVideoMedia media)
    {
        if (MediaPlayer == null || _libVlc == null)
            return;

        var videoPath = _videoStorageService.GetVideoPath(media.VideoId);

        if (!File.Exists(videoPath))
        {
            InternalStatusText = "File not found";
            return;
        }

        using var vlcMedia = new Media(_libVlc, videoPath);
        MediaPlayer.Media = vlcMedia;

        // Parsing allows us to get metadata (duration) before playing
        vlcMedia.Parse(MediaParseOptions.ParseLocal);

        InternalIsReady = true;
        InternalStatusText = "Ready";

        // Initial volume sync
        MediaPlayer.Volume = (int)InternalVolume;
    }

    // --- IMediaPlayerAdapter Methods ---
    public override void Play() => MediaPlayer?.Play();
    public override void Pause() => MediaPlayer?.Pause();

    public override void SeekTo(TimeSpan time)
    {
        if (MediaPlayer != null && MediaPlayer.IsSeekable)
        {
            MediaPlayer.Time = (long)time.TotalMilliseconds;
        }
    }

    public override void SetPlaybackRate(double rate)
    {
        if (MediaPlayer != null && MediaPlayer.SetRate((float)rate) >= 0)
        {
            InternalPlaybackRate = rate; // Update base property
        }
    }

    public override void SetVolume(double volume)
    {
        if (MediaPlayer == null)
            return;

        var clampedVolume = Math.Clamp(volume, 0, 100);

        base.SetVolume(clampedVolume); // Update base property
        MediaPlayer.Volume = (int)clampedVolume;
    }

    protected override void Dispose(bool disposing)
    {
        if (_isDisposed)
            return;

        if (disposing)
        {
            var playerToDispose = MediaPlayer;
            MediaPlayer = null;

            if (playerToDispose != null)
            {
                try
                {
                    // Ensure playback stops immediately
                    if (playerToDispose.IsPlaying)
                    {
                        playerToDispose.Stop();
                    }

                    // Detach media to force handle release
                    playerToDispose.Media?.Dispose();
                    playerToDispose.Media = null;

                    // Finally dispose the player
                    playerToDispose.Dispose();
                }
                catch { /* Ignore stop/dispose errors during shutdown */ }
            }

            _libVlc?.Dispose();
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}