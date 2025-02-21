using System.Reactive;
using LibVLCSharp.Shared;
using ReactiveUI;
using YoutubeExplode;
using ReactiveUI.Fody.Helpers;
using System.Text.RegularExpressions;
using YoutubeExplode.Videos.Streams;
using System.Threading;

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
        "--audio-filter=compressor",
        "--compressor-rms-peak=0.00",
        "--compressor-attack=24.00",
        "--compressor-release=250.00",
        "--compressor-threshold=-25.00",
        "--compressor-ratio=2.00",
        "--compressor-knee=4.50",
        "--compressor-makeup-gain=17.00"
    };

    [Reactive] public MediaPlayer MediaPlayer { get; set; }
    [Reactive] public bool IsPlaying { get; set; } = false; // Use ReactiveAttribute for automatic INPC
    [Reactive] public int SkipSeconds { get; set; } = 10;  // Default skip amount
    [Reactive] public string CurrentTime { get; set; } = "00:00:00";
    [Reactive] public string TotalTime { get; set; } = "00:00:00";
    [Reactive] public bool IsMediaLoaded { get; set; } = false;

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

    public VideoPlayerViewModel()
    {
        _youtubeClient = new YoutubeClient();
        _libVlc = new LibVLC(_commandLineOptions);
        MediaPlayer = new MediaPlayer(_libVlc);
        MediaPlayer.EnableHardwareDecoding = true;

        PlayPauseCommand = ReactiveCommand.Create(PlayPause);
        SkipForwardCommand = ReactiveCommand.Create(() => Skip(SkipSeconds));
        SkipBackwardCommand = ReactiveCommand.Create(() => Skip(-SkipSeconds));

        // Initialize Volume
        Volume = 50;  // Default Volume

        //Subscribe to events for progress updates and state changes
        MediaPlayer.TimeChanged += OnTimeChanged;
        MediaPlayer.Playing += OnPlaying;
        MediaPlayer.Paused += OnPaused;
        MediaPlayer.Stopped += OnStopped;
        MediaPlayer.LengthChanged += OnLengthChanged;

        //Default speed
        PlaybackSpeed = 1.0;

        // ThreadPool.QueueUserWorkItem(_ => videoProgress.Dispatcher.Invoke(() => videoProgress.Value = 0));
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

            // Stop current playback
            MediaPlayer.Stop();

            // Dispose of previous media
            // _currentMedia?.Dispose();

            using var media = await GetMediaFromYoutubeLink(url);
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
        return manifest.GetVideoOnlyStreams()
            .Where(x => x.Container == Container.Mp4 && x.VideoQuality.Label == "1080p")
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
        MediaPlayer.Time += seconds * 1000; // Time is in milliseconds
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
        // this.RaiseAndSetIfChanged(ref _position, (double)MediaPlayer.Time / MediaPlayer.Length); // (0.0 to 1.0)

        CurrentTime = TimeSpan.FromMilliseconds(MediaPlayer.Time).ToString(@"hh\:mm\:ss");
    }

    private void OnPlaying(object sender, EventArgs e)
    {
        IsPlaying = true;
    }

    private void OnPaused(object sender, EventArgs e)
    {
        IsPlaying = false;
    }

    private void OnStopped(object sender, EventArgs e)
    {
        IsPlaying = false;
    }

    private void OnLengthChanged(object sender, MediaPlayerLengthChangedEventArgs e)
    {
        TotalTime = TimeSpan.FromMilliseconds(MediaPlayer.Length).ToString(@"hh\:mm\:ss");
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