using System.Reactive;
using LibVLCSharp.Shared;
using ReactiveUI;
using YoutubeExplode;
using ReactiveUI.Fody.Helpers;
using System.Text.RegularExpressions;
using YoutubeExplode.Videos.Streams;
using System.Threading;
using Avalonia.Threading;
using SongLibrary.Services.Contracts;

namespace SongLibrary.ViewModels;

public class VideoPlayerViewModel : ViewModelBase
{
    private static bool _vlcInitialized = false;

    private readonly LibVLC _libVlc;
    private YoutubeClient _youtubeClient;
    // private Media? _currentMedia;
    private readonly string[] _commandLineOptions =
    {
        //"--verbose=2",
        // "--network-caching=1500"
        // "--audio-filter=compressor",
        // "--compressor-rms-peak=0.00",
        // "--compressor-attack=24.00",
        // "--compressor-release=250.00",
        // "--compressor-threshold=-25.00",
        // "--compressor-ratio=2.00",
        // "--compressor-knee=4.50",
        // "--compressor-makeup-gain=17.00"
        "--network-caching=3000",          // Increase network cache (ms)
        "--file-caching=1500",             // File caching
        "--live-caching=1500",             // Live stream caching
        "--sout-mux-caching=1500",         // Muxer caching
        "--clock-jitter=0",                // Reduce clock jitter
        "--clock-synchro=0",               // Clock synchro
        "--prefetch-buffer-size=65536",    // Larger prefetch buffer
        "--prefetch-read-size=65536",      // Larger prefetch read size
    };
    private readonly ILoggingService _loggingService;

    [Reactive] public MediaPlayer MediaPlayer { get; set; }
    [Reactive] public bool IsPlaying { get; set; } = false; // Use ReactiveAttribute for automatic INPC
    [Reactive] public int SkipSeconds { get; set; } = 10;  // Default skip amount
    [Reactive] public string CurrentTime { get; set; } = "00:00:00";
    [Reactive] public string TotalTime { get; set; } = "-";
    [Reactive] public bool IsMediaLoaded { get; set; } = false;
    [Reactive] public bool IsBuffering { get; set; }


    private double _position;
    public double Position  // 0.0 to 1.0 (Progress)
    {
        get => _position;
        set
        {
            this.RaiseAndSetIfChanged(ref _position, value);
            UpdateMediaPlayerPosition(value);
        }
    }

    private int _volume;
    public int Volume
    {
        get => _volume;
        set
        {
            this.RaiseAndSetIfChanged(ref _volume, value);
            UpdateVolume(value);
        }
    }

    private double _playbackSpeed;
    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set
        {
            this.RaiseAndSetIfChanged(ref _playbackSpeed, value);
            UpdatePlaybackSpeed(value);
        }
    }

    // Commands
    public ReactiveCommand<Unit, Unit> PlayPauseCommand { get; }
    public ReactiveCommand<Unit, Unit> SkipForwardCommand { get; }
    public ReactiveCommand<Unit, Unit> SkipBackwardCommand { get; }

    public VideoPlayerViewModel(ILoggingService loggingService)
    {
        _youtubeClient = new YoutubeClient();
        _libVlc = new LibVLC(_commandLineOptions);
        MediaPlayer = new MediaPlayer(_libVlc) { EnableHardwareDecoding = true };
        AddDebugEventListeners(MediaPlayer);

        PlayPauseCommand = ReactiveCommand.Create(PlayPause);
        SkipForwardCommand = ReactiveCommand.Create(() => Skip(SkipSeconds));
        SkipBackwardCommand = ReactiveCommand.Create(() => Skip(-SkipSeconds));

        // Initialize Volume
        Volume = 50;  // Default Volume

        // Subscribe to events for progress updates and state changes
        MediaPlayer.TimeChanged += OnTimeChanged;
        MediaPlayer.Playing += OnPlaying;
        MediaPlayer.Paused += OnPaused;
        MediaPlayer.Stopped += OnStopped;
        MediaPlayer.LengthChanged += OnLengthChanged;
        MediaPlayer.Buffering += OnBuffering;

        // Default speed
        PlaybackSpeed = 1.0;
        _loggingService = loggingService;
    }

    private void AddDebugEventListeners(MediaPlayer mediaPlayer)
    {
        mediaPlayer.SeekableChanged += (obj, e) =>
        {
            _loggingService.Information($"SeekableChanged- {e.Seekable}");
        };
        mediaPlayer.PausableChanged += (obj, e) =>
        {
            _loggingService.Information($"PausableChanged- {e.Pausable}");
        };
        mediaPlayer.Buffering += (obj, e) =>
        {
            _loggingService.Information($"Buffering- {e.Cache}");
        };
        mediaPlayer.MediaChanged += (obj, e) =>
        {
            _loggingService.Information($"MediaChanged- {e.Media.Mrl}");
        };
        mediaPlayer.NothingSpecial += (obj, e) =>
        {
            _loggingService.Information($"NothingSpecial- {e}");
        };
        mediaPlayer.EncounteredError += (obj, e) =>
        {
            _loggingService.Information($"EncounteredError- {e}");
        };
        mediaPlayer.Opening += (obj, e) =>
        {
            _loggingService.Information($"Opening- {e}");
        };
        mediaPlayer.Forward += (obj, e) =>
        {
            _loggingService.Information($"Forward- {e}");
        };
        mediaPlayer.Backward += (obj, e) =>
        {
            _loggingService.Information($"Backward- {e}");
        };
        mediaPlayer.Vout += (obj, e) =>
        {
            _loggingService.Information($"Vout- count-{e.Count}");
        };
        mediaPlayer.ScrambledChanged += (obj, e) =>
        {
            _loggingService.Information($"ScrambledChanged- {e.Scrambled}");
        };
        mediaPlayer.Corked += (obj, e) =>
        {
            _loggingService.Information($"Corked- {e}");
        };
        mediaPlayer.Uncorked += (obj, e) =>
        {
            _loggingService.Information($"Uncorked- {e}");
        };
    }

    public async Task LoadVideo(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return;

        try
        {
            if (!_vlcInitialized)
            {
                await InitializeVLCAsync();
            }

            IsBuffering = true;
            MediaPlayer.Stop();

            var media = await Task.Run(async () => await GetMediaFromYoutubeLink(url));
            media.AddOption(":network-caching=3000");
            media.AddOption(":sout-mux-caching=1500");
            media.AddOption(":http-reconnect");

            MediaPlayer.Play(media);
            IsMediaLoaded = true;
        }
        catch (Exception ex)
        {
            // In a real app, you'd want to log this and show a user-friendly error
            Console.WriteLine($"Error loading video: {ex.Message}");
        }
    }

    private async Task InitializeVLCAsync()
    {
        return;
        try
        {
            await Task.Run(() =>
            {
                Core.Initialize();
                Console.WriteLine("LibVLCSharp initialized in the background.");
            });

            _vlcInitialized = true;
            Console.WriteLine("LibVLCSharp initialization complete.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error initializing LibVLCSharp: {ex}");
        }
    }

    private async Task<Media> GetMediaFromYoutubeLink(string url)
    {
        var videoId = GetYoutubeVideoId(url);
        if (videoId == null)
            return null; // Todo: Log error

        var manifest = await _youtubeClient.Videos.Streams.GetManifestAsync(videoId);

        var audioMedia = new Media(_libVlc, GetAudioStreamUrl(manifest), FromType.FromLocation);
        var videoMedia = new Media(_libVlc, GetVideoStreamUrl(manifest), FromType.FromLocation);
        videoMedia.AddOption($":input-slave={audioMedia.Mrl}");

        return videoMedia;
    }

    private string GetAudioStreamUrl(StreamManifest manifest)
    {
        return manifest.GetAudioOnlyStreams()
            .Where(x => x.Container == Container.Mp4)
            .OrderByDescending(x => x.Bitrate.BitsPerSecond)
            .FirstOrDefault()?.Url ?? "";
    }

    private string GetVideoStreamUrl(StreamManifest manifest)
    {
        // Try 720p first, fall back to lower qualities if not available
        return manifest.GetVideoOnlyStreams()
            .Where(x => x.Container == Container.Mp4)
            .OrderBy(x => Math.Abs(x.VideoResolution.Height - 720)) // Closest to 720p
            .FirstOrDefault()?.Url ?? "";
    }

    private string? GetYoutubeVideoId(string url)
    {
        // Regular expression to match YouTube video IDs in various URL formats
        var pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success)
        {
            return match.Groups[1].Value;
        }
        return null;
    }

    private void PlayPause()
    {
        if (MediaPlayer.IsPlaying)
        {
            MediaPlayer.Pause();
        }
        else
        {
            MediaPlayer.Play();
        }
    }

    private void Skip(int seconds)
    {
        if (MediaPlayer == null) return;

        // Pause during seek to reduce buffering
        bool wasPlaying = MediaPlayer.IsPlaying;
        if (wasPlaying)
            MediaPlayer.Pause();

        MediaPlayer.Time += seconds * 1000;

        // Resume after short delay to allow buffer
        if (wasPlaying)
        {
            Task.Delay(100).ContinueWith(_ =>
            {
                Dispatcher.UIThread.Post(() => MediaPlayer.Play());
            });
        }
    }

    private void UpdateMediaPlayerPosition(double position)
    {
        if (MediaPlayer != null)
        {
            MediaPlayer.Position = (float)position;
        }
    }

    public void UpdateVolume(int newVolume)
    {
        if (MediaPlayer != null)
        {
            MediaPlayer.Volume = newVolume;
        }
    }

    public void UpdatePlaybackSpeed(double speed)
    {
        if (MediaPlayer != null)
        {
            MediaPlayer.SetRate((float)speed);
        }
    }

    private void OnTimeChanged(object sender, MediaPlayerTimeChangedEventArgs e)
    {
        // Bypass setter logic, avoid infinite loop
        _position = (double)MediaPlayer.Time / MediaPlayer.Length; // (0.0 to 1.0)
        this.RaisePropertyChanged(nameof(Position));

        CurrentTime = TimeSpan.FromMilliseconds(MediaPlayer.Time).ToString(@"hh\:mm\:ss");
    }

    private void OnPlaying(object sender, EventArgs e)
    {
        _loggingService.Information($"{nameof(OnPlaying)}");
        IsPlaying = true;
    }

    private void OnPaused(object sender, EventArgs e)
    {
        _loggingService.Information($"{nameof(OnPaused)}");
        IsPlaying = false;
    }

    private void OnStopped(object sender, EventArgs e)
    {
        _loggingService.Information($"{nameof(OnStopped)}");
        IsPlaying = false;
    }

    private void OnLengthChanged(object sender, MediaPlayerLengthChangedEventArgs e)
    {
        _loggingService.Information($"{nameof(OnLengthChanged)}- {e.Length}");
        TotalTime = TimeSpan.FromMilliseconds(MediaPlayer.Length).ToString(@"hh\:mm\:ss");
    }

    private void OnBuffering(object sender, MediaPlayerBufferingEventArgs e)
    {
        IsBuffering = e.Cache < 100;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            MediaPlayer?.Stop();
            // _currentMedia?.Dispose();
            MediaPlayer?.Dispose();
            _libVlc?.Dispose();
        }
        base.Dispose(disposing);
    }
}