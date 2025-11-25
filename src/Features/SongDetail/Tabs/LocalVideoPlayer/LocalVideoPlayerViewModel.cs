using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using LibVLCSharp.Shared;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public class LocalVideoPlayerViewModel : ViewModelBase, IMediaPlayerAdapter
{
    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private readonly ISongDataService _songDataService;
    
    // Path construction constants matching your DownloaderService
    private const string _appDataFolderName = "Rehearse";
    private const string _videoFolderName = "Videos";

    [Reactive] public MediaControlsViewModel MediaControlsViewModel { get; private set; }
    [Reactive] public LocalVideoMedia? Media { get; set; }
    
    public LoopingManager LoopingManager { get; }

    // --- IMediaPlayerAdapter Implementation ---

    private readonly BehaviorSubject<TimeSpan> _currentTimeSubject = new(TimeSpan.Zero);
    public IObservable<TimeSpan> CurrentTime => _currentTimeSubject.AsObservable();

    private readonly BehaviorSubject<TimeSpan> _durationSubject = new(TimeSpan.Zero);
    public IObservable<TimeSpan> Duration => _durationSubject.AsObservable();

    private readonly BehaviorSubject<bool> _isPlayingSubject = new(false);
    public IObservable<bool> IsPlaying => _isPlayingSubject.AsObservable();

    private readonly BehaviorSubject<bool> _isReadySubject = new(false);
    public IObservable<bool> IsReady => _isReadySubject.AsObservable();

    private readonly BehaviorSubject<double> _playbackRateSubject = new(1.0);
    public IObservable<double> PlaybackRate => _playbackRateSubject.AsObservable();

    private readonly BehaviorSubject<string> _statusTextSubject = new("Loading...");
    public IObservable<string> PlaybackStatusText => _statusTextSubject.AsObservable();

    public IObservable<bool> CanControlPlayer => IsReady;

    private readonly BehaviorSubject<double> _volumeSubject = new(100);
    public IObservable<double> Volume => _volumeSubject.AsObservable();

    // Expose MediaPlayer for the View to bind the VideoView
    public MediaPlayer MediaPlayer => _mediaPlayer;

    public LocalVideoPlayerViewModel(
        ISongDataService songDataService,
        MediaControlsFactory mediaControlsFactory)
    {
        _songDataService = songDataService;
        LoopingManager = new LoopingManager();

        // Initialize Core (safe to call multiple times)
        LibVLCSharp.Shared.Core.Initialize();

        _libVlc = new LibVLC();
        _mediaPlayer = new MediaPlayer(_libVlc);

        // Setup Shared Media Controls
        MediaControlsViewModel = mediaControlsFactory(
            this,
            LoopingManager,
            async () =>
            {
                // Save logic if loop sections change
                // Assuming parent handles saving, but if we need to trigger it:
                // This callback mechanism might need the parent Song object or similar
                // For now, this is a placeholder matching your existing pattern
            }
        );

        SetupVlcEvents();

        // Load media when the Model property is set
        this.WhenAnyValue(x => x.Media)
            .Where(m => m != null)
            .Subscribe(InitializeMedia)
            .DisposeWith(Disposables);
            
        // Sync Loop Sections
        this.WhenAnyValue(x => x.Media)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(media =>
            {
                if (media != null)
                {
                    LoopingManager.LoopSections = media.LoopSections;
                    LoopingManager.SelectedLoopSections = (media.LoopSections.Count > 0)
                        ? [media.LoopSections.First()]
                        : [];
                }
            })
            .DisposeWith(Disposables);
    }

    private void SetupVlcEvents()
    {
        _mediaPlayer.TimeChanged += (_, e) => 
            _currentTimeSubject.OnNext(TimeSpan.FromMilliseconds(e.Time));
        
        _mediaPlayer.LengthChanged += (_, e) => 
            _durationSubject.OnNext(TimeSpan.FromMilliseconds(e.Length));
        
        _mediaPlayer.Playing += (_, _) => UpdateState(true, "Playing");
        _mediaPlayer.Paused += (_, _) => UpdateState(false, "Paused");
        _mediaPlayer.Stopped += (_, _) => UpdateState(false, "Stopped");
        _mediaPlayer.EndReached += (_, _) => UpdateState(false, "Ended");
        
        _mediaPlayer.EncounteredError += (_, _) => 
        {
            _statusTextSubject.OnNext("Error loading file");
            _isReadySubject.OnNext(false);
        };
    }

    private void UpdateState(bool playing, string status)
    {
        _isPlayingSubject.OnNext(playing);
        _statusTextSubject.OnNext(status);
    }

    private void InitializeMedia(LocalVideoMedia media)
    {
        var appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), _appDataFolderName);
        var videoPath = Path.Combine(appDataPath, _videoFolderName, $"{media.VideoId}.mp4");

        if (!File.Exists(videoPath))
        {
            _statusTextSubject.OnNext("File not found");
            return;
        }

        using var vlcMedia = new LibVLCSharp.Shared.Media(_libVlc, videoPath);
        _mediaPlayer.Media = vlcMedia;
        
        // Parsing allows us to get metadata (duration) before playing
        vlcMedia.Parse(MediaParseOptions.ParseLocal);
        
        _isReadySubject.OnNext(true);
        _statusTextSubject.OnNext("Ready");
        
        // Initial volume sync
        _mediaPlayer.Volume = (int)_volumeSubject.Value;
    }

    // --- IMediaPlayerAdapter Methods ---

    public void Play() => _mediaPlayer.Play();

    public void Pause() => _mediaPlayer.Pause();

    public void SeekTo(TimeSpan time)
    {
        if (_mediaPlayer.IsSeekable)
        {
            _mediaPlayer.Time = (long)time.TotalMilliseconds;
        }
    }

    public void SetPlaybackRate(double rate)
    {
        if (_mediaPlayer.SetRate((float)rate) >= 0)
        {
            _playbackRateSubject.OnNext(rate);
        }
    }

    public void SetVolume(double volume)
    {
        var volInt = (int)Math.Clamp(volume, 0, 100);
        _mediaPlayer.Volume = volInt;
        _volumeSubject.OnNext(volInt);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _mediaPlayer.Stop();
            _mediaPlayer.Dispose();
            _libVlc.Dispose();
            
            _currentTimeSubject.Dispose();
            _durationSubject.Dispose();
            _isPlayingSubject.Dispose();
            _isReadySubject.Dispose();
        }
        base.Dispose(disposing);
    }
}