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
        ISettingsService settingsService,
        IVlcInitializationService vlcInitializationService,
        IVideoStorageService videoStorageService,
        MediaControlsFactory mediaControlsFactory)
        : base(songDataService, settingsService, mediaControlsFactory)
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
                (media, player) => media != null && player != null)
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToPropertyEx(this, x => x.CanShowPlayer)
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
            var player = await Task.Run(() => new MediaPlayer(libVlc));

            if (_isDisposed)
            {
                player.Dispose();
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

        using var vlcMedia = new Media(_libVlc, videoPath);
        MediaPlayer.Media = vlcMedia;

        InternalIsReady = true;
        InternalStatusText = "Ready";

        // Initial volume sync
        MediaPlayer.Volume = (int)InternalVolume;

        // Parse asynchronously so Duration is known without starting playback,
        // making loop section markers visible on the timeline immediately.
        try
        {
            await vlcMedia.Parse(MediaParseOptions.ParseLocal);
            if (vlcMedia.Duration >= 0)
                InternalDuration = TimeSpan.FromMilliseconds(vlcMedia.Duration);
        }
        catch { }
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
                // Stop and dispose on a background thread — VLC's Stop() can block
                // for hundreds of milliseconds while flushing decoder threads.
                _ = Task.Run(() =>
                {
                    try
                    {
                        if (playerToDispose.IsPlaying)
                            playerToDispose.Stop();

                        playerToDispose.Media?.Dispose();
                        playerToDispose.Media = null;
                        playerToDispose.Dispose();
                    }
                    catch { }
                });
            }

            // _libVlc is owned by IVlcInitializationService — do not dispose here.
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}