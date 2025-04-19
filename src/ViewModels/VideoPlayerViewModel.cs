using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using SongLibrary.Utils;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class VideoPlayerViewModel : ViewModelBase
{
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private readonly ISongDataService _songDataService;
    private bool _isInitializing = false;
    private bool _isDisposed = false;

    [Reactive] public WebView? WebView { get; set; }
    [Reactive] public YoutubePlayerController? YoutubePlayerController { get; set; }
    [Reactive] public Song? Song { get; set; }
    [Reactive] public LoopSection? ActiveLoopSection { get; set; }
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];
    [Reactive] public string? VideoUrl { get; set; }

    [Reactive] public TimeSpan CurrentTime { get; private set; }
    [Reactive] public TimeSpan Duration { get; private set; }
    [Reactive] public string? PlayerState { get; private set; }

    [Reactive] public bool ModalOpen { get; private set; } = false;
    [Reactive] public bool IsPlayerLoading { get; private set; } = true;
    [Reactive] public bool ShowVideoPlayer { get; private set; }
    [Reactive] public bool IsPlaying { get; private set; }
    [Reactive] public bool LoopingActive { get; private set; }
    [Reactive] public double PlaybackRate { get; private set; } = 1.0;

    public ICommand PlayVideoCommand { get; private set; }
    public ICommand PauseVideoCommand { get; private set; }
    public ICommand ToggleLoopCommand { get; private set; }
    public ICommand SkipForwardCommand { get; private set; }
    public ICommand SkipBackwardCommand { get; private set; }
    public ICommand IncreasePlaybackRateCommand { get; private set; }
    public ICommand DecreasePlaybackRateCommand { get; private set; }
    public ICommand SetLoopStartCommand { get; private set; }
    public ICommand SetLoopEndCommand { get; private set; }
    public ICommand AddNewLoopSectionCommand { get; private set; }

    public VideoPlayerViewModel(IModalService modalService, ILoggingService loggingService, ISongDataService songDataService)
    {
        _modalService = modalService;
        _loggingService = loggingService;
        _songDataService = songDataService;

        PlayVideoCommand = ReactiveCommand.Create(() =>
        {
            if (YoutubePlayerController != null)
            {
                if (IsPlaying)
                    YoutubePlayerController.PauseVideo();
                else
                    YoutubePlayerController.PlayVideo();
            }
        });

        PauseVideoCommand = ReactiveCommand.Create(() =>
        {
            YoutubePlayerController?.PauseVideo();
        });

        ToggleLoopCommand = ReactiveCommand.Create(() =>
        {
            LoopingActive = !LoopingActive;
        });

        SkipForwardCommand = ReactiveCommand.Create(() =>
        {
            YoutubePlayerController?.SkipForwards(15);
        });

        SkipBackwardCommand = ReactiveCommand.Create(() =>
        {
            YoutubePlayerController?.SkipBackwards(15);
        });

        IncreasePlaybackRateCommand = ReactiveCommand.Create(() =>
        {
            YoutubePlayerController?.IncreasePlaybackRate(0.1);
        });

        DecreasePlaybackRateCommand = ReactiveCommand.Create(() =>
        {
            YoutubePlayerController?.DecreasePlaybackRate(0.1);
        });

        SetLoopStartCommand = ReactiveCommand.Create(() =>
        {
            if (ActiveLoopSection != null && YoutubePlayerController != null)
            {
                ActiveLoopSection.StartTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                SaveLoopSections();
            }
        });

        SetLoopEndCommand = ReactiveCommand.Create(() =>
        {
            if (ActiveLoopSection != null && YoutubePlayerController != null)
            {
                ActiveLoopSection.EndTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                SaveLoopSections();
            }
        });

        AddNewLoopSectionCommand = ReactiveCommand.Create(() =>
        {
            if (YoutubePlayerController != null)
            {
                var currentTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                var newSection = new LoopSection
                {
                    Name = $"Section {LoopSections.Count + 1}",
                    StartTime = currentTime,
                    EndTime = currentTime.Add(TimeSpan.FromSeconds(5)) // Default 5 second duration
                };

                LoopSections.Add(newSection);
                ActiveLoopSection = newSection;
                SaveLoopSections();
            }
        });

        SetUpObservables();
    }

    private void SetUpObservables()
    {
        _modalService.WhenAnyValue(x => x.IsModalOpen)
            .ObserveOn(RxApp.MainThreadScheduler)
            .BindTo(this, vm => vm.ModalOpen)
            .DisposeWith(Disposables);

        // Call `InitializeVideoPlayer` when we have both the WebView component and the video URL
        this.WhenAnyValue(x => x.WebView, x => x.VideoUrl)
            .Where(tuple => tuple.Item1 != null && !string.IsNullOrWhiteSpace(tuple.Item2))
            .Take(1) // Only initialize once
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializeVideoPlayer(tuple.Item1!, tuple.Item2!)) // Non-null asserted due to Where filter
            .DisposeWith(Disposables);

        // Update when video player should be visible
        this.WhenAnyValue(x => x.IsPlayerLoading, x => x.ModalOpen)
            .Select(tuple => !tuple.Item1 && !tuple.Item2) // (!IsLoading && IsVisible)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(x => ShowVideoPlayer = x)
            .DisposeWith(Disposables);

        // Instantiate `LoopSections` when song is set
        this.WhenAnyValue(x => x.Song)
            .WhereNotNull()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(song =>
            {
                LoopSections = new ObservableCollection<LoopSection>(song.LoopSections);
                ActiveLoopSection = LoopSections.FirstOrDefault();
            })
            .DisposeWith(Disposables);

        // Synchronize viewmodel's properties with the youtube player controller
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .WhereNotNull()
            .Subscribe(BindToYoutubePlayerController)
            .DisposeWith(Disposables);

        // Handle looping logic
        this.WhenAnyValue(x => x.CurrentTime, x => x.LoopingActive, x => x.ActiveLoopSection)
            .Where(tuple => tuple.Item2 && tuple.Item3 != null) // Only when looping is active and we have an active loop section
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple =>
            {
                var (currentTime, _, activeLoopSection) = tuple;

                if (currentTime > activeLoopSection?.EndTime || currentTime < activeLoopSection?.StartTime)
                {
                    _loggingService.Debug($"Looping back to start time: {activeLoopSection.StartTime}");
                    YoutubePlayerController?.SeekTo(activeLoopSection.StartTime.TotalSeconds);
                }
            })
            .DisposeWith(Disposables);
    }

    private void BindToYoutubePlayerController(YoutubePlayerController controller)
    {
        controller.WhenAnyValue(x => x.CurrentTime)
                  .Select(TimeSpan.FromSeconds)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.CurrentTime)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.Duration)
                  .Select(TimeSpan.FromSeconds)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.Duration)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.PlaybackRate)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.PlaybackRate)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.PlayerState)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .Do(state => _loggingService.Debug($"Player state changed: {state}")) // Add logging (remove later?)
                  .BindTo(this, vm => vm.PlayerState)
                  .DisposeWith(Disposables);

        // Derived state
        controller.WhenAnyValue(x => x.PlayerState)
                  .Select(state => state == "Playing")
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.IsPlaying)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.IsPlayerReady)
            .Where(isReady => isReady)
            .Take(1) // Only need the first true signal per controller instance
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ =>
            {
                _loggingService.Information("Youtube Player Controller reported IsPlayerReady = true.");
                IsPlayerLoading = false;
            })
            .DisposeWith(Disposables);
    }

    private void InitializeVideoPlayer(WebView webView, string videoUrl)
    {
        if (_isInitializing || YoutubePlayerController != null)
            return; // Already initialized or initializing

        _isInitializing = true;

        var videoId = GetYoutubeVideoId(videoUrl);
        if (string.IsNullOrWhiteSpace(videoId))
        {
            _loggingService.Warning($"Couldn't find youtube video ID from URL: {videoUrl}");
            _isInitializing = false;
            return;
        }

        try
        {
            videoId = "QEJpZjg8GuA"; // TODO: Use test ID for now, remove latter

            YoutubePlayerController = new YoutubePlayerController(webView, videoId);

            _loggingService.Information($"YoutubePlayerController assigned for video ID: {videoId}");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to initialize YoutubePlayerController: {ex.Message}", ex);
            YoutubePlayerController = null; // Ensure it's null on failure
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private string? GetYoutubeVideoId(string url)
    {
        // Regular expression to match YouTube video IDs in various URL formats
        var pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success && match.Groups.Count > 1)
            return match.Groups[1].Value;

        return null;
    }

    private void SaveLoopSections()
    {
        if (Song != null)
        {
            Song.LoopSections = LoopSections.ToList();
            _songDataService.SaveSongAsync(Song, false).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    _loggingService.Error("Failed to save loop sections", t.Exception);
                }
            });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            if (disposing)
            {
                // Stop the video playback
                YoutubePlayerController?.StopVideo();

                // Clear WebView content (didn't seem to do this manually)
                try
                {
                    if (WebView != null)
                    {
                        WebView.LoadHtml(string.Empty);
                        _loggingService.Debug("WebView reference exists during ViewModel dispose.");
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

                YoutubePlayerController = null;
                WebView = null;
            }

            _isDisposed = true;
            base.Dispose(disposing);
            _loggingService.Debug("VideoPlayerViewModel disposed.");
        }
    }
}