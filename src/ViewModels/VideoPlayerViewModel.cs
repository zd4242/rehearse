using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using SongLibrary.Utils;
using SongLibrary.ViewModels.Components.Modals;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class VideoPlayerViewModel : ViewModelBase
{
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly IAudioPlaybackService _audioPlaybackService;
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
    [Reactive] public bool PlayLoopIntroTicks { get; internal set; }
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
    public ICommand RestartLoopCommand { get; private set; }
    public ReactiveCommand<Unit, Unit> EditLoopSectionNameCommand { get; private set; }
    public ReactiveCommand<Unit, Unit> DeleteActiveLoopSectionCommand { get; private set; }

    public VideoPlayerViewModel(
        IModalService modalService,
        ILoggingService loggingService,
        ISongDataService songDataService,
        INotificationService notificationService,
        IAudioPlaybackService audioPlaybackService)
    {
        _modalService = modalService;
        _loggingService = loggingService;
        _songDataService = songDataService;
        _notificationService = notificationService;
        _audioPlaybackService = audioPlaybackService;

        var canExecuteOnActiveLoop = this.WhenAnyValue(x => x.ActiveLoopSection)
                                         .Select(section => section != null)
                                         .ObserveOn(RxApp.MainThreadScheduler);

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

        SetLoopStartCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (ActiveLoopSection != null && YoutubePlayerController != null)
            {
                ActiveLoopSection.StartTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                await SaveLoopSectionsAsync();
            }
        }, canExecuteOnActiveLoop);

        SetLoopEndCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (ActiveLoopSection != null && YoutubePlayerController != null)
            {
                ActiveLoopSection.EndTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                await SaveLoopSectionsAsync();
            }
        }, canExecuteOnActiveLoop);

        AddNewLoopSectionCommand = ReactiveCommand.Create(async () =>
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
                await SaveLoopSectionsAsync();
            }
        });

        RestartLoopCommand = ReactiveCommand.Create(async () =>
        {
            await RestartLoop();
        }); // TODO: RESUME- properly handle videoplayer view focus, so that this keybind works
        
        EditLoopSectionNameCommand = ReactiveCommand.Create(EditLoopSectionNameAsync, canExecuteOnActiveLoop);
        DeleteActiveLoopSectionCommand = ReactiveCommand.Create(TryDeleteActiveLoopSectionAsync, canExecuteOnActiveLoop);

        SetUpObservables();
    }

    private void SetUpObservables()
    {
        _modalService.WhenAnyValue(x => x.IsModalOpen)
            .ObserveOn(RxApp.MainThreadScheduler)
            .BindTo(this, vm => vm.ModalOpen)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.WebView, x => x.VideoUrl)
            .Where(tuple => tuple.Item1 != null && !string.IsNullOrWhiteSpace(tuple.Item2))
            .Take(1)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializeVideoPlayer(tuple.Item1!, tuple.Item2!))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsPlayerLoading, x => x.ModalOpen)
            .Select(tuple => !tuple.Item1 && !tuple.Item2)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(x => ShowVideoPlayer = x)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Song)
            .WhereNotNull()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(song =>
            {
                LoopSections = new ObservableCollection<LoopSection>(song.LoopSections);
                ActiveLoopSection = LoopSections.FirstOrDefault();
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.YoutubePlayerController)
            .WhereNotNull()
            .Subscribe(BindToYoutubePlayerController)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentTime, x => x.LoopingActive, x => x.ActiveLoopSection)
            .Where(tuple => tuple.Item2 && tuple.Item3 != null)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(async tuple =>
            {
                var (currentTime, _, activeLoopSection) = tuple;

                if (currentTime > activeLoopSection?.EndTime || currentTime < activeLoopSection?.StartTime)
                {
                    await RestartLoop();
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
                  .Do(state => _loggingService.Debug($"Player state changed: {state}"))
                  .BindTo(this, vm => vm.PlayerState)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.PlayerState)
                  .Select(state => state == "Playing")
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.IsPlaying)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.IsPlayerReady)
            .Where(isReady => isReady)
            .Take(1)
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
            return;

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
            YoutubePlayerController = null;
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private string? GetYoutubeVideoId(string url)
    {
        var pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success && match.Groups.Count > 1)
            return match.Groups[1].Value;

        return null;
    }

    private async Task RestartLoop()
    {
        if (ActiveLoopSection == null)
        {
            _loggingService.Warning($"Null active loop in {nameof(RestartLoop)}.");
            return;
        }

        YoutubePlayerController?.SeekTo(ActiveLoopSection.StartTime.TotalSeconds);
        if (PlayLoopIntroTicks)
        {
            YoutubePlayerController?.PauseVideo();
            await _audioPlaybackService.PlayMetronomeTicksAsync(2, 700);
            YoutubePlayerController?.PlayVideo();
        }
    }

    private async Task SaveLoopSectionsAsync()
    {
        if (Song != null)
        {
            Song.LoopSections = LoopSections.ToList();
            try
            {
                await _songDataService.SaveSongAsync(Song, false);
            }
            catch (Exception ex)
            {
                _loggingService.Error("Failed to save loop sections", ex);
            }
        }
    }

    private void EditLoopSectionNameAsync()
    {
        if (ActiveLoopSection == null)
            return;

        var vm = new TextEditModalViewModel("Loop Section Name:", ActiveLoopSection.Name);
        vm.CancelCommand = ReactiveCommand.Create(_modalService.CloseModal);
        vm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(vm.Value) && vm.Value != ActiveLoopSection.Name)
                {
                    _loggingService.Debug($"Renaming loop section from '{ActiveLoopSection.Name}' to '{vm.Value}'.");

                    ActiveLoopSection.Name = vm.Value.Trim();

                    await SaveLoopSectionsAsync();
                }

                _modalService.CloseModal();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to rename: {ex.Message}");
                _loggingService.Error("Failed to save song changes", ex);
            }
        });

        _modalService.ShowModal(vm);
    }

    private void TryDeleteActiveLoopSectionAsync()
    {
        if (ActiveLoopSection == null)
            return;

        var confirmationVm = new ConfirmationModalViewModel
        {
            Prompt = $"Are you sure you want to delete the loop section \"{ActiveLoopSection.Name}\"?"
        };
        confirmationVm.CancelCommand = ReactiveCommand.Create(_modalService.CloseModal);
        confirmationVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                _loggingService.Debug($"Deleting loop section '{ActiveLoopSection.Name}'");
                var oldIndex = LoopSections.IndexOf(ActiveLoopSection);

                LoopSections.Remove(ActiveLoopSection);

                // assign new active loop section
                ActiveLoopSection = (LoopSections.Count > 0) ?
                    LoopSections[Math.Max(0, oldIndex - 1)] : null;

                await SaveLoopSectionsAsync();
                _modalService.CloseModal();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to delete: {ex.Message}");
                _loggingService.Error("Failed to save song changes", ex);
            }
        });

        _modalService.ShowModal(confirmationVm);
    }

    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            if (disposing)
            {
                YoutubePlayerController?.StopVideo();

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