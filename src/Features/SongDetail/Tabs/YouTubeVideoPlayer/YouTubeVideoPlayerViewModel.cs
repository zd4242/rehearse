using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.RegularExpressions;
using System.Windows.Input;
using Avalonia.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Features.Shared;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer.Helpers;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

public class YouTubeVideoPlayerViewModel : ViewModelBase, IMediaPlayerAdapter
{
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private readonly ISongDataService _songDataService;

    public const double _defaultVolume = 20;

    [Reactive] public MediaControlsViewModel? MediaControlsViewModel { get; private set; }

    public LoopingManager LoopingManager { get; }

    private bool _isInitializing = false;
    private bool _isDisposed = false;

    private readonly Subject<Unit> _downloadRequestedSubject = new();
    public IObservable<Unit> DownloadRequested => _downloadRequestedSubject.AsObservable();

    [Reactive] public WebView? WebView { get; set; }
    [Reactive] public YoutubePlayerController? YoutubePlayerController { get; private set; }

    [Reactive] public Song? Song { get; set; } // Need for saving
    [Reactive] public YouTubeVideoMedia? YoutubeVideoMedia { get; set; }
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

    public IObservable<TimeSpan> CurrentTime =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(TimeSpan.Zero)
                : controller.WhenAnyValue(x => x.CurrentTime).Select(TimeSpan.FromSeconds))
            .Switch();

    public IObservable<TimeSpan> Duration =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(TimeSpan.Zero)
                : controller.WhenAnyValue(x => x.Duration).Select(TimeSpan.FromSeconds))
            .Switch();

    public IObservable<bool> IsPlaying =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(false)
                : controller.WhenAnyValue(x => x.PlayerState).Select(s => s == "Playing"))
            .Switch();

    public IObservable<bool> IsReady =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(false)
                : controller.WhenAnyValue(x => x.IsPlayerReady))
            .Switch();

    public IObservable<double> PlaybackRate =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(1.0)
                : controller.WhenAnyValue(x => x.PlaybackRate))
            .Switch();

    public IObservable<string> PlaybackStatusText =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return("Not Loaded")
                : controller.WhenAnyValue(x => x.PlayerState).Select(s => s ?? string.Empty))
            .Switch();

    public IObservable<bool> CanControlPlayer =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(false)
                : controller.WhenAnyValue(x => x.IsPlayerReady))
            .Switch()
            .CombineLatest(this.WhenAnyValue(x => x.CurrentState),
                (isReady, state) => isReady && state == VideoPlayerDisplayState.Ready);

    public IObservable<double> Volume =>
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .Select(controller => controller == null
                ? Observable.Return(_defaultVolume)
                : controller.WhenAnyValue(x => x.Volume))
            .Switch();

    public YouTubeVideoPlayerViewModel(
        IModalService modalService,
        ILoggingService loggingService,
        ISongDataService songDataService,
        IHotkeyService hotkeyService,
        MediaControlsFactory mediaControlsFactory)
    {
        _modalService = modalService;
        _loggingService = loggingService;
        _songDataService = songDataService;

        LoopingManager = new LoopingManager();

        MediaControlsViewModel = mediaControlsFactory(
            this,
            LoopingManager,
            async () =>
            {
                if (Song != null)
                    await _songDataService.SaveSongAsync(Song, false);
            }
        );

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

    public void Play() => YoutubePlayerController?.PlayVideo();
    public void Pause() => YoutubePlayerController?.PauseVideo();
    public void SeekTo(TimeSpan time) => YoutubePlayerController?.SeekTo(time.TotalSeconds);
    public void SetPlaybackRate(double rate) => YoutubePlayerController?.SetPlaybackRate(rate);
    public void SetVolume(double volume) => YoutubePlayerController?.SetVolume(volume);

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

        // Update LoopSections when VideoMedia changes
        this.WhenAnyValue(x => x.YoutubeVideoMedia)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tab =>
            {
                if (tab != null)
                {
                    // Pass the collections to the manager
                    LoopingManager.LoopSections = tab.LoopSections;
                    LoopingManager.SelectedLoopSections = (tab.LoopSections.Count > 0)
                        ? [tab.LoopSections.First()]
                        : [];
                }
                else
                {
                    LoopingManager.LoopSections.Clear();
                    LoopingManager.SelectedLoopSections = [];
                }
            })
            .DisposeWith(Disposables);

        // Bind to VideoMedia's video URL
        this.WhenAnyValue(x => x.YoutubeVideoMedia)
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

    private static string? GetYoutubeVideoId(string? url)
    {
        if (url == null)
            return null;

        const string pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success && match.Groups.Count > 1)
            return match.Groups[1].Value;

        return null;
    }

    private async Task SaveUrlAsync()
    {
        if (YoutubeVideoMedia != null && !string.IsNullOrWhiteSpace(InputUrl))
        {
            YoutubeVideoMedia.YouTubeUrl = InputUrl;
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
