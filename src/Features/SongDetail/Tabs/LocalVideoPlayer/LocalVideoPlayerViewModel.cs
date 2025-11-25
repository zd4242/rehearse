using System.IO;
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
    private readonly LibVLC _libVlc;

    private bool _isDisposed;

    private const string _appDataFolderName = "Rehearse";
    private const string _videoFolderName = "Videos";

    [Reactive] public MediaPlayer? MediaPlayer { get; set; }

    public LocalVideoPlayerViewModel(
        ISongDataService songDataService,
        MediaControlsFactory mediaControlsFactory)
        : base(songDataService, mediaControlsFactory) // Pass to base
    {
        // Initialize Core
        LibVLCSharp.Shared.Core.Initialize();

        _libVlc = new LibVLC();
        MediaPlayer = new MediaPlayer(_libVlc);

        SetupVlcEvents();

        // Load media when the Base.Media property is set
        this.WhenAnyValue(x => x.Media)
            .Where(m => m != null)
            .Subscribe(InitializeMedia)
            .DisposeWith(Disposables);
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
        if (MediaPlayer == null)
            return;

        var appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), _appDataFolderName);
        var videoPath = Path.Combine(appDataPath, _videoFolderName, $"{media.VideoId}.mp4");

        if (!File.Exists(videoPath))
        {
            InternalStatusText = "File not found";
            return;
        }

        using var vlcMedia = new LibVLCSharp.Shared.Media(_libVlc, videoPath);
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
        if (MediaPlayer != null)
        {
            var clampedVolume = Math.Clamp(volume, 0, 100);

            base.SetVolume(clampedVolume); // Update base property
            MediaPlayer.Volume = (int)clampedVolume;
        }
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
                // Optional: Unsubscribe events here if needed to be perfectly safe
                try
                {
                    playerToDispose.Stop();
                }
                catch { /* Ignore stop errors during shutdown */ }

                playerToDispose.Dispose();
            }

            _libVlc.Dispose();
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}