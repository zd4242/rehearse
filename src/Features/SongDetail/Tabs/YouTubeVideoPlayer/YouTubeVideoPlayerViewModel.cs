using System.Reactive;
using System.Reactive.Disposables;
using System.Threading;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.RegularExpressions;
using System.Windows.Input;
using Avalonia.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Enums;
using Rehearse.Features.Shared;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer.Helpers;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

public class YouTubeVideoPlayerViewModel : VideoPlayerViewModelBase<YouTubeVideoMedia>
{
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private readonly ISongDataService _songDataService;

    public const double _defaultVolume = 10;

    private bool _isInitializing = false;
    private bool _isDisposed = false;

    // Suppress stale poll-reported volume for this many ms after SetVolume is called.
    // The JS poll fires every 250ms and can return the old value before the player
    // processes the change, which causes the slider to bounce back.
    private long _lastVolumeSetMs;
    private const long VolumeSettleMs = 600;

    private readonly Subject<Unit> _downloadRequestedSubject = new();
    public IObservable<Unit> DownloadRequested => _downloadRequestedSubject.AsObservable();

    [Reactive] public WebView? WebView { get; set; }
    [Reactive] public YoutubePlayerController? YoutubePlayerController { get; private set; }

    [Reactive] public string? VideoUrl { get; set; }
    [Reactive] public string? InputUrl { get; set; }
    [Reactive] private string ParsedVideoId { get; set; } = string.Empty;
    [Reactive] private bool HasInitializedPlayer { get; set; }
    [Reactive] public VideoPlayerDisplayState CurrentState { get; set; } = VideoPlayerDisplayState.Loading;

    [Reactive] public bool IsModalOpen { get; private set; } = false;

    [ObservableAsProperty] public bool IsLoading { get; }
    [ObservableAsProperty] public bool CanShowPlayer { get; }
    [ObservableAsProperty] public bool ShowInvalidUrlMessage { get; }
    [ObservableAsProperty] public bool ShowErrorMessage { get; }

    public ICommand SaveUrlCommand { get; private set; }
    public ICommand RequestDownloadCommand { get; private set; }

    public override IObservable<bool> CanControlPlayer =>
        this.WhenAnyValue(x => x.InternalIsReady, x => x.CurrentState)
            .Select(t => t.Item1 && t.Item2 == VideoPlayerDisplayState.Ready);

    public YouTubeVideoPlayerViewModel(
        IModalService modalService,
        ILoggingService loggingService,
        ISongDataService songDataService,
        IHotkeyService hotkeyService,
        MediaControlsFactory mediaControlsFactory)
        : base(songDataService, mediaControlsFactory)
    {
        InternalVolume = _defaultVolume;

        _modalService = modalService;
        _loggingService = loggingService;
        _songDataService = songDataService;

        SaveUrlCommand = ReactiveCommand.CreateFromTask(SaveUrlAsync);

        var canRequestDownload = this.WhenAnyValue(x => x.VideoUrl)
                                     .Select(url => !string.IsNullOrWhiteSpace(GetYoutubeVideoId(url)));

        RequestDownloadCommand = ReactiveCommand.Create(() =>
        {
            _downloadRequestedSubject.OnNext(Unit.Default);
        }, canRequestDownload);

        SetUpObservables();
        SetUpHotkeys(hotkeyService);
    }

    public override void Play() => YoutubePlayerController?.PlayVideo();
    public override void Pause() => YoutubePlayerController?.PauseVideo();
    public override void SeekTo(TimeSpan time) => YoutubePlayerController?.SeekTo(time.TotalSeconds);
    public override void SetPlaybackRate(double rate) => YoutubePlayerController?.SetPlaybackRate(rate);
    public override void SetVolume(double volume)
    {
        Volatile.Write(ref _lastVolumeSetMs, Environment.TickCount64);
        InternalVolume = volume;
        YoutubePlayerController?.SetVolume(volume);
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // left arrow -> restart loop
            hotkeyService.RegisterKey(
                new KeyGesture(Key.F10),
                ReactiveCommand.Create(() =>
                {
                    YoutubePlayerController?.ShowDeveloperTools();
                })
            ).DisposeWith(d);
        });
    }

    private void SetUpObservables()
    {
        BindToVideoPlayerState();

        _modalService.WhenAnyValue(x => x.IsModalOpen)
            .ObserveOn(RxApp.MainThreadScheduler)
            .BindTo(this, vm => vm.IsModalOpen)
            .DisposeWith(Disposables);

        // When WebView is set OR ParsedVideoId changes, re-initialize the player
        this.WhenAnyValue(x => x.WebView, x => x.ParsedVideoId)
            .DistinctUntilChanged()
            .Where(tuple => tuple.Item1 != null
                            && !string.IsNullOrWhiteSpace(tuple.Item2)
                            && !HasInitializedPlayer)
            .Throttle(TimeSpan.FromMilliseconds(100), RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializePlayerInstance(tuple.Item1!, tuple.Item2!))
            .DisposeWith(Disposables);

        // Bind to VideoMedia's video URL
        this.WhenAnyValue(x => x.Media) // Changed from YoutubeVideoMedia to Media
              .Select(tab => tab == null ? Observable.Return<string?>(null) : tab.WhenAnyValue(t => t.YouTubeUrl))
              .Switch()
              .ObserveOn(RxApp.MainThreadScheduler)
              .BindTo(this, vm => vm.VideoUrl)
              .DisposeWith(Disposables);

        // When VideoUrl changes, parse it and update state
        this.WhenAnyValue(x => x.VideoUrl)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(HandleYoutubeUrlChange)
            .DisposeWith(Disposables);

        IsReady.Where(ready => ready)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ =>
            {
                if (CurrentState == VideoPlayerDisplayState.Loading)
                {
                    CurrentState = VideoPlayerDisplayState.Ready;
                }
            })
            .DisposeWith(Disposables);

        // Scoped disposable for controller subscriptions — replaced each time the controller changes.
        var controllerSubs = new SerialDisposable().DisposeWith(Disposables);

        // Sync base class properties with controller
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Where(c => c != null)
            .Subscribe(controller =>
            {
                var d = new CompositeDisposable();
                controllerSubs.Disposable = d;

                // Sync Time
                controller.WhenAnyValue(x => x.CurrentTime)
                    .Subscribe(t => InternalCurrentTime = TimeSpan.FromSeconds(t))
                    .DisposeWith(d);

                // Sync Duration
                controller.WhenAnyValue(x => x.Duration)
                    .Subscribe(dur => InternalDuration = TimeSpan.FromSeconds(dur))
                    .DisposeWith(d);

                // Sync Playback Status (IsPlaying)
                controller.WhenAnyValue(x => x.PlayerState)
                    .Subscribe(s =>
                    {
                        InternalIsPlaying = s == "Playing";
                        InternalStatusText = s ?? "Unknown";
                    })
                    .DisposeWith(d);

                // Sync Ready
                controller.WhenAnyValue(x => x.IsPlayerReady)
                    .Subscribe(r => InternalIsReady = r)
                    .DisposeWith(d);

                // Sync Rate
                controller.WhenAnyValue(x => x.PlaybackRate)
                    .Subscribe(r => InternalPlaybackRate = r)
                    .DisposeWith(d);

                // When the player is ready, push the C#-side volume to it.
                // volumeInitialized blocks the sync until after SetVolume runs so the browser's
                // stored default (often 100%) can't override the intended starting volume.
                // WhenAnyValue fires synchronously, so the Where filter sees false while SetVolume
                // is executing, and true for all subsequent poll-reported changes.
                var volumeInitialized = false;
                controller.WhenAnyValue(x => x.IsPlayerReady)
                    .Where(ready => ready)
                    .ObserveOn(RxApp.MainThreadScheduler)
                    .Subscribe(_ =>
                    {
                        controller?.SetVolume(InternalVolume);
                        volumeInitialized = true;
                    })
                    .DisposeWith(d);

                // Sync native player volume changes (e.g. YT controls) back to InternalVolume.
                // The cooldown filter discards stale poll values that arrive before the YT player
                // has processed a SetVolume command. notifyVolume fires on a background thread
                // so we use Volatile.Read for safe cross-thread access to _lastVolumeSetMs.
                controller.WhenAnyValue(x => x.Volume)
                    .Where(_ => volumeInitialized)
                    .Where(_ => Environment.TickCount64 - Volatile.Read(ref _lastVolumeSetMs) >= VolumeSettleMs)
                    .DistinctUntilChanged()
                    .ObserveOn(RxApp.MainThreadScheduler)
                    .Subscribe(vol => InternalVolume = vol)
                    .DisposeWith(d);
            })
            .DisposeWith(Disposables);
    }

    private void BindToVideoPlayerState()
    {
        // Initialize derived reactive properties
        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.Loading)
            .ToPropertyEx(this, x => x.IsLoading)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.InvalidUrl)
            .ToPropertyEx(this, x => x.ShowInvalidUrlMessage)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.Error)
            .ToPropertyEx(this, x => x.ShowErrorMessage)
            .DisposeWith(Disposables);

        // CanShowPlayer depends on player being Ready AND modal not being open
        this.WhenAnyValue(x => x.CurrentState, x => x.IsModalOpen)
            .Select(tuple => tuple.Item1 == VideoPlayerDisplayState.Ready && !tuple.Item2)
            .ToPropertyEx(this, x => x.CanShowPlayer)
            .DisposeWith(Disposables);
    }

    private void HandleYoutubeUrlChange(string? url)
    {
        // Only reset if the URL actually changed to a different video
        var newVideoId = GetYoutubeVideoId(url);

        if (newVideoId == ParsedVideoId && HasInitializedPlayer)
        {
            // Same video, keep the existing player
            return;
        }

        // Stop and clear the player if it's currently active
        if (YoutubePlayerController != null)
        {
            YoutubePlayerController.StopVideo();
            YoutubePlayerController = null;
            HasInitializedPlayer = false;
        }

        InputUrl = url;

        if (string.IsNullOrWhiteSpace(newVideoId))
        {
            ParsedVideoId = string.Empty;
            CurrentState = VideoPlayerDisplayState.InvalidUrl;
        }
        else
        {
            ParsedVideoId = newVideoId;
            CurrentState = VideoPlayerDisplayState.Loading;
        }
    }

    private void InitializePlayerInstance(WebView webView, string videoId)
    {
        if (_isInitializing || HasInitializedPlayer) // Add the second condition
        {
            _loggingService.Debug($"VideoPlayerVM: InitializePlayerInstance skipped.");
            return;
        }

        _isInitializing = true;

        try
        {
            YoutubePlayerController?.StopVideo();
            YoutubePlayerController = new YoutubePlayerController(webView, videoId, _loggingService);
            HasInitializedPlayer = true;
        }
        catch (Exception ex)
        {
            _loggingService.Error($"VideoPlayerVM: Failed to create YoutubePlayerController. Exception: {ex.Message}", ex);
            YoutubePlayerController = null;
            CurrentState = VideoPlayerDisplayState.Error;
            HasInitializedPlayer = false;
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private static readonly Regex s_youtubeVideoIdRegex = new(
        @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})",
        RegexOptions.Compiled);

    private static string? GetYoutubeVideoId(string? url)
    {
        if (url == null)
            return null;

        var match = s_youtubeVideoIdRegex.Match(url);

        if (match.Success && match.Groups.Count > 1)
            return match.Groups[1].Value;

        return null;
    }

    private async Task SaveUrlAsync()
    {
        if (Media != null && !string.IsNullOrWhiteSpace(InputUrl))
        {
            Media.YouTubeUrl = InputUrl;
            if (Song != null)
            {
                await _songDataService.SaveSongAsync(Song, false);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (_isDisposed)
            return;

        if (disposing)
        {
            YoutubePlayerController?.StopVideo();
            YoutubePlayerController = null;

            // WebView cleanup
            try
            {
                if (WebView != null)
                {
                    WebView.LoadHtml(string.Empty);
                }
            }
            catch (ObjectDisposedException ode)
            {
                _loggingService.Warning($"WebView was already disposed during cleanup: {ode.Message}");
            }
            catch (Exception ex)
            {
                _loggingService.Error($"Error clearing WebView content during Dispose: {ex.Message}", ex);
            }

            WebView = null; // release reference
            _downloadRequestedSubject.Dispose();
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}
